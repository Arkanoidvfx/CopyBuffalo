using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ArkCopyBuffer;

/// <summary>
/// Принимает текст с телефона по локальной сети: POST /clip с JSON {"text","device"} и Bearer-кодом сопряжения.
/// Свой разбор HTTP поверх TcpListener: HttpListener на не-localhost адресе требует netsh urlacl (админ), а приложение без прав.
/// Каждый запрос проверяется: код, размер, тип содержимого — это граница доверия, проверки не убирать.
/// </summary>
sealed class PhoneListener : IDisposable
{
    public const int Port = 48612;
    const int MaxHeader = 8 * 1024, MaxBody = 1024 * 1024, MaxConnections = 4;
    const long MaxImageBody = 32L * 1024 * 1024; // ponytail: 4 connections × 32 MB in memory worst case; stream to disk if phones ever send more
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    readonly HistoryStore _store;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly SemaphoreSlim _gate = new(MaxConnections, MaxConnections);
    readonly int _port;
    readonly bool _persist;
    StorageSettings _storage;
    TcpListener? _listener;
    X509Certificate2? _certificate;
    bool _enabled;
    volatile bool _setsClipboard = true;
    int _receiving;
    CancellationTokenSource? _lifetime;
    sealed record Session(TcpListener Listener, string Token, CancellationToken Stopped);
    volatile Session? _session;

    public StorageSettings Storage { get => Volatile.Read(ref _storage); set => Volatile.Write(ref _storage, value); }
    public string Token { get; private set; }
    /// <summary>Ошибка запуска (занят порт и т.п.) для страницы настроек; null — слушаем.</summary>
    public string? Error { get; private set; }
    internal int BoundPort => _listener == null ? 0 : ((IPEndPoint)_listener.LocalEndpoint).Port;
    internal bool Receiving => Volatile.Read(ref _receiving) > 0;

    public PhoneListener(HistoryStore store) : this(store, Port, null) { }

