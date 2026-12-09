using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ArkCopyBuffer;

/// <summary>Окно, куда уходит вставка: имя процесса и заголовок, по ним выбирается замена приложения.</summary>
sealed record PasteTarget(string Process, string Title)
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, char[] text, int max);
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    /// <summary>
    /// Программы с видимым окном верхнего уровня, кроме нас: имя процесса и заголовок, по имени. Один проход EnumWindows:
    /// Process.MainWindowHandle перебирает все окна для каждого процесса, и список открывался 1–2 с.
    /// Спрятанные окна (cloaked: фоновые UWP, TextInputHost) не берём.
    /// </summary>
    internal static List<(string Process, string Title)> Running()
    {
        var apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<uint, string?>();
        string self = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
        var title = new char[512];
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero
                || DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            int length = GetWindowText(hwnd, title, title.Length);
            if (length <= 0) return true;
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (!names.TryGetValue(pid, out var name)) names[pid] = name = Native.ProcessPath(pid) is { } path ? AppIcons.Name(Path.GetFileNameWithoutExtension(path), path) : null;
            if (name != null && !name.Equals(self, StringComparison.OrdinalIgnoreCase)) apps.TryAdd(name, new string(title, 0, length));
            return true;
        }, IntPtr.Zero);
        return [.. apps.Select(a => (a.Key, a.Value)).OrderBy(a => a.Key, StringComparer.CurrentCultureIgnoreCase)];
    }

    internal static PasteTarget? Of(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        string process;
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); process = AppIcons.Name(p.ProcessName, Native.ProcessPath(pid)); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { process = ""; }
        var title = new char[512];
        return new(process, new string(title, 0, Math.Max(0, GetWindowText(hwnd, title, title.Length))));
    }
}

/// <summary>Своя замена для приложения: App — имя процесса (Telegram, chrome) или часть заголовка окна.</summary>
sealed record AppReplacement(string App = "", string To = "")
{
    internal bool Matches(PasteTarget? target)
    {
        var app = App.Trim();
        if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app[..^4];
        return target != null && app.Length > 0
            && (target.Process.Equals(app, StringComparison.OrdinalIgnoreCase) || target.Title.Contains(app, StringComparison.OrdinalIgnoreCase));
    }
}

sealed record ReplacementProfile(bool Enabled = true, string From = "", string To = "", AppReplacement[]? Apps = null)
{
    public AppReplacement[] Apps { get; init; } = Apps ?? [];
    internal string ToFor(PasteTarget? target) => Apps.FirstOrDefault(a => a.Matches(target))?.To ?? To;
    /// <summary>Без строк, где не вписано ни приложение, ни замена: их оставляет «Добавить приложение».</summary>
    internal ReplacementProfile WithoutBlankApps() => this with { Apps = [.. Apps.Where(a => a.App.Trim().Length > 0 || a.To.Length > 0)] };
}

/// <summary>Профили автозамены по порядку списка; Target — окно вставки (null — неизвестно, берётся общая замена).</summary>
sealed record PasteReplacement(ReplacementProfile[] Profiles, PasteTarget? Target = null)
{
    public const int MaxRuleLength = 256, MaxProfiles = 50, MaxApps = 20;
    internal const int MaxExpandedText = 2_000_000;

    internal sealed class LimitExceededException : Exception;

    public PasteReplacement() : this([]) { }
    public PasteReplacement(bool enabled, string from, string to) : this([new ReplacementProfile(enabled, from, to)]) { }

    internal bool Active => Profiles.Any(p => p.Enabled && p.From.Length > 0);
    internal PasteReplacement Into(IntPtr hwnd) => hwnd == IntPtr.Zero ? this : this with { Target = PasteTarget.Of(hwnd) };
    /// <summary>Есть ли в тексте что заменять хоть для какого-то приложения.</summary>
    internal bool Touches(string text) => Profiles.Any(p => p.Enabled && p.From.Length > 0 && text.Contains(p.From, StringComparison.Ordinal));

    public string? For(ClipItem item, int remainingGrowth = MaxExpandedText, string? textOverride = null)
    {
        if (item.IsSensitive || item.IsMedia || item.IsImage || item.IsNodeGraph)
            return null;

        string text = textOverride ?? item.Text, result = text;
        long limit = Math.Min(Math.Max(text.Length, MaxExpandedText), (long)text.Length + remainingGrowth);
        // Профили идут по порядку: следующий видит результат предыдущего.
        foreach (var profile in Profiles)
            if (profile.Enabled && ReplaceAll(result, profile.From, profile.ToFor(Target), limit) is { } replaced) result = replaced;
        return result == text ? null : result;
    }

