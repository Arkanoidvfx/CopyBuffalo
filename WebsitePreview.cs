using System.IO;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace ArkCopyBuffer;

internal static class WebsitePreview
{
    const int Width = 1040, Height = 720;
    internal const double AspectRatio = (double)Width / Height;
    internal const string BrowserArguments = "--blink-settings=imageAnimationPolicy=2 --mute-audio --autoplay-policy=user-gesture-required";

    static readonly Regex AdHost = new(
        @"(?:^|\.)(?:doubleclick\.net|googlesyndication\.com|googleadservices\.com|adnxs\.com|adform\.net|amazon-adsystem\.com|criteo\.(?:com|net)|taboola\.com|outbrain\.com|rubiconproject\.com|pubmatic\.com|openx\.net|smartadserver\.com|bidswitch\.net|adsrvr\.org|ads\.twitch\.tv|spade\.twitch\.tv)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex AdPath = new(
        @"(?:^|/)(?:ads|adserver|ad-banner|ad-break|advertisements?|preroll)(?:[./_-]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex MediaPath = new(
        @"\.(?:gif|m3u8|mpd|m4s|mp4|m4v|webm|mov|ts|mp3|m4a|aac|ogg|wav)(?:/|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A sign-in, password-reset, confirmation, invite or unsubscribe link acts on a single GET: hovering it would spend it.
    static readonly Regex OneTimeWord = new(
        @"(?:^|[/._-])(?:unsubscribe|opt-?out|confirm\w*|verif\w*|activat\w*|reset\w*|magic\w*|invit\w*|accept\w*|approv\w*|declin\w*|token|oauth\w*|callback|sso)(?:[/._-]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // An opaque id in the path: 20+ letters and digits mixed, or a UUID. Video ids, slugs and numeric ids stay previewable.
    static readonly Regex OneTimeToken = new(
        @"(?:^|[/._~-])(?=[a-z0-9]*[a-z])(?=[a-z0-9]*[0-9])[a-z0-9]{20,}(?:[/._~-]|$)|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static Uri? GetAddress(ClipItem item)
    {
        if (item.IsSensitive || item.Kind != "url" || !ClipItem.IsPlainLink(item.Text)
            || !TryWebAddress(item.Text.Trim(), out var uri)) return null;
        return IsOneTimePath(uri.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped)) ? null : uri;
    }

    internal static bool IsOneTimePath(string path) => OneTimeWord.IsMatch(path) || OneTimeToken.IsMatch(path);

    static bool TryWebAddress(string text, out Uri uri)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https"
            && parsed.UserInfo.Length == 0 && !parsed.IsLoopback && IsPublicHost(parsed))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    static bool IsPublicHost(Uri uri)
    {
        string host = uri.IdnHost.TrimEnd('.');
        if (IPAddress.TryParse(host.Trim('[', ']'), out var address)) return IsPublicAddress(address);

        return uri.HostNameType == UriHostNameType.Dns && host.Contains('.')
            && !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<bool> PublicHostAsync(string host)
    {
        try { var addresses = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false); return addresses.Length > 0 && addresses.All(IsPublicAddress); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException) { return false; }
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        byte[] bytes = address.GetAddressBytes();
        // Global unicast IPv6 and public IPv4 only.
        return bytes.Length == 16 ? (bytes[0] & 0xe0) == 0x20
            : bytes[0] is > 0 and < 224 and not (10 or 127)
                && !(bytes[0] == 169 && bytes[1] == 254)
                && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                && !(bytes[0] == 192 && bytes[1] == 168)
                && !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }

    internal static bool BlockRequest(string address, CoreWebView2WebResourceContext context)
    {
        if (context is CoreWebView2WebResourceContext.Media or CoreWebView2WebResourceContext.Websocket)
            return true;
        if (!TryWebAddress(address, out var uri))
            return true;

        var path = uri.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped);
        var host = uri.IdnHost.TrimEnd('.');
        return MediaPath.IsMatch(path)
            || context == CoreWebView2WebResourceContext.Document && IsOneTimePath(path)
            || AdHost.IsMatch(host)
            || host.Equals("usher.ttvnw.net", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("video-weaver.", StringComparison.OrdinalIgnoreCase)
            || context != CoreWebView2WebResourceContext.Document && AdPath.IsMatch(path);
    }

    internal static async Task<BitmapSource?> CaptureAsync(Uri address, CancellationToken canceled,
        Action<BitmapSource> firstFrame, Task navigate)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(canceled);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        try
        {
            string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ArkCopyBuffer", "WebsitePreview");
            var environment = await CoreWebView2Environment.CreateAsync(null, profile, new(BrowserArguments)).WaitAsync(token);

            // A hidden HWND gives Chromium a viewport without showing or activating a browser window.
            using var host = new HwndSource(new HwndSourceParameters("CopyBuffalo website preview", Width, Height)
            {
                WindowStyle = 0,
                ExtendedWindowStyle = 0x08000000,
                PositionX = -20000,
                PositionY = -20000
            });
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            var creating = environment.CreateCoreWebView2ControllerAsync(host.Handle, options);
            CoreWebView2Controller controller;
            try { controller = await creating.WaitAsync(token); }
            catch (OperationCanceledException) { _ = CloseWhenCreatedAsync(creating); throw; }

            try
            {
                controller.Bounds = new System.Drawing.Rectangle(0, 0, Width, Height);
                controller.IsVisible = true;
                var browser = controller.CoreWebView2;
                await ConfigureAsync(environment, browser).WaitAsync(token);
                await navigate.WaitAsync(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                // Resolve the clipboard host only once the configured hover delay permits a network request.
                if (address.HostNameType == UriHostNameType.Dns)
                {
                    var addresses = await Dns.GetHostAddressesAsync(address.IdnHost, token);
                    if (addresses.Length == 0 || !addresses.All(IsPublicAddress)) return null;
                }

                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                browser.DOMContentLoaded += (_, _) => ready.TrySetResult(true);
                browser.NavigationCompleted += (_, e) => { if (!e.IsSuccess) ready.TrySetResult(false); };
                browser.Navigate(address.AbsoluteUri);
                if (!await ready.Task.WaitAsync(token)) return null;

                return await CapturePaintAsync(browser, firstFrame, token);
            }
            finally { controller.Close(); }
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or ArgumentException
            or IOException or UnauthorizedAccessException or COMException or NotSupportedException or System.Net.Sockets.SocketException
            or DllNotFoundException or WebView2RuntimeNotFoundException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    static async Task<BitmapSource> CapturePaintAsync(CoreWebView2 browser, Action<BitmapSource> firstFrame,
        CancellationToken token)
    {
        // A JS-rendered page may paint its navigation before it paints its article or channel.
        const string readiness = """
            (() => {
                if (!performance.getEntriesByName('first-contentful-paint').length) return 0;
                const visible = el => {
                    const r = el.getBoundingClientRect();
                    return r.width > 0 && r.height > 0 && r.bottom > 0 && r.top < innerHeight;
                };
                const content = document.contentType.startsWith('image/') ||
                    Array.from(document.querySelectorAll('h1, main p, article p, body > p'))
                        .some(el => visible(el) && el.textContent.trim());
                if (!content) return 1;
                return Array.from(document.images).some(img => !img.complete && visible(img)) ? 1 : 2;
            })()
            """;
        var elapsed = Stopwatch.StartNew();
        bool shown = false;
        do
        {
            string paint = await browser.ExecuteScriptAsync(readiness).WaitAsync(token);
            if (paint == "2")
            {
                // The first frame is already visible. Let newly hydrated text and images paint.
                if (shown) await Task.Delay(300, token);
                break;
            }
            if (!shown && paint == "1")
            {
                firstFrame(await SnapshotAsync(browser, token));
                shown = true;
            }
            await Task.Delay(shown ? 180 : 65, token);
        } while (elapsed.ElapsedMilliseconds < 3400);

        return await SnapshotAsync(browser, token);
    }

    static async Task<BitmapSource> SnapshotAsync(CoreWebView2 browser, CancellationToken token)
    {
        using var stream = new MemoryStream();
        await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, stream).WaitAsync(token);
        stream.Position = 0;
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        image.Freeze();
        return image;
    }

    static async Task CloseWhenCreatedAsync(Task<CoreWebView2Controller> pending)
    {
        try { (await pending).Close(); }
        catch (Exception) { /* The preview already closed while initialization was pending. */ }
    }

    internal static Task<string> ConfigureAsync(CoreWebView2Environment environment, CoreWebView2 browser)
    {
        browser.IsMuted = true;
        browser.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Strict;
        browser.Settings.AreDefaultScriptDialogsEnabled = false;
        browser.Settings.AreHostObjectsAllowed = false;
        browser.Settings.IsWebMessageEnabled = false;
        browser.Settings.IsGeneralAutofillEnabled = false;
        browser.Settings.IsPasswordAutosaveEnabled = false;
        browser.NewWindowRequested += (_, e) => e.Handled = true;
        browser.FrameNavigationStarting += (_, e) => e.Cancel = true;
        browser.PermissionRequested += (_, e) => { e.State = CoreWebView2PermissionState.Deny; e.SavesInProfile = false; };
        browser.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
        browser.BasicAuthenticationRequested += (_, e) => e.Cancel = true;
        browser.ClientCertificateRequested += (_, e) => { e.Handled = true; e.Cancel = true; };
        browser.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;

        int navigations = 0;
        browser.NavigationStarting += (_, e) =>
        {
            e.Cancel = navigations >= 6 || (navigations > 0 && !e.IsRedirected)
                || !ClipItem.IsPlainLink(e.Uri) || BlockRequest(e.Uri, CoreWebView2WebResourceContext.Document);
            if (!e.Cancel) navigations++;
        };
        browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        // Имя проверяется не только текстом: редирект или fetch на имя, которое резолвится в адрес локальной сети, тоже режется.
        // shortcut: Chromium резолвит имя сам ещё раз, так что DNS rebinding между двумя запросами не закрыт; закрывать прокси с фиксированным адресом.
        var verdicts = new Dictionary<string, Task<bool>>(StringComparer.OrdinalIgnoreCase);
        browser.WebResourceRequested += async (_, e) =>
        {
            if (BlockRequest(e.Request.Uri, e.ResourceContext)) { e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", ""); return; }
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) || uri.HostNameType != UriHostNameType.Dns) return;
            if (!verdicts.TryGetValue(uri.IdnHost, out var verdict)) verdicts[uri.IdnHost] = verdict = PublicHostAsync(uri.IdnHost);
            if (verdict.IsCompleted) { if (!verdict.Result) e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", ""); return; }
            var deferral = e.GetDeferral();
            try { if (!await verdict) e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", ""); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { } // превью уже закрыто
            finally { try { deferral.Complete(); } catch (Exception ex) when (ex is COMException or InvalidOperationException) { } }
        };

        // Custom players can fetch segments with script and use MediaSource, bypassing the Media request category.
        return browser.AddScriptToExecuteOnDocumentCreatedAsync("""
            (() => {
                const pause = HTMLMediaElement.prototype.pause;
                Object.defineProperty(HTMLMediaElement.prototype, 'play', {
                    value: () => Promise.reject(new DOMException('Preview playback blocked', 'NotAllowedError'))
                });
                document.addEventListener('play', event => pause.call(event.target), true);
                Object.defineProperty(window, 'MediaSource', { value: undefined });
                Object.defineProperty(window, 'ManagedMediaSource', { value: undefined });

                const blocked = 'video, audio, iframe, object, embed, ins.adsbygoogle, [data-ad-slot],'
                    + ' [data-ad-unit], [data-ad-client], .advertisement, .ad-banner, .ad-container,'
                    + ' .ad-slot, .ad-break, [aria-label="Advertisement"], [data-testid="ad"]';
                const hide = element => {
                    const media = element.matches('video, audio');
                    const property = media ? 'visibility' : 'display';
                    const value = media ? 'hidden' : 'none';
                    if (element.style.getPropertyValue(property) !== value)
                        element.style.setProperty(property, value, 'important');
                };
                const scan = node => {
                    if (!(node instanceof Element)) return;
                    if (node.matches(blocked)) hide(node);
                    node.querySelectorAll(blocked).forEach(hide);
                };
                new MutationObserver(records => {
                    for (const record of records) {
                        if (record.type === 'attributes' && record.target.matches(blocked)) hide(record.target);
                        record.addedNodes.forEach(scan);
                    }
                }).observe(document, { childList: true, subtree: true, attributes: true,
                    attributeFilter: ['class', 'data-ad-slot', 'data-ad-unit', 'data-ad-client', 'aria-label', 'data-testid'] });
            })();
            """);
    }
}
