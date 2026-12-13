using System.IO;
using System.Text;

namespace ArkCopyBuffer;

/// <summary>One labelled line of the reading card: "On  サク、サ".</summary>
public sealed record TipRow(string Label, string Value);

/// <summary>One glyph or word of the reading card shown over a CJK cell.</summary>
public sealed record TipEntry(string Glyph, string Lang, IReadOnlyList<TipRow> Rows, string Meaning)
{
    /// <summary>A word, not one glyph: the card puts its reading under it instead of beside it.</summary>
    public bool Wide { get; } = new System.Globalization.StringInfo(Glyph).LengthInTextElements > 1;

    public System.Windows.Media.FontFamily Face => CjkFace.Of(Lang);
}

/// <summary>
/// Japanese, Chinese and Korean for the Symbols tab: what Latin letters type which glyph, and what a glyph reads and means.
/// Kana and hangul are composed by rule. Kanji and hanzi come from two baked tables (tools/Bake-Cjk.ps1), loaded on first use.
/// </summary>
static class Cjk
{
    internal const string Ja = "ja", Zh = "zh", Ko = "ko";
    /// <summary>A reading shared by hundreds of characters (shi, ki) would bury the other languages under it.</summary>
    const int Cap = 80;

    // ---------- kana ----------

    // Romaji → hiragana. The first spelling of a kana is the one shown back; later ones are only accepted as input.
    const string Syllables = """
        a あ i い u う e え o お
        ka か ki き ku く ke け ko こ  sa さ shi し su す se せ so そ  ta た chi ち tsu つ te て to と
        na な ni に nu ぬ ne ね no の  ha は hi ひ fu ふ he へ ho ほ  ma ま mi み mu む me め mo も
        ya や yu ゆ yo よ  ra ら ri り ru る re れ ro ろ  wa わ wo を
        ga が gi ぎ gu ぐ ge げ go ご  za ざ ji じ zu ず ze ぜ zo ぞ  da だ di ぢ du づ de で do ど
        ba ば bi び bu ぶ be べ bo ぼ  pa ぱ pi ぴ pu ぷ pe ぺ po ぽ
        kya きゃ kyu きゅ kyo きょ  sha しゃ shu しゅ sho しょ  cha ちゃ chu ちゅ cho ちょ  nya にゃ nyu にゅ nyo にょ
        hya ひゃ hyu ひゅ hyo ひょ  mya みゃ myu みゅ myo みょ  rya りゃ ryu りゅ ryo りょ
        gya ぎゃ gyu ぎゅ gyo ぎょ  ja じゃ ju じゅ jo じょ  bya びゃ byu びゅ byo びょ  pya ぴゃ pyu ぴゅ pyo ぴょ
        xa ぁ xi ぃ xu ぅ xe ぇ xo ぉ xya ゃ xyu ゅ xyo ょ xtsu っ vu ゔ
        si し ti ち tu つ hu ふ zi じ  sya しゃ syu しゅ syo しょ  tya ちゃ tyu ちゅ tyo ちょ
        zya じゃ zyu じゅ zyo じょ  jya じゃ jyu じゅ jyo じょ  la ぁ li ぃ lu ぅ le ぇ lo ぉ xtu っ ltu っ
        fa ふぁ fi ふぃ fe ふぇ fo ふぉ she しぇ je じぇ che ちぇ wi うぃ we うぇ va ゔぁ vi ゔぃ ve ゔぇ vo ゔぉ
        """;

    static readonly Dictionary<string, string> ToHira = [];
    static readonly Dictionary<string, string> FromHira = [];

