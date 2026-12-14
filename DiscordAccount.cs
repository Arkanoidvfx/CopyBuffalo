using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArkCopyBuffer;

/// <summary>Профиль Moment Player с сервера плеера: лицо, которое видят друзья, и id выпавших скинов таймлайна.</summary>
sealed record DiscordProfile(MomentAccount Account, IReadOnlySet<string> Owned);

/// <summary>
/// Вход через Discord. Аккаунт плеера на этом ПК CopyBuffalo читает с диска (MomentAccount); этот вход берёт тот же профиль
/// с сервера плеера, поэтому скины открыты и там, где плеера нет: другой компьютер, Windows после переустановки.
/// Сервер — Moment_Player telemetry/worker/src/account.ts, раздел «CopyBuffalo»: отдаёт только id, ник, аватар и id скинов,
/// писать в профиль отсюда нельзя. Сессия — наш случайный секрет: на диске под DPAPI текущего пользователя, на сервере
/// только его SHA-256, через браузер он не ходит. Шесть цифр страница спрашивает всякий раз, когда профиль есть:
/// без них пересланная ссылка на Discord открывала бы чужой профиль одним щелчком.
/// </summary>
static partial class DiscordAccount
{
    const string Server = "https://moment-telemetry.arkanoidvfx.workers.dev";
    const int OwnedMax = 500;
    static readonly byte[] Entropy = "CopyBuffalo.Discord.v1"u8.ToArray();
    static readonly object Gate = new();

    /// <summary>null — входа нет и не будет: так в проверках, пока они не подставят свой файл. Путь задаёт только настоящий запуск (App).</summary>
    internal static string? StatePath;
    internal static HttpClient Http = NewClient(new HttpClientHandler());
    internal static TimeSpan PollEvery = TimeSpan.FromSeconds(2);

