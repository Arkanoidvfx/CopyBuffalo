using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ArkCopyBuffer;

/// <param name="Lang">Язык клетки из японской, китайской или корейской группы; у остальных не задан.</param>
/// <param name="Found">Клетка найдена по чтению (ki → 木) и живёт, пока в поиске этот запрос.</param>
/// <param name="Reading">Кана, из которой конвертер Windows собрал слово.</param>
public sealed record SymbolItem(string Char, string Group, bool Pinned, string? Lang = null, bool Found = false, string? Reading = null)
{
    public string Code => string.Join(" ", Char.EnumerateRunes().Select(r => $"U+{r.Value:X4}"));

    /// <summary>Чей это знак: от него зависят начертание (один код 直 в Японии и Китае рисуют по-разному) и порядок чтений.</summary>
    public string? Script { get; } = Lang ?? Cjk.LangOf(Char);

    /// <summary>
    /// То, что набирают с обычной клавиатуры. Буква без диакритики: ć, Č → c; æ → ae. Кана и чамо — латиницей: き → ki, ㅎ → h.
    /// </summary>
    public string Base { get; } = Cjk.Typed(Char) ?? string.Concat(Char.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        // Эти буквы Unicode не раскладывает на основу и знак.
        .Select(c => char.ToLowerInvariant(c) switch
        {
            'ß' or 'ẞ' => "ss", 'æ' => "ae", 'œ' => "oe", 'þ' => "th", 'ø' => "o", 'đ' or 'ð' => "d", 'ł' => "l",
            'ı' => "i", 'ħ' => "h", 'ŧ' => "t", 'ŋ' => "n", 'ə' => "e", 'ґ' => "г", var plain => plain.ToString(),
        }));

    /// <summary>Сколько клеток сетки занимает: слово (作ります) в одну не помещается.</summary>
    public int Span { get; } = new StringInfo(Char).LengthInTextElements is > 1 and var glyphs ? (int)Math.Ceiling((glyphs * 18 + 12) / 40.0) : 1;

    public FontFamily Face => CjkFace.Of(Script);

    /// <summary>Карточка чтения для подсказки. Считается, когда подсказку открыли: таблицы чтений не нужны, пока на знак не навели.</summary>
    public IReadOnlyList<TipEntry>? Tip => Cjk.Describe(Char, Script, Reading);

    /// <summary>Чтение и значение одной строкой — для экранного диктора.</summary>
    public string Spoken => Cjk.Spoken(Char, Script);
}

/// <summary>
/// Начертание по языку знака: один и тот же код (直, 骨) в Японии, Китае и Корее рисуют по-разному.
/// Все три — лица вшитого Noto Sans CJK, языковые пакеты Windows не нужны.
/// </summary>
static class CjkFace
{
    static readonly FontFamily Plain = new("Segoe UI, Segoe UI Symbol, Cambria Math");
    static readonly FontFamily Ja = Noto("JP"), Ko = Noto("KR");
    static readonly FontFamily Zh = Noto(UiText.Language switch { "zh-Hant" => "TC", "zh-HK" => "HK", _ => "SC" });

    static FontFamily Noto(string face) => new(new Uri("pack://application:,,,/"), $"./Assets/Fonts/#Noto Sans CJK {face}, Segoe UI");

    internal static FontFamily Of(string? script) => script switch { Cjk.Ja => Ja, Cjk.Zh => Zh, Cjk.Ko => Ko, _ => Plain };
}

/// <summary>
/// Сетка клеток 40×40 с переносом. Слово (作ります) занимает несколько клеток подряд.
/// Клетку измеряем размером, который от ширины панели не зависит: при её изменении сотни клеток не измеряются заново.
/// </summary>
sealed class CellPanel : Panel
{
    const double Cell = 40;

    protected override Size MeasureOverride(Size available) => Flow(available.Width, arrange: false);

    protected override Size ArrangeOverride(Size final)
    {
        Flow(final.Width, arrange: true);
        return final;
    }