    /// <param name="token">null — код и настройки из реестра; иначе тестовый экземпляр, реестр не трогаем.</param>
    internal PhoneListener(HistoryStore store, int port, string? token)
    {
        _store = store;
        _storage = store.Storage;
        _port = port;
        _persist = token == null;
        if (!_persist) { Token = token!; _enabled = true; Start(); return; }
        using var key = Registry.CurrentUser.OpenSubKey(App.SettingsKey);
        var savedToken = key?.GetValue("PhoneTlsToken") as string;
        Token = savedToken is { Length: 32 } && savedToken.All(char.IsAsciiHexDigit) ? savedToken : NewToken();
        _enabled = key?.GetValue("PhoneEnabled") is int e && e == 1;
        _setsClipboard = key?.GetValue("PhoneSetsClipboard") is not int c || c != 0;
        if (Token != savedToken) Save("PhoneTlsToken", Token);
        if (_enabled) Start();
    }

    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled == value) return; _enabled = value; Save("PhoneEnabled", value ? 1 : 0); if (value) Start(); else Stop(); }
    }

    /// <summary>Принятый текст сразу кладём в буфер — Ctrl+V работает без открытия панели.</summary>
    public bool SetsClipboard
    {
        get => _setsClipboard;
        set { _setsClipboard = value; Save("PhoneSetsClipboard", value ? 1 : 0); }
    }

    public void Regenerate() { Token = NewToken(); ResetSession(); Save("PhoneTlsToken", Token); }

    static string NewToken() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    void Save(string name, object value)
    {
        if (!_persist) return;
        try { using var key = Registry.CurrentUser.CreateSubKey(App.SettingsKey); key.SetValue(name, value); }
        catch (Exception e) { App.Trace($"phone: settings not saved: {e.Message}"); }
    }

    /// <summary>Адрес ПК в локальной сети: тот, через который идёт маршрут по умолчанию (UDP connect пакетов не шлёт); запасной вариант — интерфейс со шлюзом.</summary>
    public static string? LanAddress()
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(IPAddress.Parse("8.8.8.8"), 53);
            if (probe.LocalEndPoint is IPEndPoint { Address: var local } && !IPAddress.IsLoopback(local) && !local.Equals(IPAddress.Any)) return local.ToString();
        }
        catch (SocketException) { } // нет маршрута наружу — ниже ищем по интерфейсам
        try
        {
            var candidates = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties())
                .SelectMany(p => p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => (address: a.Address.ToString(), gateway: p.GatewayAddresses.Count > 0)))
                .ToList();
            return candidates.FirstOrDefault(c => c.gateway).address ?? candidates.FirstOrDefault().address;
        }
        catch { return null; }
    }

    /// <summary>Содержимое QR-кода: то же, что строки для ручного ввода на телефоне.</summary>
    public string PairingCode => _certificate == null ? "" : Token + _certificate.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant();
    public string Pairing(string host) => JsonSerializer.Serialize(new { host, port = BoundPort, tlsCode = PairingCode });

    X509Certificate2 ServerCertificate()
    {
        // Keep the QR pin stable across restarts. Never use the former plaintext protocol's token.
        using var key = _persist ? Registry.CurrentUser.CreateSubKey(App.SettingsKey) : null;
        if (key?.GetValue("PhoneCertificate") is byte[] saved)
        {
            var pfx = ProtectedData.Unprotect(saved, null, DataProtectionScope.CurrentUser);
            try
            {
                var existing = X509CertificateLoader.LoadPkcs12(pfx, null);
                if (existing.HasPrivateKey && existing.NotAfter > DateTime.Now) return existing;
                existing.Dispose();
            }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=CopyBuffalo", signingKey, HashAlgorithmName.SHA256);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(5));
        var bytes = cert.Export(X509ContentType.Pfx);
        try
        {
            key?.SetValue("PhoneCertificate", ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            return X509CertificateLoader.LoadPkcs12(bytes, null);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    void Start()
    {
        try
        {
            _certificate ??= ServerCertificate();
            _listener = new TcpListener(_persist ? IPAddress.Any : IPAddress.Loopback, _port);
            _listener.Start();
            ResetSession();
            Error = null;
            _ = Accept(_listener);
        }
        catch (Exception e) when (e is SocketException or CryptographicException or IOException or UnauthorizedAccessException) { Error = e.Message; _listener = null; App.Trace($"phone: listen failed: {e.Message}"); }
    }

    void Stop()
    {
        var listener = _listener;
        _listener = null;
        ResetSession();
        listener?.Stop();
        Error = null;
    }

    void ResetSession()
    {
        var old = _lifetime;
        _lifetime = _listener == null ? null : new CancellationTokenSource();
        _session = _listener == null ? null : new Session(_listener, Token, _lifetime!.Token);
        old?.Cancel();
        old?.Dispose();
    }

    async Task Accept(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch (SocketException e) when (e.SocketErrorCode != SocketError.OperationAborted && ReferenceEquals(_session?.Listener, listener))
            {
                // Соединение сбросили ещё в очереди (RST до accept): приём не должен молча встать при надписи «Приём включён».
                App.Trace($"phone: accept: {e.SocketErrorCode}");
                await Task.Delay(100).ConfigureAwait(false);
                continue;
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException or InvalidOperationException) { return; } // Stop()
            var session = _session;
            if (session?.Listener != listener || !_gate.Wait(0)) { client.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { using (client) await Handle(client, session); }
                catch (OperationCanceledException) { }
                catch (Exception e) { App.Trace($"phone: {e.GetType().Name}: {e.Message}"); }
                finally { _gate.Release(); }
            });
        }
    }

    async Task Handle(TcpClient client, Session session)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(session.Stopped);
        timeout.CancelAfter(RequestTimeout);
        using var stream = new SslStream(client.GetStream());
        await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, timeout.Token);
        var buffer = new byte[MaxHeader];
        int filled = 0, headerEnd;
        while ((headerEnd = buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (filled == buffer.Length) { await Reply(stream, 431, "header too large"); return; }
            int n = await stream.ReadAsync(buffer.AsMemory(filled), timeout.Token);
            if (n == 0) return;
            filled += n;
        }
        var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var request = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int separator = line.IndexOf(':');
            if (separator <= 0 || !headers.TryAdd(line[..separator].Trim(), line[(separator + 1)..].Trim()))
            { await Reply(stream, 400, "invalid headers"); return; }
        }
        if (!Authorized(headers, session.Token)) { await Reply(stream, 401, "bad token"); return; }
        if (request is [_, "/ping", _]) { await Reply(stream, 204); return; }
        if (request is not ["POST", "/clip" or "/image", _]) { await Reply(stream, 404, "not found"); return; }
        bool image = request[1] == "/image";
        headers.TryGetValue("Content-Type", out var type);
        string? mediaType = type?.Split(';', 2)[0].Trim().ToLowerInvariant();
        if (image ? mediaType is not ("image/png" or "image/jpeg") : mediaType != "application/json")
        { await Reply(stream, 415, image ? "png or jpeg only" : "json only"); return; }
        var limits = Storage;
        if (!headers.TryGetValue("Content-Length", out var lengthText) || !int.TryParse(lengthText, out int length) || length < 0)
        { await Reply(stream, 411, "length required"); return; }
        long maxLength = image ? Math.Min(MaxImageBody, limits.MaxFileBytes) : Math.Min(MaxBody, limits.MaxChars * 4L + 1024);
        if (length > maxLength) { await Reply(stream, 413, "too large"); return; }
        Interlocked.Increment(ref _receiving);
        try
        {
            var body = new byte[length];
            int bodyStart = headerEnd + 4, have = Math.Min(filled - bodyStart, length);
            buffer.AsSpan(bodyStart, have).CopyTo(body);
            while (have < length)
            {
                int n = await stream.ReadAsync(body.AsMemory(have), timeout.Token);
                if (n == 0) return;
                have += n;
            }
            session.Stopped.ThrowIfCancellationRequested();
            int status = image ? await StoreImage(body, mediaType!, limits, session.Stopped)
                : await StoreText(body, limits, session.Stopped);
            await Reply(stream, status);
        }
        finally { Interlocked.Decrement(ref _receiving); }
    }

    async Task<int> StoreText(byte[] body, StorageSettings limits, CancellationToken stopped)
    {
        var (text, device) = Parse(body, limits.MaxChars);
        if (text == null) return 400;
        App.Trace($"phone: {text.Length} chars from {device ?? "?"}");
        var now = DateTime.UtcNow;
        await _ui.InvokeAsync(() =>
        {
            stopped.ThrowIfCancellationRequested();
            _store.Add(text, null, null, now, "phone");
            // Clipboard Viewer Ignore + свой формат: ClipboardWatcher не заведёт вторую запись.
            if (_setsClipboard) try { Paster.CopyText(text, excludeFromHistory: true, sensitive: _store.KnownSecret(text)); } catch (Exception e) { App.Trace($"phone: clipboard: {e.Message}"); }
        });
        return 204;
    }

    /// <summary>Картинка с телефона: сигнатура и размер из заголовка до декодирования (иначе JPEG 65535×65535 заставил бы выделить гигабайты), затем тот же путь, что у ClipboardWatcher.</summary>
    async Task<int> StoreImage(byte[] body, string type, StorageSettings limits, CancellationToken stopped)
    {
        bool png = type == "image/png";
        if (png ? !body.AsSpan().StartsWith(PngSignature) : !body.AsSpan().StartsWith(JpegSignature)) return 400;
        var dir = _store.ImagesDir;
        // Как у ClipboardWatcher.RunQueued: пока файл пишется, удаление такой же картинки из истории не стирает его из-под новой записи.
        var files = await _ui.InvokeAsync(() => _store.PreserveBlobFiles()).Task.ConfigureAwait(false);
        string? writtenHash = null;
        bool committed = false;
        try
        {
            // Handle already runs on a worker. Resume there after taking the UI-owned file lease.
            stopped.ThrowIfCancellationRequested();
            using var input = new MemoryStream(body);
            var header = BitmapDecoder.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnDemand).Frames[0];
            if (header.PixelWidth <= 0 || header.PixelHeight <= 0 || (long)header.PixelWidth * header.PixelHeight > limits.MaxImagePixels) return 413;
            input.Position = 0;
            var bitmap = BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var (bgra, hash) = ImageFiles.Normalize(bitmap);
            bgra.Freeze();
            stopped.ThrowIfCancellationRequested();
            writtenHash = hash;
            var pngBytes = ImageFiles.Write(dir, hash, bgra, limits.ThumbnailPixels);
            if (_setsClipboard && pngBytes == null) pngBytes = ImageFiles.ReadFull(dir, hash);
            App.Trace($"phone: image {bgra.PixelWidth}x{bgra.PixelHeight} {type} {body.Length} bytes");
            var now = DateTime.UtcNow;
            await _ui.InvokeAsync(() =>
            {
                stopped.ThrowIfCancellationRequested();
                _store.AddImage(hash, bgra.PixelWidth, bgra.PixelHeight, now, sourceApp: "phone");
                committed = true;
                if (_setsClipboard && pngBytes != null)
                    try { Paster.CopyImage(bgra, pngBytes); } catch (Exception e) { App.Trace($"phone: clipboard: {e.Message}"); }
            });
            return 204;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            App.Trace($"phone: image rejected: {e.GetType().Name}: {e.Message}");
            return 400;
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                if (!committed && writtenHash != null) _store.DiscardUnreferencedBlob(writtenHash);
                files.Dispose();
            });
        }
    }

    static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10], JpegSignature = [0xFF, 0xD8, 0xFF];

    static bool Authorized(Dictionary<string, string> headers, string token)
    {
        if (!headers.TryGetValue("Authorization", out var auth) || !auth.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        var given = Encoding.UTF8.GetBytes(auth["Bearer ".Length..].Trim());
        return CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(token));
    }

    /// <summary>Текст из JSON: только печатаемый текст (управляющие символы кроме таба и переводов строк — отказ), не длиннее лимита.</summary>
    internal static (string? text, string? device) Parse(byte[] body, int maxChars)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("text", out var t) || t.ValueKind != JsonValueKind.String) return default;
            var text = t.GetString()!;
            var device = json.RootElement.TryGetProperty("device", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            if (string.IsNullOrWhiteSpace(text) || text.Length > maxChars) return default;
            if (text.Any(c => char.IsControl(c) && c is not ('\t' or '\n' or '\r'))) return default;
            return (text, device is { Length: > 0 and <= 64 } ? device : null);
        }
        catch (JsonException) { return default; }
    }

    static async Task Reply(Stream stream, int status, string? body = null)
    {
        byte[] bytes = body == null ? [] : Encoding.UTF8.GetBytes(body);
        string reason = status switch { 204 => "No Content", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", 411 => "Length Required", 413 => "Payload Too Large", 415 => "Unsupported Media Type", 431 => "Request Header Fields Too Large", _ => "OK" };
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\nContent-Length: {bytes.Length}\r\nContent-Type: text/plain; charset=utf-8\r\nConnection: close\r\n\r\n");
        try { await stream.WriteAsync(head); await stream.WriteAsync(bytes); } catch (IOException) { }
    }

    public void Dispose() { Stop(); _certificate?.Dispose(); }

    internal static void SelfTest(string dir, Action<bool, string> check)
    {
        check(Parse("{\"text\":\"hello\",\"device\":\"Pixel 8\"}"u8.ToArray(), 100) == ("hello", "Pixel 8"), "phone: json text and device parsed");
        check(Parse("{\"text\":\"a\\u0007b\"}"u8.ToArray(), 100).text == null, "phone: control characters rejected");
        check(Parse("{\"text\":\"  \\n\"}"u8.ToArray(), 100).text == null, "phone: blank text rejected");
        check(Parse("{\"text\":\"toolong\"}"u8.ToArray(), 3).text == null, "phone: text over the storage limit rejected");
        check(Parse("{\"text\":5}"u8.ToArray(), 100).text == null && Parse("not json"u8.ToArray(), 100).text == null, "phone: non-text bodies rejected");
        check(Parse("{\"text\":\"line\\ttab\\r\\nnext\"}"u8.ToArray(), 100).text == "line\ttab\r\nnext", "phone: tabs and line breaks kept");
        check(LanAddress() is null or { Length: > 6 }, "phone: LAN address lookup does not throw");

        var store = new HistoryStore(Path.Combine(dir, "phone", "history.dat"));
        var token = NewToken();
        using var listener = new PhoneListener(store, 0, token) { SetsClipboard = false };
        check(listener.Error == null && listener.BoundPort > 0, "phone: listener binds an ephemeral port");
        using var pairing = JsonDocument.Parse(listener.Pairing("10.0.0.2"));
        check(!pairing.RootElement.TryGetProperty("token", out _)
            && pairing.RootElement.GetProperty("tlsCode").GetString() == token + listener._certificate!.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant()
            && pairing.RootElement.GetProperty("port").GetInt32() == listener.BoundPort, "phone: TLS pairing binds the certificate and port without a legacy token field");
        HttpClient Client(string pin) => new(new HttpClientHandler
        {
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert?.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant() == pin
        }) { BaseAddress = new Uri($"https://127.0.0.1:{listener.BoundPort}/"), Timeout = TimeSpan.FromSeconds(5) };
        using var http = Client(listener.PairingCode[32..]);
        using var wrong = Client(new string('0', 64));
        using var plain = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };
        bool Refused(HttpClient client, string address)
        {
            try { using var response = client.GetAsync(address).GetAwaiter().GetResult(); return false; }
            catch (HttpRequestException) { return true; }
        }
        check(Refused(wrong, "ping") && Refused(plain, $"http://127.0.0.1:{listener.BoundPort}/ping"), "phone: incorrect pin and cleartext both fail before HTTP");
        static T Complete<T>(Task<T> task)
        {
            if (!task.IsCompleted)
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var frame = new DispatcherFrame();
                _ = task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
            }
            return task.GetAwaiter().GetResult();
        }
        HttpStatusCode Send(string path, string? json, string bearer, string mediaType = "application/json")
        {
            var task = Task.Run(async () =>
            {
                using var request = new HttpRequestMessage(json == null ? HttpMethod.Get : HttpMethod.Post, path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                if (json != null) request.Content = new StringContent(json, Encoding.UTF8, mediaType);
                using var response = await http.SendAsync(request);
                return response.StatusCode;
            });
            return Complete(task);
        }
        check(Send("ping", null, token) == HttpStatusCode.NoContent, "phone: ping with the right token");
        check(Send("ping", null, (token[0] == '0' ? "1" : "0") + token[1..]) == HttpStatusCode.Unauthorized, "phone: wrong token refused");
        check(Send("clip", "{\"text\":\"from phone\",\"device\":\"Pixel 8\"}", "x") == HttpStatusCode.Unauthorized && store.Items.Count == 0, "phone: clip without the token is not stored");
        check(Send("clip", "{\"text\":\"from phone\",\"device\":\"Pixel 8\"}", token) == HttpStatusCode.NoContent
            && store.Items is [{ Text: "from phone", SourceApp: "phone" }], "phone: clip with the token lands in history as source phone");
        check(Send("clip", "from phone", token, "text/plain") == HttpStatusCode.UnsupportedMediaType, "phone: non-JSON body refused");
        check(Send("clip", "{}", token, "application/json-patch+json") == HttpStatusCode.UnsupportedMediaType, "phone: only the JSON media type is accepted for a clip");
        check(Send("clip", "{\"text\":\"\"}", token) == HttpStatusCode.BadRequest && store.Items.Count == 1, "phone: empty text refused");
        check(Send("clip", "{\"text\":\"" + new string('x', store.Storage.MaxChars + 1) + "\"}", token) is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest && store.Items.Count == 1, "phone: oversized text refused");

        HttpStatusCode SendBytes(byte[] bytes, string bearer, string mediaType)
        {
            var task = Task.Run(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "image");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                request.Content = new ByteArrayContent(bytes);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
                try { using var response = await http.SendAsync(request); return response.StatusCode; }
                catch (HttpRequestException) { return (HttpStatusCode)0; } // сервер отверг по Content-Length и закрыл сокет, не дочитав тело
            });
            return Complete(task);
        }
        static byte[] Encode(BitmapEncoder encoder, int width, int height)
        {
            var pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 200; pixels[i + 1] = 40; pixels[i + 3] = 255; }
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        var pngBytes = Encode(new PngBitmapEncoder(), 3, 2);
        var jpegBytes = Encode(new JpegBitmapEncoder(), 4, 4);
        check(SendBytes(pngBytes, "x", "image/png") == HttpStatusCode.Unauthorized && store.Items.Count == 1, "phone: image without the token is not stored");
        check(SendBytes(pngBytes, token, "image/png") == HttpStatusCode.NoContent
            && store.Items is [{ ImageHash: not null, ImageWidth: 3, ImageHeight: 2, SourceApp: "phone" }, ..] && File.Exists(Path.Combine(store.ImagesDir, store.Items[0].ImageHash + ".dat")),
            "phone: PNG lands in history as an image from source phone");
        check(SendBytes(jpegBytes, token, "image/jpeg") == HttpStatusCode.NoContent && store.Items is [{ ImageWidth: 4, ImageHeight: 4, SourceApp: "phone" }, ..], "phone: JPEG lands in history");
        check(SendBytes("not an image"u8.ToArray(), token, "image/png") == HttpStatusCode.BadRequest, "phone: non-image bytes refused");
        check(SendBytes(pngBytes, token, "image/gif") == HttpStatusCode.UnsupportedMediaType, "phone: other image types refused");
        var huge = (byte[])pngBytes.Clone(); // заголовок обещает 100000×100000 — отказ до декодирования
        huge[16] = huge[20] = 0; huge[17] = huge[21] = 1; huge[18] = huge[22] = 0x86; huge[19] = huge[23] = 0xA0;
        check(SendBytes(huge, token, "image/png") is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest && store.Items.Count == 3, "phone: image over the pixel limit refused");
        check(SendBytes(new byte[(int)Math.Min(32L * 1024 * 1024, store.Storage.MaxFileBytes) + 1], token, "image/png") is HttpStatusCode.RequestEntityTooLarge or (HttpStatusCode)0 && store.Items.Count == 3, "phone: image body over the byte limit refused");

        void CancelTransfer(Action cancel, string description)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "clip");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", listener.Token);
            request.Content = new StringContent("{\"text\":\"queued transfer\"}", Encoding.UTF8, "application/json");
            var sending = http.SendAsync(request);
            // Keep the UI dispatcher occupied until the receiver accepts the transfer, then change its session.
            bool accepted = SpinWait.SpinUntil(() => listener.Receiving, TimeSpan.FromSeconds(3));
            cancel();
            bool refused;
            try { using var response = Complete(sending); refused = !response.IsSuccessStatusCode; }
            catch (HttpRequestException) { refused = true; }
            check(accepted && refused && store.Items.Count == 3 && !listener.Receiving, description);
        }
        CancelTransfer(listener.Regenerate, "phone: rotating the pairing cancels an accepted transfer before it changes history");
        check(Send("ping", null, token) == HttpStatusCode.Unauthorized, "phone: retired token refused");
        CancelTransfer(() => listener.Enabled = false, "phone: disabling reception cancels an accepted transfer before it changes history");
    }
}