    internal static HttpClient NewClient(HttpMessageHandler handler)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri(Server), Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 20 };
        // Представляемся, как обновления: край Cloudflare перед этим сервером отвечал 403 безликому агенту Python.
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CopyBuffalo/{AppUpdater.VersionText}");
        return http;
    }

    [GeneratedRegex(@"\Acb[0-9a-f]{32}\z")] private static partial Regex LoginIdPattern();
    [GeneratedRegex(@"\A[0-9]{6}\z")] private static partial Regex CodePattern();
    [GeneratedRegex(@"\A[a-z0-9_]{1,40}\z")] private static partial Regex SkinIdPattern();

    internal sealed record Login(string Id, string Code, Uri Page, DateTime Until, string Secret);
    internal enum Outcome { Pending, Linked, NoProfile, Expired }

    /// <summary>Сервер ответил не так, как обещает API. Transient — 5xx: опрос входа переживает его, как обрыв связи.</summary>
    internal sealed class ServerError(string what, bool transient = false) : Exception(what)
    {
        public bool Transient { get; } = transient;
    }

    /// <summary>Что лежит на диске: секрет сессии и последний ответ сервера, проверенный, как при получении.</summary>
    sealed record Stored(string Secret, string PartyId, string? Nick, int Avatar, string[] Owned);

    /// <summary>Новый вход: страница Discord и код для неё. Секрет рождается здесь и станет сессией, когда вход завершится.</summary>
    internal static async Task<Login> StartAsync(CancellationToken cancel)
    {
        string secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var (status, json) = await Call("start", secret, null, cancel).ConfigureAwait(false);
        using (json)
        {
            if (json == null) throw Unexpected("start", status); // 503 — у сервера нет приложения Discord, 404 — сервер старше этого входа
            var root = json.RootElement;
            string id = Text(root, "login_id") ?? "", code = Text(root, "code") ?? "";
            // Адрес откроется в браузере: только страница входа Discord, никакой другой.
            if (!LoginIdPattern().IsMatch(id) || !CodePattern().IsMatch(code) || !Uri.TryCreate(Text(root, "url"), UriKind.Absolute, out var page)
                || page.Scheme != Uri.UriSchemeHttps || page.Host != "discord.com" || !page.IsDefaultPort || page.AbsolutePath != "/oauth2/authorize")
                throw new ServerError("start: unexpected answer");
            int seconds = root.TryGetProperty("expires_in", out var expires) && expires.ValueKind == JsonValueKind.Number
                && expires.TryGetInt32(out int s) && s is > 0 and <= 3600 ? s : 600;
            return new Login(id, code, page, DateTime.UtcNow.AddSeconds(seconds), secret);
        }
    }

    /// <summary>Один опрос входа. Linked — сессия и профиль уже на диске.</summary>
    internal static async Task<(Outcome Outcome, DiscordProfile? Profile)> FinishAsync(Login login, CancellationToken cancel)
    {
        var (status, json) = await Call("finish", login.Secret, new { login_id = login.Id }, cancel).ConfigureAwait(false);
        using (json)
        {
            if (status == HttpStatusCode.NotFound) return (Outcome.Expired, null);
            if (json == null) throw Unexpected("finish", status);
            switch (Text(json.RootElement, "status"))
            {
                case "pending": return (Outcome.Pending, null);
                case "no_profile": return (Outcome.NoProfile, null);
                case "linked":
                    var stored = Read(json.RootElement, login.Secret) ?? throw new ServerError("finish: unexpected profile");
                    Write(stored);
                    return (Outcome.Linked, Profile(stored));
                default: throw new ServerError("finish: unexpected status");
            }
        }
    }

    /// <summary>Профиль заново с сервера. null — входа нет или он закончился (Discord отключили в плеере, профиль убрали): сессия стёрта.</summary>
    internal static async Task<DiscordProfile?> RefreshAsync(CancellationToken cancel)
    {
        if (Load() is not { } stored) return null;
        var (status, json) = await Call("profile", stored.Secret, null, cancel).ConfigureAwait(false);
        using (json)
        {
            if (status == HttpStatusCode.Unauthorized) { Forget(stored.Secret); return null; }
            if (json == null) throw Unexpected("profile", status);
            var fresh = Read(json.RootElement, stored.Secret) ?? throw new ServerError("profile: unexpected answer");
            return Write(fresh, replacing: stored.Secret) ? Profile(fresh) : Cached();
        }
    }

    /// <summary>
    /// Выход: здесь сессия стирается сразу, до запроса. Сервер забывает её, если связь есть; если нет — она остаётся там
    /// среди десяти последних и без стёртого секрета ничего не открывает.
    /// </summary>
    internal static async Task SignOutAsync()
    {
        if (Load() is not { } stored) return;
        Forget(stored.Secret);
        try { (_, var json) = await Call("signout", stored.Secret, null, CancellationToken.None).ConfigureAwait(false); json?.Dispose(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ServerError) { }
    }

    /// <summary>Последний профиль с сервера, без сети: по нему открываются скины при запуске. null — входа нет.</summary>
    internal static DiscordProfile? Cached() => Load() is { } stored ? Profile(stored) : null;

    static DiscordProfile Profile(Stored s) => new(MomentAccount.Describe(s.PartyId, s.Nick, s.Avatar), s.Owned.ToHashSet(StringComparer.Ordinal));

    static async Task<(HttpStatusCode Status, JsonDocument? Json)> Call(string call, string secret, object? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/account/app/" + call)
        {
            Content = new StringContent(body == null ? "{}" : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        using var answer = await Http.SendAsync(request, cancel).ConfigureAwait(false);
        if (answer.StatusCode != HttpStatusCode.OK) return (answer.StatusCode, null);
        string text = await answer.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        try { return (answer.StatusCode, JsonDocument.Parse(text)); }
        catch (JsonException) { throw new ServerError($"{call}: not JSON"); }
    }

    static ServerError Unexpected(string call, HttpStatusCode status) => new($"{call}: HTTP {(int)status}", transient: (int)status >= 500);

    static string? Text(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Ответ сервера с профилем. Ник и аватар проверит MomentAccount.Describe; скины — только похожие на id, не больше OwnedMax.</summary>
    static Stored? Read(JsonElement root, string secret)
    {
        string? id = Text(root, "party_id");
        if (!MomentAccount.IsId(id) || !root.TryGetProperty("owned", out var owned) || owned.ValueKind != JsonValueKind.Array) return null;
        int avatar = root.TryGetProperty("avatar", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out int n) ? n : 0;
        var skins = new List<string>();
        foreach (var skin in owned.EnumerateArray())
            if (skin.ValueKind == JsonValueKind.String && skin.GetString() is { } name && SkinIdPattern().IsMatch(name) && skins.Count < OwnedMax) skins.Add(name);
        return new Stored(secret, id, Text(root, "nick"), avatar, skins.Distinct().ToArray());
    }

    static Stored? Load()
    {
        if (StatePath is not { } path) return null;
        lock (Gate)
            try
            {
                if (new FileInfo(path) is not { Exists: true, Length: > 0 and < 64 << 10 }) return null;
                var s = JsonSerializer.Deserialize<Stored>(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
                return s is { Secret.Length: >= 32 and <= 128, Owned: not null } && MomentAccount.IsId(s.PartyId)
                    ? s with { Owned = s.Owned.Where(id => id != null && SkinIdPattern().IsMatch(id)).Take(OwnedMax).ToArray() } : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }

    /// <summary>replacing — секрет, которому отвечал сервер: если, пока шёл запрос, вышли или вошли заново, старый ответ сессию не воскрешает.</summary>
    static bool Write(Stored s, string? replacing = null)
    {
        string path = StatePath ?? throw new InvalidOperationException("Discord sign-in is off in this run");
        lock (Gate)
        {
            if (replacing != null && Load()?.Secret != replacing) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(s), Entropy, DataProtectionScope.CurrentUser));
            File.Move(temp, path, overwrite: true); // атомарная замена: обрыв посреди записи не оставляет полфайла
            return true;
        }
    }

    static void Forget(string secret)
    {
        if (StatePath is not { } path) return;
        lock (Gate)
            try { if (Load()?.Secret == secret) File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
    }

    /// <summary>Сервер подменён обработчиком: проверяется клиент целиком, от ответов сервера до файла на диске.</summary>
    internal static void SelfTest(string dir, Action<bool, string> check)
    {
        var (path, http, poll) = (StatePath, Http, PollEvery);
        check(Cached() == null, "discord: a run without a state file has no sign-in");
        const string id = "00010002000013aabbccddeeff001122";
        string Page(string host = "discord.com") => $"https://{host}/oauth2/authorize?response_type=code&client_id=1&scope=identify&state=cb{new string('a', 32)}";
        string profile = $$"""{"party_id":"{{id}}","nick":null,"avatar":0,"owned":["orbit","../x","galaxy",5,"orbit"],"save_at":"2026-12-14 10:00:00"}""";
        var answers = new Dictionary<string, (HttpStatusCode, string)>();
        var seen = new List<(string Call, string? Secret)>();
        Action? during = null;
        StatePath = Path.Combine(dir, "discord", "discord.dat");
        Http = NewClient(new FakeServer(request =>
        {
            string call = request.RequestUri!.AbsolutePath["/v1/account/app/".Length..];
            seen.Add((call, request.Headers.Authorization?.Parameter));
            during?.Invoke();
            return answers.TryGetValue(call, out var answer) ? answer : (HttpStatusCode.NotFound, """{"error":"not_found"}""");
        }));
        T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();
        try
        {
            answers["start"] = (HttpStatusCode.OK, $$"""{"login_id":"cb{{new string('a', 32)}}","code":"042917","url":"{{Page()}}","expires_in":600}""");
            var login = Run(StartAsync(CancellationToken.None));
            check(login is { Code: "042917" } && login.Page.Host == "discord.com" && login.Until > DateTime.UtcNow.AddMinutes(9)
                && seen[^1] is ("start", { Length: 64 } bearer) && bearer == login.Secret && Regex.IsMatch(bearer, "^[0-9a-f]{64}$"),
                "discord: start sends a fresh 64-hex secret as the bearer and returns Discord's page and the code");
            foreach (var (bad, what) in new[] { (Page("evil.example"), "another host"), (Page().Replace("https:", "http:"), "plain http"), (Page("discord.com:8443"), "another port") })
            {
                answers["start"] = (HttpStatusCode.OK, $$"""{"login_id":"cb{{new string('a', 32)}}","code":"042917","url":"{{bad}}"}""");
                check(Throws<ServerError>(() => StartAsync(CancellationToken.None)), $"discord: a sign-in page on {what} is never opened");
            }
            answers["start"] = (HttpStatusCode.ServiceUnavailable, """{"error":"not_configured"}""");
            check(Throws<ServerError>(() => StartAsync(CancellationToken.None)), "discord: a server without Discord says so instead of starting");

            answers["finish"] = (HttpStatusCode.OK, """{"status":"pending"}""");
            check(Run(FinishAsync(login, CancellationToken.None)).Outcome == Outcome.Pending && seen[^1] == ("finish", login.Secret), "discord: finish polls with the same secret");
            answers["finish"] = (HttpStatusCode.OK, """{"status":"no_profile"}""");
            check(Run(FinishAsync(login, CancellationToken.None)).Outcome == Outcome.NoProfile && Cached() == null, "discord: a Discord user without a profile signs nothing in");
            answers["finish"] = (HttpStatusCode.NotFound, """{"error":"login_expired"}""");
            check(Run(FinishAsync(login, CancellationToken.None)).Outcome == Outcome.Expired, "discord: an expired sign-in ends");
            answers["finish"] = (HttpStatusCode.BadGateway, "");
            check(Throws<ServerError>(() => FinishAsync(login, CancellationToken.None), e => e.Transient), "discord: a 5xx while polling is transient");

            answers["finish"] = (HttpStatusCode.OK, profile.Replace("{", """{"status":"linked",""", StringComparison.Ordinal));
            var (outcome, linked) = Run(FinishAsync(login, CancellationToken.None));
            // h1=1 → Krab, h2=2 → Baron; 0x000013 = 19 → аватар 20 (правила плеера, как в MomentAccount).
            check(outcome == Outcome.Linked && linked is { Account: { Id: id, Nick: "KrabBaron", Avatar: 20 } } && linked.Owned.SetEquals(["orbit", "galaxy"]),
                "discord: a linked profile keeps only skin-like ids and falls back to the player's default nick and avatar");
            byte[] onDisk = File.ReadAllBytes(StatePath);
            check(Cached() is { Account.Nick: "KrabBaron" } cached && cached.Owned.SetEquals(linked!.Owned)
                && !Encoding.UTF8.GetString(onDisk).Contains(login.Secret, StringComparison.Ordinal) && !Encoding.UTF8.GetString(onDisk).Contains("orbit", StringComparison.Ordinal),
                "discord: the session and profile survive a restart, sealed with DPAPI");

            answers["profile"] = (HttpStatusCode.OK, profile.Replace("\"nick\":null", "\"nick\":\"Бобр\"").Replace("\"galaxy\",", "\"ritual\","));
            check(Run(RefreshAsync(CancellationToken.None)) is { Account.Nick: "Бобр" } fresh && fresh.Owned.SetEquals(["orbit", "ritual"])
                && Cached()!.Owned.Contains("ritual") && seen[^1] == ("profile", login.Secret), "discord: a refresh brings new skins and keeps them");
            answers["profile"] = (HttpStatusCode.ServiceUnavailable, "");
            check(Throws<ServerError>(() => RefreshAsync(CancellationToken.None)) && Cached()!.Owned.Contains("ritual"), "discord: a server error keeps the last profile");

            // Выход, пока ответ сервера в пути: ответ не должен вернуть стёртую сессию.
            answers["profile"] = (HttpStatusCode.OK, profile);
            during = () => { during = null; Forget(login.Secret); };
            check(Run(RefreshAsync(CancellationToken.None)) == null && !File.Exists(StatePath), "discord: a refresh answered after sign-out does not resurrect the session");
            Write(Read(JsonDocument.Parse(profile).RootElement, login.Secret)!);

            answers["profile"] = (HttpStatusCode.Unauthorized, """{"error":"signed_out"}""");
            check(Run(RefreshAsync(CancellationToken.None)) == null && Cached() == null && !File.Exists(StatePath),
                "discord: a session the player ended (unlink, «not mine») is forgotten here");

            Write(Read(JsonDocument.Parse(profile).RootElement, login.Secret)!);
            answers["signout"] = (HttpStatusCode.OK, """{"ok":true}""");
            SignOutAsync().GetAwaiter().GetResult();
            check(Cached() == null && seen[^1] == ("signout", login.Secret), "discord: sign-out forgets the session here and on the server");
            Write(Read(JsonDocument.Parse(profile).RootElement, login.Secret)!);
            during = () => throw new HttpRequestException("offline");
            SignOutAsync().GetAwaiter().GetResult();
            during = null;
            check(Cached() == null, "discord: sign-out without a connection still signs out here");

            File.WriteAllBytes(StatePath, [1, 2, 3]);
            check(Cached() == null, "discord: a damaged state file is no sign-in");
            File.WriteAllBytes(StatePath, ProtectedData.Protect("""{"Secret":"short","PartyId":"x","Owned":[]}"""u8.ToArray(), Entropy, DataProtectionScope.CurrentUser));
            check(Cached() == null, "discord: a state file with a bad secret or id is refused");
        }
        finally
        {
            (StatePath, Http, PollEvery) = (path, http, poll);
        }

        static bool Throws<TException>(Func<Task> call, Func<TException, bool>? match = null) where TException : Exception
        {
            try { call().GetAwaiter().GetResult(); return false; }
            catch (TException ex) { return match?.Invoke(ex) ?? true; }
        }
    }

    internal sealed class FakeServer(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var (status, body) = answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