    internal static string? ReplaceAll(string text, string from, string to, long limit)
    {
        if (from.Length == 0 || from == to) return null;
        int match = text.IndexOf(from, StringComparison.Ordinal);
        if (match < 0) return null;

        long outputLength = text.Length;
        if (to.Length != from.Length && (to.Length > from.Length || outputLength > limit))
        {
            do
            {
                outputLength += to.Length - from.Length;
                if (to.Length > from.Length && outputLength > limit) throw new LimitExceededException();
                match = text.IndexOf(from, match + from.Length, StringComparison.Ordinal);
            } while (match >= 0);
        }
        if (outputLength > limit) throw new LimitExceededException();
        return text.Replace(from, to, StringComparison.Ordinal);
    }

    internal static bool Valid(ReplacementProfile[]? profiles) =>
        profiles != null && profiles.Length <= MaxProfiles && profiles.All(p => p is { From: { Length: <= MaxRuleLength }, To: { Length: <= MaxRuleLength } }
            && p.Apps.Length <= MaxApps && p.Apps.All(a => a is { App: { Length: <= MaxRuleLength }, To: { Length: <= MaxRuleLength } }));

    internal string ToJson() => JsonSerializer.Serialize(Profiles.Select(p => p.WithoutBlankApps()));

    internal static PasteReplacement FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<ReplacementProfile[]>(json) is var profiles && Valid(profiles) ? new([.. profiles!.Select(p => p.WithoutBlankApps())]) : new(); }
        catch (JsonException) { return new(); }
    }

    internal static void SelfTest(Action<bool, string> check)
    {
        var rule = new PasteReplacement(true, "-", "вн");
        var item = new ClipItem { Text = "ЯС42-000839-2", Html = "<b>ЯС42-000839-2</b>" };
        check(rule.For(item) == "ЯС42вн000839вн2" && item.Text == "ЯС42-000839-2", "paste replacement is literal and leaves history intact");
        check(new PasteReplacement(false, "-", "вн").For(item) == null && new PasteReplacement(true, "", "вн").For(item) == null
            && new PasteReplacement(true, "_", "вн").For(item) == null, "disabled, empty and unmatched rules keep original clipboard formats");
        check(new PasteReplacement(true, "-2", "").For(item) == "ЯС42-000839" &&
            new PasteReplacement(true, "-", "--").For(new ClipItem { Text = "-" }) == "--", "paste replacement handles sequences, deletion and nonrecursive output");
        check(rule.For(new ClipItem { Text = item.Text, IsSensitive = true }) == null &&
            rule.For(new ClipItem { Text = item.Text, MediaKind = "folder" }) == null, "paste replacement skips secrets and files");
        bool rejected = false;
        try { _ = rule.For(new ClipItem { Text = new string('-', 1_000_001) }); }
        catch (LimitExceededException) { rejected = true; }
        check(rejected, "paste replacement rejects oversized output before allocating it");

        var apps = new PasteReplacement([new ReplacementProfile(true, "зв", "вн", [new("Telegram", "ПП"), new("ERP.exe", "12"), new("", "x")])]);
        var code = new ClipItem { Text = "ЯС42зв0321312" };
        check(apps.For(code) == "ЯС42вн0321312"
            && (apps with { Target = new("Notepad", "Untitled - Notepad") }).For(code) == "ЯС42вн0321312"
            && (apps with { Target = new("telegram", "Work chat") }).For(code) == "ЯС42ПП0321312"
            && (apps with { Target = new("chrome", "Orders - erp - Google Chrome") }).For(code) == "ЯС42120321312"
            && (apps with { Target = new("erp", "") }).For(code) == "ЯС42120321312",
            "paste replacement picks the app's own variant by process name or window title, otherwise the common one");
        var two = new PasteReplacement([new ReplacementProfile(true, "зв", "вн"), new ReplacementProfile(false, "42", "!"), new ReplacementProfile(true, "ЯС", "YS")]);
        check(two.For(code) == "YS42вн0321312" && two.Touches(code.Text) && !two.Touches("ЯЯ 42") && !new PasteReplacement().Active,
            "paste replacement applies every enabled profile in list order");
        var restored = FromJson(apps.ToJson());
        check(FromJson(new PasteReplacement([new ReplacementProfile(true, "a", "b", [new(), new(" ", ""), new("", "x"), new("Telegram", "")])]).ToJson()).Profiles
            is [{ Apps: [{ App: "", To: "x" }, { App: "Telegram", To: "" }] }]
            && FromJson("""[{"From":"a","Apps":[{"App":"","To":""}]}]""").Profiles is [{ Apps: [] }],
            "paste replacement drops app rows left completely blank");
        check(restored.Profiles is [{ From: "зв", To: "вн", Apps: [{ App: "Telegram", To: "ПП" }, _, _] }]
            && FromJson("not json").Profiles.Length == 0 && FromJson("null").Profiles.Length == 0
            && FromJson($$"""[{"From":"{{new string('a', MaxRuleLength + 1)}}"}]""").Profiles.Length == 0
            && FromJson("""[{"From":"a"}]""").Profiles is [{ Enabled: true, To: "", Apps: [] }],
            "paste replacement profiles survive storage and reject damaged or oversized data");
    }
}