    Size Flow(double width, bool arrange)
    {
        int columns = double.IsInfinity(width) ? int.MaxValue : Math.Max(1, (int)(width / Cell));
        int column = 0, row = 0, widest = 0;
        foreach (UIElement child in InternalChildren)
        {
            // Слово шире самой панели сжимается до строки.
            int span = Math.Min(columns, (child as FrameworkElement)?.DataContext is SymbolItem item ? item.Span : 1);
            if (span > columns - column) { column = 0; row++; }
            if (arrange) child.Arrange(new Rect(column * Cell, row * Cell, span * Cell, Cell));
            else child.Measure(new Size(span * Cell, Cell));
            column += span;
            widest = Math.Max(widest, column);
        }
        return new Size(widest * Cell, InternalChildren.Count == 0 ? 0 : (row + 1) * Cell);
    }
}

/// <summary>Список клеток, который умеет сменить весь хвост одним событием: вид перестраивается один раз, а не на каждую клетку.</summary>
public sealed class SymbolCells : ObservableCollection<SymbolItem>
{
    public void ReplaceTail(int start, IReadOnlyList<SymbolItem> tail)
    {
        var items = (List<SymbolItem>)Items;
        items.RemoveRange(start, items.Count - start);
        items.AddRange(tail);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

/// <summary>
/// Вкладка «Символы»: набор как у Win+V плюс закреплённые пользователем — группой сверху.
/// Закреплённые символы не секрет, поэтому обычный JSON рядом с историей.
/// За постоянными клетками идут найденные по чтению: кандзи, ханьцзы и хангыль тысячами в сетку не положить.
/// </summary>
sealed class SymbolCatalog
{
    public static readonly string PinnedGroup = UiText.T("Закреплённые");

    const string Hiragana = "あ い う え お か き く け こ さ し す せ そ た ち つ て と な に ぬ ね の は ひ ふ へ ほ ま み む め も や ゆ よ ら り る れ ろ わ を ん "
        + "が ぎ ぐ げ ご ざ じ ず ぜ ぞ だ ぢ づ で ど ば び ぶ べ ぼ ぱ ぴ ぷ ぺ ぽ ぁ ぃ ぅ ぇ ぉ っ ゃ ゅ ょ";

    static bool Traditional => UiText.Language is "zh-Hant" or "zh-HK";

    /// <param name="Lang">Группа японская, китайская или корейская.</param>
    /// <param name="Table">Порядок знаков — сама таблица (годзюон, чамо): частые вперёд не выходят.</param>
    readonly record struct SymbolGroup(string Name, string Chars, string? Lang = null, bool Table = false);

    static readonly SymbolGroup[] Groups =
    [
        new(UiText.T("Пунктуация"), "« » „ “ ” ‘ ’ ‚ … — – ‐ • · ‹ › ¡ ¿ § ¶ † ‡ ‰ ′ ″ ‼ ‽ ※ © ® ™ ℗ № ° ¹ ² ³ ⁰ ⁴ ⁵ ⁶ ⁷ ⁸ ⁹ ₀ ₁ ₂ ₃ ¦ ¨ ¯ ´ ¸ ˜"),
        new(UiText.T("Валюты"), "₽ $ € £ ¥ ¢ ₴ ₸ ₹ ₩ ₪ ₫ ₺ ₼ ₾ ₿ ƒ ¤ ₱ ₲ ₵ ₡ ₦ ₭ ₮ ₣ ₤ ₨ ₳"),
        new(UiText.T("Стрелки"), "← ↑ → ↓ ↔ ↕ ↖ ↗ ↘ ↙ ⇐ ⇑ ⇒ ⇓ ⇔ ⇕ ↩ ↪ ↺ ↻ ⟵ ⟶ ⟷ ➜ ➔ ➤ ⤴ ⤵ ⇄ ⇆"),
        new(UiText.T("Математика"), "± ∓ × ÷ − ≠ ≈ ≡ ≤ ≥ ≪ ≫ √ ∛ ∞ ∑ ∏ ∫ ∂ ∆ ∇ ∈ ∉ ∩ ∪ ⊂ ⊃ ⊆ ⊇ ∅ ∀ ∃ ¬ ∧ ∨ ⊕ ⊗ ∝ ∠ ⊥ ∥ ½ ⅓ ⅔ ¼ ¾ ⅛ π µ ℓ ℃ ℉"),
        new($"{UiText.T("Греческий")} α–ω", "α β γ δ ε ζ η θ ι κ λ μ ν ξ ο π ρ σ ς τ υ φ χ ψ ω"),
        new($"{UiText.T("Греческий")} Α–Ω", "Α Β Γ Δ Ε Ζ Η Θ Ι Κ Λ Μ Ν Ξ Ο Π Ρ Σ Τ Υ Φ Χ Ψ Ω"),
        new($"{UiText.T("Латиница")} a–z", "à á â ã ä å æ ā ă ą ǎ ạ ả ấ ầ ẩ ẫ ậ ắ ằ ẳ ẵ ặ ç ć ĉ ċ č ð ď đ ḍ è é ê ë ē ĕ ė ę ě ə ẹ ẻ ẽ ế ề ể ễ ệ ĝ ğ ġ ģ ǧ ĥ ħ ḥ ì í î ï ĩ ī ĭ į ı ǐ ỉ ị ĵ ķ ǩ ḳ ĺ ļ ľ ł ñ ń ņ ň ŋ ò ó ô õ ö ø ō ŏ ő œ ơ ǒ ǫ ọ ỏ ố ồ ổ ỗ ộ ớ ờ ở ỡ ợ ŕ ŗ ř ß ś ŝ ş š ș ṣ þ ţ ť ŧ ț ṭ ù ú û ü ũ ū ŭ ů ű ų ư ǔ ǖ ǘ ǚ ǜ ụ ủ ứ ừ ử ữ ự ŵ ẁ ẃ ẅ ý ÿ ŷ ỳ ỵ ỷ ỹ ź ż ž"),
        new($"{UiText.T("Латиница")} A–Z", "À Á Â Ã Ä Å Æ Ā Ă Ą Ǎ Ạ Ả Ấ Ầ Ẩ Ẫ Ậ Ắ Ằ Ẳ Ẵ Ặ Ç Ć Ĉ Ċ Č Ð Ď Đ Ḍ È É Ê Ë Ē Ĕ Ė Ę Ě Ə Ẹ Ẻ Ẽ Ế Ề Ể Ễ Ệ Ĝ Ğ Ġ Ģ Ǧ Ĥ Ħ Ḥ Ì Í Î Ï Ĩ Ī Ĭ Į İ Ǐ Ỉ Ị Ĵ Ķ Ǩ Ḳ Ĺ Ļ Ľ Ł Ñ Ń Ņ Ň Ŋ Ò Ó Ô Õ Ö Ø Ō Ŏ Ő Œ Ơ Ǒ Ǫ Ọ Ỏ Ố Ồ Ổ Ỗ Ộ Ớ Ờ Ở Ỡ Ợ Ŕ Ŗ Ř ẞ Ś Ŝ Ş Š Ș Ṣ Þ Ţ Ť Ŧ Ț Ṭ Ù Ú Û Ü Ũ Ū Ŭ Ů Ű Ų Ư Ǔ Ǖ Ǘ Ǚ Ǜ Ụ Ủ Ứ Ừ Ử Ữ Ự Ŵ Ẁ Ẃ Ẅ Ý Ÿ Ŷ Ỳ Ỵ Ỷ Ỹ Ź Ż Ž"),
        new($"{UiText.T("Кириллица")} а–я", "ё ї і є ґ ў ј љ њ ћ џ ђ ѓ ќ"),
        new($"{UiText.T("Кириллица")} А–Я", "Ё Ї І Є Ґ Ў Ј Љ Њ Ћ Џ Ђ Ѓ Ќ"),
        new(UiText.T("Фигуры"), "■ □ ▪ ▫ ▬ ▲ △ ▶ ▷ ▼ ▽ ◀ ◁ ◆ ◇ ○ ◎ ● ◐ ◑ ★ ☆ ♠ ♣ ♥ ♦ ♤ ♧ ♡ ♢ ✓ ✔ ✕ ✖ ✗ ✘ ☐ ☑ ☒ ✦ ✧ ❖"),
        new(UiText.T("Прочее"), "♪ ♫ ☀ ☁ ☂ ☃ ☎ ☕ ☘ ☯ ☮ ☢ ☣ ⚠ ⚡ ✂ ✈ ✉ ✎ ✏ ⌘ ⌥ ⇧ ⌫ ⏎ ⎋ ⌨ ℮ ∴ ∵"),
        // Новые группы в конце: привычные остаются на своих местах.
        new(UiText.T("Хирагана"), Hiragana, Cjk.Ja, Table: true),
        new(UiText.T("Катакана"), Cjk.ToKatakana(Hiragana) + " ヴ ー", Cjk.Ja, Table: true),
        // Сто самых частых; остальные находятся по пиньиню. Список печёт tools/Bake-Cjk.ps1: упрощённые и традиционные.
        new(UiText.T("Китайский"), Cjk.Lines("frequent.txt").ElementAt(Traditional ? 1 : 0), Cjk.Zh),
        new(UiText.T("Корейский"), string.Join(' ', (Cjk.Consonants + Cjk.VowelJamo).AsEnumerable()), Cjk.Ko, Table: true),
    ];

    // Найденные по чтению идут после постоянных, каждая своей группой: «a» по-прежнему сначала даёт à.
    static readonly string[] FoundLangs = [Cjk.Ja, Cjk.Zh, Cjk.Ko];
    static readonly string[] FoundGroups = [UiText.T("Японский"), UiText.T("Китайский"), UiText.T("Корейский")];
    const int MaxWords = 12;

    readonly string _path;
    readonly string _usagePath;
    readonly List<string> _pinned = [];
    readonly Dictionary<string, int> _uses = []; // сколько раз символ вставили: частые идут первыми в своей группе
    Dictionary<string, SymbolItem> _cells = []; // постоянные клетки каны и чамо: найденное их не повторяет
    int _staticCount; // столько клеток постоянных; за ними — найденные по запросу
    bool _usageChanged, _byUse = true;

    /// <summary>Частые первыми. Выключено: обычный порядок, но счёт идёт, и включённая снова сортировка знает привычки.</summary>
    public bool ByUse { get => _byUse; set { if (_byUse != value) { _byUse = value; _usageChanged = true; } } }

    /// <summary>Плоский список для ListBox с группировкой: закреплённые, категории, затем найденное по запросу.</summary>
    public SymbolCells Items { get; } = new();

    /// <summary>Запрос, по которому собран хвост найденных клеток. Вид фильтрует по нему же.</summary>
    public string Query { get; private set; } = "";

    public SymbolCatalog(string path)
    {
        _path = path;
        _usagePath = Path.ChangeExtension(path, ".usage.json");
        try
        {
            if (File.Exists(path)) _pinned.AddRange(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? []);
        }
        catch (JsonException) { } // битый файл закреплённых — не повод не запускаться; перезапишется при следующем закреплении
        try
        {
            if (File.Exists(_usagePath)) _uses = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(_usagePath)) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { } // без счётчиков порядок обычный
        Rebuild();
    }

    public bool IsPinned(string ch) => _pinned.Contains(ch);

    public void TogglePin(string ch)
    {
        if (!_pinned.Remove(ch)) _pinned.Add(ch);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(_pinned));
        Rebuild();
    }

    /// <summary>Символ вставили или скопировали. Порядок меняет Reorder, чтобы клетки не прыгали под мышью.</summary>
    public void Use(string ch)
    {
        // shortcut: счётчики не стареют; если привычки сменятся и старые символы будут мешать — ввести затухание.
        _uses[ch] = _uses.GetValueOrDefault(ch) + 1;
        _usageChanged = true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_usagePath)!);
            File.WriteAllText(_usagePath, JsonSerializer.Serialize(_uses));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // счётчик не должен мешать вставке
    }

    /// <summary>Двигает только изменившиеся символы: пересборка всей сетки задержала бы следующий показ.</summary>
    public void Reorder()
    {
        if (!_usageChanged) return;
        _usageChanged = false;
        var want = Ordered().ToList();
        // Частые встают в начало группы, а возвращаются вглубь: идём с того края, где двигать придётся только их.
        for (int n = 0; n < want.Count; n++)
        {
            int i = _byUse ? n : want.Count - 1 - n;
            if (Items[i] != want[i]) Items.Move(Items.IndexOf(want[i]), i);
        }
    }

    /// <summary>
    /// Новый запрос: хвост найденных клеток меняется целиком, одним событием. Вид по нему перестраивается сам —
    /// отдельный Refresh построил бы каждую клетку дважды.
    /// </summary>
    /// <returns>false, если запрос тот же и ничего не тронуто.</returns>
    public bool SetQuery(string query)
    {
        if (query == Query) return false;
        Query = query;
        Items.ReplaceTail(_staticCount, FoundFor(query));
        return true;
    }

    List<SymbolItem> FoundFor(string query)
    {
        var found = new List<SymbolItem>();
        var seen = new HashSet<string>();
        foreach (var (text, lang) in Cjk.Search(query, Traditional))
        {
            // き уже стоит в «Хирагане» и находится по тем же буквам: второй такой клетки не нужно.
            if (_cells.TryGetValue(text, out var cell) && Matches(cell, query) || !seen.Add(text)) continue;
            found.Add(new SymbolItem(text, FoundGroups[Array.IndexOf(FoundLangs, lang)], _pinned.Contains(text), lang, Found: true));
        }
        // Вставленное раньше — первым в своём языке; сортировка устойчивая, остальные остаются по частоте в языке.
        return _byUse ? [.. found.OrderBy(f => Array.IndexOf(FoundLangs, f.Lang)).ThenByDescending(f => _uses.GetValueOrDefault(f.Char))] : found;
    }

    /// <summary>
    /// Слова от конвертера Windows (つくります → 作ります) приходят на мгновение позже клеток и встают сразу за каной,
    /// перед кандзи. Запрос успел смениться — слова уже не нужны.
    /// </summary>
    public void AddWords(string query, string kana, IEnumerable<string> words)
    {
        if (query != Query) return;
        var have = Items.Skip(_staticCount).Select(i => i.Char).ToHashSet();
        int at = _staticCount;
        while (at < Items.Count && Items[at].Lang == Cjk.Ja && !Items[at].Char.Any(c => Cjk.IsHan(c))) at++;
        foreach (string word in words.Where(w => have.Add(w) && !(_cells.TryGetValue(w, out var cell) && Matches(cell, query))).Take(MaxWords))
            Items.Insert(at++, new SymbolItem(word, FoundGroups[0], _pinned.Contains(word), Cjk.Ja, Found: true, Reading: kana));
    }

    void Rebuild()
    {
        // Найденное остаётся на месте: закрепили слово — оно не должно пропасть из-под выделения.
        var found = Items.Skip(_staticCount).Select(i => i with { Pinned = _pinned.Contains(i.Char) }).ToList();
        var cells = Ordered().ToList();
        _staticCount = cells.Count;
        _cells = cells.Where(c => c.Lang is Cjk.Ja or Cjk.Ko).DistinctBy(c => c.Char).ToDictionary(c => c.Char);
        cells.AddRange(found);
        Items.ReplaceTail(0, cells);
    }

    IEnumerable<SymbolItem> Ordered()
    {
        foreach (var ch in _pinned) yield return new SymbolItem(ch, PinnedGroup, true);
        foreach (var group in Groups)
        {
            var chars = group.Chars.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct();
            foreach (var ch in group.Table ? chars : chars.OrderByDescending(c => _byUse ? _uses.GetValueOrDefault(c) : 0))
                yield return new SymbolItem(ch, group.Name, _pinned.Contains(ch), group.Lang);
        }
    }

    /// <summary>
    /// Поиск: сам символ, то, что набирают с клавиатуры (c → ć, č; ki → き), код (2014, U+2014) или название группы («валют»).
    /// Найденное по чтению подходит всегда: оно и собрано по этому запросу.
    /// </summary>
    public static bool Matches(SymbolItem s, string q)
    {
        if (q.Length == 0 || s.Found) return true;
        var hex = q.StartsWith("U+", StringComparison.OrdinalIgnoreCase) ? q[2..] : q;
        return s.Char == q
            || s.Base.StartsWith(q, StringComparison.OrdinalIgnoreCase)
            || s.Char.EnumerateRunes().Any(r => r.Value.ToString("X4").Equals(hex, StringComparison.OrdinalIgnoreCase))
            || GroupMatches(s, q);
    }

    static bool GroupMatches(SymbolItem s, string q)
    {
        const StringComparison ignoreCase = StringComparison.CurrentCultureIgnoreCase;
        string group = s.Group;
        // Кану и хангыль набирают слогами: «ka» — это か, а не начало слова Katakana. Их группа открывается только полным названием.
        if (s.Lang != null) return group.Equals(q, ignoreCase);
        // Иероглиф значим и один («货» в «货币»).
        if (char.GetUnicodeCategory(q[0]) == UnicodeCategory.OtherLetter) return group.Contains(q, ignoreCase);
        // Буквами — начало слова, от трёх: две буквы стали слогом, и «ha» не должно открывать Shapes, а «re» — Greek.
        if (q.Length < 3) return false;
        for (int i = 0; i + q.Length <= group.Length; i++)
            if ((i == 0 || group[i - 1] == ' ') && string.Compare(group, i, q, 0, q.Length, ignoreCase) == 0) return true;
        return false;
    }
}