    static Cjk()
    {
        var parts = Syllables.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i += 2)
        {
            ToHira[parts[i]] = parts[i + 1];
            FromHira.TryAdd(parts[i + 1], parts[i]);
        }
        FromHira["ん"] = "n";
    }

    static bool IsVowel(char c) => c is 'a' or 'i' or 'u' or 'e' or 'o';
    static bool IsKana(int c) => c is >= 0x3041 and <= 0x30FF;
    static bool IsSyllable(int c) => c is >= 0xAC00 and <= 0xD7A3;
    static bool IsJamo(int c) => c is >= 0x3131 and <= 0x3163;
    internal static bool IsHan(int c) => c is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;

    internal static string ToKatakana(string kana) => string.Create(kana.Length, kana, (span, s) =>
    {
        for (int i = 0; i < s.Length; i++) span[i] = s[i] is >= 'ぁ' and <= 'ゖ' ? (char)(s[i] + 0x60) : s[i];
    });

    internal static string ToHiragana(string kana) => string.Create(kana.Length, kana, (span, s) =>
    {
        for (int i = 0; i < s.Length; i++) span[i] = s[i] is >= 'ァ' and <= 'ヶ' ? (char)(s[i] - 0x60) : s[i];
    });

    /// <summary>
    /// Lower-case romaji → hiragana, the way a Japanese keyboard reads it: konichiwa → こにちわ, kitte → きって,
    /// shinbun → しんぶん. Null when any part is not a syllable, so "the" or "xq" never turn into kana.
    /// </summary>
    internal static string? ToKana(string q)
    {
        if (q.Length is 0 or > 40) return null;
        var kana = new StringBuilder(q.Length);
        for (int i = 0; i < q.Length;)
        {
            char c = q[i], next = i + 1 < q.Length ? q[i + 1] : '\0';
            if (c == '-')
            {
                if (kana.Length == 0) return null;
                kana.Append('ー'); i++;
                continue;
            }
            // A doubled consonant is the small っ: kitte, zasshi, matcha.
            if (c is >= 'a' and <= 'z' && c != 'n' && !IsVowel(c) && (next == c || c == 't' && next == 'c') && i + 2 < q.Length)
            {
                kana.Append('っ'); i++;
                continue;
            }
            int length = Math.Min(4, q.Length - i);
            for (; length > 0; length--)
                if (ToHira.TryGetValue(q.Substring(i, length), out var syllable)) { kana.Append(syllable); break; }
            if (length > 0) { i += length; continue; }
            // ん is an n that starts no syllable; old Hepburn writes it m before b and p (shimbun).
            if (c == 'n' || c == 'm' && next is 'b' or 'p')
            {
                kana.Append('ん'); i++;
                // n' separates it from a vowel (kin'en); a second n is the keyboard's way to type the same ん.
                bool startsSyllable = i + 1 < q.Length && (IsVowel(q[i + 1]) || q[i + 1] == 'y');
                if (c == 'n' && i < q.Length && (q[i] == '\'' || q[i] == 'n' && !startsSyllable)) i++;
                continue;
            }
            return null;
        }
        return kana.ToString();
    }

    /// <summary>Kana → Hepburn romaji; null if the text is not all kana.</summary>
    internal static string? Romaji(string kana)
    {
        if (kana.Length == 0 || !IsKana(kana[0])) return null;
        string h = ToHiragana(kana);
        var romaji = new StringBuilder(h.Length * 2);
        for (int i = 0; i < h.Length; i++)
        {
            if (h[i] == 'ー') { romaji.Append('-'); continue; }
            if (h[i] == 'っ' && i + 1 < h.Length && SyllableAt(h, i + 1, out _) is { Length: > 0 } after)
            {
                romaji.Append(after.StartsWith("ch") ? 't' : after[0]);
                continue;
            }
            if (SyllableAt(h, i, out int used) is not { } syllable) return null;
            romaji.Append(syllable);
            i += used - 1;
            if (syllable == "n" && i + 1 < h.Length && SyllableAt(h, i + 1, out _) is { Length: > 0 } following && (IsVowel(following[0]) || following[0] == 'y'))
                romaji.Append('\'');
        }
        return romaji.ToString();
    }

    static string? SyllableAt(string hiragana, int i, out int used)
    {
        used = 2;
        if (i + 1 < hiragana.Length && FromHira.TryGetValue(hiragana.Substring(i, 2), out var pair)) return pair;
        used = 1;
        return FromHira.GetValueOrDefault(hiragana.Substring(i, 1));
    }

    // ---------- hangul ----------

    static readonly string[] Initials = ["g", "kk", "n", "d", "tt", "r", "m", "b", "pp", "s", "ss", "", "j", "jj", "ch", "k", "t", "p", "h"];
    static readonly string[] Vowels = ["a", "ae", "ya", "yae", "eo", "e", "yeo", "ye", "o", "wa", "wae", "oe", "yo", "u", "wo", "we", "wi", "yu", "eu", "ui", "i"];
    static readonly string[] Finals = ["", "k", "k", "k", "n", "n", "n", "t", "l", "k", "m", "l", "l", "l", "p", "l", "m", "p", "p", "t", "t", "ng", "t", "t", "k", "t", "p", "t"];
    internal const string Consonants = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    internal const string VowelJamo = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    const string FinalJamo = " ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";
    static readonly string[] ConsonantNames = ["giyeok", "ssanggiyeok", "nieun", "digeut", "ssangdigeut", "rieul", "mieum", "bieup", "ssangbieup",
        "siot", "ssangsiot", "ieung", "jieut", "ssangjieut", "chieut", "kieuk", "tieut", "pieup", "hieut"];

    // What may be typed, longest first. A final t is written ㅅ: the commonest of the letters that all sound t there.
    static readonly (string Typed, int Index)[] TypedInitials = [("kk", 1), ("tt", 4), ("pp", 8), ("ss", 10), ("sh", 9), ("jj", 13), ("ch", 14),
        ("g", 0), ("n", 2), ("d", 3), ("r", 5), ("l", 5), ("m", 6), ("b", 7), ("s", 9), ("j", 12), ("k", 15), ("t", 16), ("p", 17), ("h", 18)];
    static readonly (string Typed, int Index)[] TypedVowels = [.. Vowels.Select((v, i) => (v, i)).OrderByDescending(v => v.v.Length)];
    static readonly (string Typed, int Index)[] TypedFinals = [("g", 1), ("k", 1), ("n", 4), ("d", 7), ("l", 8), ("r", 8), ("m", 16), ("b", 17), ("p", 17),
        ("s", 19), ("t", 19), ("j", 22), ("h", 27), ("kk", 2), ("ss", 20), ("ng", 21), ("ch", 23)];

    /// <summary>
    /// Revised Romanization → hangul syllable blocks: han → 한, annyeong → 안녕, hanguk → 한국.
    /// A consonant between vowels opens the next syllable. Null when the letters do not make whole syllables.
    /// </summary>
    internal static string? ToHangul(string q)
    {
        if (q.Length is 0 or > 40) return null;
        foreach (char c in q) if (c is < 'a' or > 'z') return null;
        var dead = new bool[q.Length + 1]; // positions no syllable sequence can start from: keeps backtracking linear
        var text = new StringBuilder(q.Length);
        return Parse(0) ? text.ToString() : null;

        bool At(int i, string typed) => string.CompareOrdinal(q, i, typed, 0, typed.Length) == 0;

        bool Parse(int i)
        {
            if (i == q.Length) return true;
            if (dead[i]) return false;
            foreach (var (typedInitial, initial) in TypedInitials.Append(("", 11)))
            {
                if (!At(i, typedInitial)) continue;
                int afterInitial = i + typedInitial.Length;
                foreach (var (typedVowel, vowel) in TypedVowels)
                {
                    if (!At(afterInitial, typedVowel)) continue;
                    int afterVowel = afterInitial + typedVowel.Length;
                    foreach (var (typedFinal, final) in TypedFinals.Prepend(("", 0)))
                    {
                        if (!At(afterVowel, typedFinal)) continue;
                        text.Append((char)(0xAC00 + (initial * 21 + vowel) * 28 + final));
                        if (Parse(afterVowel + typedFinal.Length)) return true;
                        text.Length--;
                    }
                }
            }
            dead[i] = true;
            return false;
        }
    }

    static string Romanize(string hangul)
    {
        var roman = new StringBuilder(hangul.Length * 3);
        foreach (char c in hangul)
        {
            if (!IsSyllable(c)) continue;
            int n = c - 0xAC00;
            roman.Append(Initials[n / 588]).Append(Vowels[n % 588 / 28]).Append(Finals[n % 28]);
        }
        return roman.ToString();
    }

    static string Decompose(char syllable)
    {
        int n = syllable - 0xAC00;
        string jamo = $"{Consonants[n / 588]} {VowelJamo[n % 588 / 28]}";
        return n % 28 == 0 ? jamo : $"{jamo} {FinalJamo[n % 28]}";
    }

    // ---------- what a cell answers to ----------

    /// <summary>The Latin letters that find a kana or jamo cell; null for anything else.</summary>
    internal static string? Typed(string cell)
    {
        if (cell.Length == 0) return null;
        char c = cell[0];
        if (c == 'ー') return "-";
        if (IsKana(c)) return Romaji(cell);
        if (cell.Length != 1 || !IsJamo(c)) return null;
        int consonant = Consonants.IndexOf(c);
        return consonant >= 0 ? (consonant == 11 ? "ng" : Initials[consonant]) : Vowels[VowelJamo.IndexOf(c)];
    }

    /// <summary>Script of a cell by its characters. A lone Han character belongs to the reader's language.</summary>
    internal static string? LangOf(string text)
    {
        bool han = false;
        foreach (var rune in text.EnumerateRunes())
        {
            int c = rune.Value;
            if (IsKana(c)) return Ja;
            if (IsSyllable(c) || IsJamo(c)) return Ko;
            han |= IsHan(c);
        }
        return han ? UiText.Language.StartsWith("zh") ? Zh : Ja : null;
    }

    // ---------- tables ----------

    sealed record Hanzi(string Char, char Form, int Row, int BaseRow);

    sealed class Tables
    {
        public readonly Dictionary<string, string> Kanji = new(4096); // character → its line
        public readonly Dictionary<string, List<string>> ByKana = new(8192); // hiragana reading → kanji, most used first
        public readonly Dictionary<string, string> Hanzi = new(8192);
        public readonly Dictionary<string, List<Hanzi>> ByPinyin = new(2048); // toneless syllable → hanzi, most used first
    }

    static readonly Lazy<Tables> Data = new(Load);

    /// <summary>Loads the tables off the UI thread, before the first search or tooltip needs them.</summary>
    internal static void Warm() => _ = Data.Value;

    internal static IEnumerable<string> Lines(string name)
    {
        using var stream = typeof(Cjk).Assembly.GetManifestResourceStream($"ArkCopyBuffer.Assets.Cjk.{name}")
            ?? throw new InvalidDataException($"Missing {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#') yield return line;
    }

    // The tables keep whole lines and split one only when its tooltip opens: 8700 rows of ready fields would be megabytes.
    static Tables Load()
    {
        var tables = new Tables();
        // kanji.tsv: char, on, kun, meaning, freq, grade, strokes
        foreach (string line in Lines("kanji.tsv"))
        {
            var row = line.Split('\t');
            string kanji = row[0];
            tables.Kanji[kanji] = line;
            foreach (string on in row[1].Split(' ', StringSplitOptions.RemoveEmptyEntries)) Index(ToHiragana(on));
            foreach (string kun in row[2].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                // つく.る answers to its stem and to the whole word; the hyphen only marks a prefix or suffix.
                string reading = kun.Trim('-');
                int dot = reading.IndexOf('.');
                if (dot > 0) Index(reading[..dot]);
                Index(reading.Replace(".", ""));
            }

            void Index(string reading)
            {
                if (reading.Length == 0) return;
                if (!tables.ByKana.TryGetValue(reading, out var list)) tables.ByKana[reading] = list = [];
                if (list.Count == 0 || list[^1] != kanji) list.Add(kanji);
            }
        }
        // hanzi.tsv: char, pinyin, hangul, meaning, form, count
        int rowNumber = 0, baseRow = 0;
        foreach (string line in Lines("hanzi.tsv"))
        {
            var row = line.Split('\t');
            rowNumber++;
            tables.Hanzi[row[0]] = line;
            char form = row[4].Length > 0 ? row[4][0] : ' ';
            if (form == 'J') continue; // a Japanese-only shape: readable in the tooltip, never offered as Chinese
            if (form is ' ' or 'S') baseRow = rowNumber;
            var hanzi = new Hanzi(row[0], form, rowNumber, baseRow);
            foreach (string pinyin in row[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                foreach (string key in PinyinKeys(pinyin))
                {
                    if (!tables.ByPinyin.TryGetValue(key, out var list)) tables.ByPinyin[key] = list = [];
                    if (list.Count == 0 || list[^1] != hanzi) list.Add(hanzi);
                }
        }
        return tables;
    }

    /// <summary>lǜ → "lv" as Chinese keyboards type it, and "lu" for those who do not know that.</summary>
    static IEnumerable<string> PinyinKeys(string pinyin)
    {
        var plain = new StringBuilder(pinyin.Length);
        bool umlaut = false;
        foreach (char c in pinyin.Normalize(NormalizationForm.FormD))
        {
            if (c == '̈') umlaut = true;
            else if (c is >= 'a' and <= 'z') plain.Append(c);
        }
        string key = plain.ToString();
        if (key.Length == 0) yield break;
        yield return umlaut ? key.Replace('u', 'v') : key;
        if (umlaut) yield return key;
    }

    // ---------- search ----------

    /// <summary>
    /// What the typed Latin letters spell in each language, best first. Readings match whole, never as a prefix:
    /// "ki" must not bring every kin, kiku and kita with it.
    /// </summary>
    /// <param name="traditionalFirst">A traditional form goes before its simplified one: the reader's script is Traditional Chinese.</param>
    internal static IEnumerable<(string Text, string Lang)> Search(string query, bool traditionalFirst)
    {
        if (Words(query) is not { } words) yield break;
        string q = string.Concat(words);

        if (PhraseKana(words) is { } kana)
        {
            yield return (kana, Ja);
            string katakana = ToKatakana(kana);
            if (katakana != kana) yield return (katakana, Ja);
            if (Data.Value.ByKana.TryGetValue(kana, out var kanji))
                foreach (string k in kanji.Take(Cap)) yield return (k, Ja);
        }
        if (Data.Value.ByPinyin.TryGetValue(q, out var hanzi))
            foreach (var h in (traditionalFirst ? TraditionalFirst(hanzi) : hanzi).Take(Cap)) yield return (h.Char, Zh);
        // Korean keeps its spaces: annyeong haseyo → 안녕 하세요.
        var blocks = words.Select(ToHangul).ToArray();
        if (blocks.All(b => b != null)) yield return (string.Join(' ', blocks), Ko);
    }

    /// <summary>Typed words of a query, lower-case; null when it holds anything but Latin letters, ' and - between spaces.</summary>
    static string[]? Words(string query)
    {
        string q = query.Trim().ToLowerInvariant();
        if (q.Length is 0 or > 40) return null;
        foreach (char c in q) if (c is not (>= 'a' and <= 'z' or '\'' or '-' or ' ')) return null;
        return q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Kana of a phrase typed word by word. Japanese has no spaces, and a particle typed as its own word is spelled
    /// by sound: watashi wa → わたしは, hon o → ほんを, gakkou e → がっこうへ.
    /// </summary>
    static string? PhraseKana(string[] words)
    {
        var kana = new StringBuilder();
        for (int i = 0; i < words.Length; i++)
        {
            string? part = i == 0 ? null : words[i] switch { "wa" => "は", "o" => "を", "e" => "へ", _ => null };
            if ((part ??= ToKana(words[i])) == null) return null;
            kana.Append(part);
        }
        return kana.ToString();
    }

    static List<Hanzi> TraditionalFirst(List<Hanzi> ranked)
    {
        var result = new List<Hanzi>(ranked.Count);
        foreach (var h in ranked)
        {
            int at = h.Form == 'T' ? result.FindLastIndex(r => r.Row == h.BaseRow) : -1;
            if (at >= 0) result.Insert(at, h);
            else result.Add(h);
        }
        return result;
    }

    /// <summary>Kana reading of a query, for the Windows converter; null if the query is not romaji.</summary>
    internal static string? KanaOf(string query)
    {
        return Words(query) is { } words ? PhraseKana(words) : null;
    }

    // ---------- the reading card ----------

    /// <summary>What the tooltip shows for a cell; null for a cell that is not CJK.</summary>
    /// <param name="lang">Language the cell is shown as: it picks which reading of a Han character comes first.</param>
    /// <param name="reading">Kana a converted word was typed as, when known.</param>
    internal static IReadOnlyList<TipEntry>? Describe(string text, string? lang, string? reading)
    {
        if (lang == null || text.Length == 0) return null;
        string label = UiText.T("Чтение");
        var entries = new List<TipEntry>();
        bool single = new System.Globalization.StringInfo(text).LengthInTextElements == 1;
        char first = text[0];

        if (Romaji(text) is { } romaji)
        {
            var rows = new List<TipRow> { new(label, romaji) };
            string hiragana = ToHiragana(text), katakana = ToKatakana(text);
            if (single && hiragana != katakana)
                rows.Add(text == hiragana ? new(UiText.T("Катакана"), katakana) : new(UiText.T("Хирагана"), hiragana));
            entries.Add(new(text, Ja, rows, ""));
        }
        else if (single && IsJamo(first))
        {
            var rows = new List<TipRow> { new(label, Typed(text)!) };
            int consonant = Consonants.IndexOf(first);
            if (consonant >= 0) rows.Add(new(UiText.T("Название"), ConsonantNames[consonant]));
            entries.Add(new(text, Ko, rows, ""));
        }
        else if (text.All(c => IsSyllable(c)))
        {
            var rows = new List<TipRow> { new(label, Romanize(text)) };
            if (single) rows.Add(new(UiText.T("Чамо"), Decompose(first)));
            entries.Add(new(text, Ko, rows, ""));
        }
        else
        {
            // A word: its reading if the converter gave one, then each Han character in it.
            if (!single)
                entries.Add(new(text, lang, reading != null ? [new(label, $"{reading} · {Romaji(reading)}")] : [], ""));
            var seen = new HashSet<string>();
            foreach (var rune in text.EnumerateRunes())
                if (IsHan(rune.Value) && seen.Add(rune.ToString()) && Han(rune.ToString(), lang) is { } han) entries.Add(han);
        }
        return entries.Count > 0 ? entries : null;
    }

    static TipEntry? Han(string c, string lang)
    {
        string[]? kanji = Data.Value.Kanji.GetValueOrDefault(c)?.Split('\t'), hanzi = Data.Value.Hanzi.GetValueOrDefault(c)?.Split('\t');
        if (kanji == null && hanzi == null) return null;
        var japanese = new List<TipRow>();
        var chinese = new List<TipRow>();
        if (kanji != null)
        {
            if (kanji[1].Length > 0) japanese.Add(new(UiText.T("Он"), kanji[1].Replace(" ", "、")));
            // 生 has seventeen kun readings: the card shows the main ones. The middle dot marks where okurigana begins.
            if (kanji[2].Length > 0) japanese.Add(new(UiText.T("Кун"), string.Join('、', kanji[2].Split(' ').Take(6)).Replace('.', '·')));
        }
        if (hanzi != null && hanzi[1].Length > 0) chinese.Add(new(UiText.T("Пиньинь"), hanzi[1].Replace(" ", ", ")));
        var rows = lang == Zh ? chinese.Concat(japanese).ToList() : japanese.Concat(chinese).ToList();
        if (hanzi != null && hanzi[2].Length > 0) rows.Add(new(UiText.T("Корейский"), hanzi[2].Replace(" ", ", ")));
        string? own = lang == Zh ? hanzi?[3] : kanji?[3], other = lang == Zh ? kanji?[3] : hanzi?[3];
        return new(c, lang, rows, string.IsNullOrEmpty(own) ? other ?? "" : own);
    }

    /// <summary>One line for a screen reader: the first reading and the meaning.</summary>
    internal static string Spoken(string text, string? lang)
    {
        if (Describe(text, lang, null) is not { } entries) return "";
        var first = entries[0];
        string reading = first.Rows.Count > 0 ? first.Rows[0].Value : "";
        return first.Meaning.Length > 0 ? $"{reading}; {first.Meaning}" : reading;
    }
}
