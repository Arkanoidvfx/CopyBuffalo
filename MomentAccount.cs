using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ArkCopyBuffer;

/// <summary>
/// Аккаунт Moment Player на этом ПК. У плеера нет входа по почте: аккаунт — это случайный party_id в его профиле,
/// поэтому «подключить» значит найти его здесь и запомнить. Берём только id, имя и номер аватара:
/// токен из того же файла даёт полный контроль над аккаунтом (друзья, комнаты, пауза) и CopyBuffalo не нужен.
/// Правила имени и аватара по умолчанию — те же, что в moment_party.lua (default_nick, social.avatar_of).
/// </summary>
sealed partial record MomentAccount(string Id, string Nick, int Avatar)
{
    const int AvatarMax = 20;
    static readonly string[] NickFirst =
    [
        "Sosok", "Krab", "Shlepa", "Baton", "Kompot", "Pelmen", "Shashlik", "Karas",
        "Gus", "Zhmyh", "Bobr", "Sugrob", "Kabachok", "Ogurchik", "Vatrushka", "Pirozhok",
    ];
    static readonly string[] NickSecond =
    [
        "Prikol", "Kusok", "Baron", "Turbo", "Lord", "Master", "Enjoyer", "Krutoy",
        "Legenda", "Furor", "Magnat", "Vibe", "Shustrik", "Gigant", "Pupok", "Patron",
    ];

    [GeneratedRegex(@"\A[0-9a-f]{32}\z")] private static partial Regex IdPattern();
    [GeneratedRegex(@"[\p{Cc}""\\]")] private static partial Regex NickJunk();

    static string ProfileDir => Path.Combine(
        Environment.GetEnvironmentVariable("MOMENTSUITE_APPDATA_ROOT") is { Length: > 0 } root
            ? root : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MomentSuite"),
        "portable_config", "script-opts");

    /// <summary>null — плеер не установлен, ни разу не выходил в сеть или файл повреждён.</summary>
    public static MomentAccount? Find() => Find(ProfileDir);

    internal static MomentAccount? Find(string dir)
    {
        try
        {
            string identity = Path.Combine(dir, "moment-party-identity.json");
            // Файлы по ~200 байт; больший — не тот файл, читать его в память незачем.
            if (new FileInfo(identity) is not { Exists: true, Length: < 4096 }) return null;
            string id;
            using (var json = JsonDocument.Parse(File.ReadAllBytes(identity)))
            {
                if (json.RootElement.ValueKind != JsonValueKind.Object
                    || !json.RootElement.TryGetProperty("party_id", out var value)
                    || value.ValueKind != JsonValueKind.String) return null;
                id = value.GetString()!;
            }
            if (!IdPattern().IsMatch(id)) return null;

            string? nick = null;
            int avatar = 0;
            string conf = Path.Combine(dir, "moment-party.conf");
            if (new FileInfo(conf) is { Exists: true, Length: < 4096 })
                foreach (string line in File.ReadLines(conf))
                {
                    if (line.StartsWith("nick=")) nick = line[5..];
                    else if (line.StartsWith("avatar=") && int.TryParse(line[7..], out int n)) avatar = n;
                }
            return Describe(id, nick, avatar);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static bool IsId([NotNullWhen(true)] string? id) => id != null && IdPattern().IsMatch(id);

    /// <summary>
    /// Лицо профиля по правилам плеера, откуда бы оно ни пришло (с диска или с сервера через Discord). Имя рисуется в настройках:
    /// чистим его и проверяем длину как сервер (2..24 знака), иначе — имя по умолчанию; аватар вне 1..20 — тоже по умолчанию.
    /// </summary>
    internal static MomentAccount Describe(string id, string? nick, int avatar)
    {
        nick = nick == null ? null : NickJunk().Replace(nick, "").Trim();
        if (nick == null || nick.EnumerateRunes().Count() is < 2 or > 24)
            nick = NickFirst[Convert.ToInt32(id[..4], 16) % NickFirst.Length] + NickSecond[Convert.ToInt32(id[4..8], 16) % NickSecond.Length];
        if (avatar is < 1 or > AvatarMax) avatar = Convert.ToInt32(id[8..14], 16) % AvatarMax + 1;
        return new MomentAccount(id, nick, avatar);
    }

    /// <summary>Скин таймлайна выпал владельцу подключённого аккаунта (плеер на этом ПК или вход через Discord): тогда он есть и в CopyBuffalo.</summary>
    public static bool Unlocked(string skin) => Linked && Find() != null && OwnsTimeline(skin) || DiscordAccount.Cached()?.Owned.Contains(skin) == true;

    public static bool OwnsTimeline(string skin) => ReadOwnedTimelines().Contains(skin);
    public static IReadOnlySet<string> ReadOwnedTimelines() => ReadOwnedTimelines(ProfileDir);

    /// <summary>Сохранение коллекции плеера: owned — карта «id скина таймлайна → true». Читаем только её; не прочли — скина нет.</summary>
    static HashSet<string> ReadOwnedTimelines(string dir)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            string save = Path.Combine(dir, "moment-gacha-state-v2.json");
            if (new FileInfo(save) is not { Exists: true, Length: < 1 << 20 }) return result; // настоящее — около 16 КБ
            using var json = JsonDocument.Parse(File.ReadAllBytes(save));
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("owned", out var owned)
                && owned.ValueKind == JsonValueKind.Object)
                foreach (var entry in owned.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.True) result.Add(entry.Name);
                    else result.Remove(entry.Name);
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return result;
    }

    /// <summary>Картинка аватара из установленного плеера; null — плеер стоит в другом месте, рисуем первую букву имени.</summary>
    public string? AvatarFile()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MomentSuite.MomentPlayer", "current", "assets", "avatars", $"{Avatar:00}.png");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Найденный аккаунт подключён сам: владельцу нечего решать, пока он не захочет отключить. В реестре лежит только отказ ("off").
    /// Id, который писали прежние сборки, читается как «подключён».
    /// </summary>
    public static bool Linked
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(App.SettingsKey);
            return key?.GetValue("MomentAccount") as string != "off";
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(App.SettingsKey);
            if (value) key.DeleteValue("MomentAccount", throwOnMissingValue: false);
            else key.SetValue("MomentAccount", "off", RegistryValueKind.String);
        }
    }

    internal static void SelfTest(string dir, Action<bool, string> check)
    {
        string profile = Path.Combine(dir, "moment-account");
        Directory.CreateDirectory(profile);
        string identity = Path.Combine(profile, "moment-party-identity.json"), conf = Path.Combine(profile, "moment-party.conf");
        const string id = "00010002000013aabbccddeeff001122";
        check(Find(profile) == null, "moment account: no profile, no account");

        File.WriteAllText(identity, $$"""{"created_at":"2026-01-01T00:00:00Z","token":"{{new string('a', 64)}}","party_id":"{{id}}"}""");
        var derived = Find(profile);
        // h1=1 → Krab, h2=2 → Baron; 0x000013 = 19 → аватар 20.
        check(derived is { Id: id, Nick: "KrabBaron", Avatar: 20 }, "moment account: default nick and avatar follow the player's rule");
        check(!derived!.ToString().Contains("aaaa"), "moment account: the token never leaves the file");

        File.WriteAllText(conf, "enabled=1\nallow_control=1\nnick=  Бобр \"Turbo\"\\ \navatar=8\n");
        check(Find(profile) is { Nick: "Бобр Turbo", Avatar: 8 }, "moment account: nick and avatar come from the player's settings");

        File.WriteAllText(conf, $"nick={new string('x', 25)}\navatar=99\n");
        check(Find(profile) is { Nick: "KrabBaron", Avatar: 20 }, "moment account: an out-of-range nick or avatar falls back");

        string save = Path.Combine(profile, "moment-gacha-state-v2.json");
        check(ReadOwnedTimelines(profile).Count == 0, "moment skins: no save, no skin");
        File.WriteAllText(save, """{"owned":{"orbit":true,"coral":true,"lava":false},"marker_owned":{"marker_copper":true},"equipped":"orbit"}""");
        var collection = ReadOwnedTimelines(profile);
        check(collection.SetEquals(["orbit", "coral"]),
            "moment skins: only a timeline skin the save marks as owned counts");
        File.WriteAllText(save, """{"owned":["orbit"]}""");
        check(ReadOwnedTimelines(profile).Count == 0 && collection.Contains("orbit"), "moment skins: a new refresh reads the new save and the previous snapshot stays consistent");
        File.WriteAllText(save, "{ \"owned\": {\"orbit\": tr");
        check(ReadOwnedTimelines(profile).Count == 0, "moment skins: a damaged save gives nothing");

        File.WriteAllText(identity, """{"party_id":"../../evil","token":"x"}""");
        check(Find(profile) == null, "moment account: a malformed id is refused");
        File.WriteAllText(identity, JsonSerializer.Serialize(new { party_id = id + "\n" }));
        check(Find(profile) == null, "moment account: a trailing line break is outside the 32-character identity");
        File.WriteAllText(identity, "{ not json");
        check(Find(profile) == null, "moment account: a damaged file is no account");
    }
}
