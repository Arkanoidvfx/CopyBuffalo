using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ArkCopyBuffer;

/// <summary>Самопроверка японского, китайского и корейского во вкладке «Символы»: набор латиницей, таблицы чтений, клетки, карточка.</summary>
static class SymbolsChecks
{
    internal static void SelfTest(string dir, Action<bool, string> check)
    {
        (string Typed, string? Kana)[] kana =
        [
            ("ki", "き"), ("konichiwa", "こにちわ"), ("konnichiha", "こんにちは"), ("tsukurimasu", "つくります"), ("kitte", "きって"),
            ("shinbun", "しんぶん"), ("shimbun", "しんぶん"), ("kyou", "きょう"), ("kin'en", "きんえん"), ("matcha", "まっちゃ"),
            ("honn", "ほん"), ("ra-men", "らーめん"), ("xq", null), ("the", null),
        ];
        foreach (var (typed, expected) in kana)
            check(Cjk.ToKana(typed) == expected, $"символы: кана {typed} → {expected ?? "не ромадзи"} (вышло {Cjk.ToKana(typed) ?? "null"})");
        check(Cjk.Romaji("きって") == "kitte" && Cjk.Romaji("キンエン") == "kin'en" && Cjk.Romaji("まっちゃ") == "matcha" && Cjk.Romaji("木") == null,
            "символы: кана читается обратно ромадзи");

        (string Typed, string? Hangul)[] hangul = [("han", "한"), ("annyeong", "안녕"), ("hanguk", "한국"), ("seoul", "서울"), ("xq", null)];
        foreach (var (typed, expected) in hangul)
            check(Cjk.ToHangul(typed) == expected, $"символы: хангыль {typed} → {expected ?? "не слог"} (вышло {Cjk.ToHangul(typed) ?? "null"})");

        string[] Ja(string q) => [.. Cjk.Search(q, false).Where(f => f.Lang == Cjk.Ja).Select(f => f.Text)];
        string[] Zh(string q, bool traditional = false) => [.. Cjk.Search(q, traditional).Where(f => f.Lang == Cjk.Zh).Select(f => f.Text)];
        var ki = Ja("ki");
        check(ki is ["き", "キ", ..] && ki.Contains("木") && ki.Contains("気") && !ki.Contains("金") && Cjk.Search("ki", false).Last() == ("키", Cjk.Ko),
            "символы: ki даёт кану, кандзи с чтением «ки» и хангыль, но не «кин»");
        check(Ja("tsuku").Contains("作") && Ja("tsukuru").Contains("作") && Ja("tsukurimasu") is ["つくります", "ツクリマス"],
            "символы: кандзи находится по основе и по слову целиком, глагольная форма остаётся каной");
        check(Zh("shi").Contains("是") && Zh("xing").Contains("行") && Zh("hang").Contains("行") && Zh("shi").Length is > 40 and <= 80 &&Zh("lv").Contains("绿") && Zh("lu").Contains("绿"),
            "символы: ханьцзы находятся по пиньиню без тонов, не больше 80 на чтение");
        var fa = Zh("fa"); var faTraditional = Zh("fa", traditional: true);
        check(Array.IndexOf(fa, "发") is >= 0 and var simplified && fa[simplified + 1] == "發"
              && Array.IndexOf(faTraditional, "發") is >= 0 and var ahead && ahead < Array.IndexOf(faTraditional, "发"),
            "символы: традиционная форма идёт следом за упрощённой, а в традиционном интерфейсе перед ней");
        check(Cjk.Search("Ki", false).First().Text == "き" && !Cjk.Search("ки", false).Any() && !Cjk.Search("k1", false).Any() && !Cjk.Search("", false).Any(),
            "символы: чтение набирают только латиницей, регистр не важен");
        check(Ja("watashi wa") is ["わたしは", "ワタシハ"] && Cjk.KanaOf("watashi wa") == "わたしは" && Cjk.KanaOf("konnichi wa") == "こんにちは"
              && Cjk.KanaOf("hon o yomu") == "ほんをよむ" && Cjk.KanaOf("gakkou e") == "がっこうへ"
              && Cjk.KanaOf("wa") == "わ" && Cjk.KanaOf("watashiwa") == "わたしわ" && Cjk.KanaOf(" ki  ") == "き" && Cjk.KanaOf("watashi the") == null
              && Ja("ki ")[0] == "き" && !Cjk.Search(" ", false).Any(),
            "символы: слова через пробел складываются в одну фразу, отдельные wa, o, e — частицы は, を, へ");
        check(Cjk.Search("annyeong haseyo", false).Single(f => f.Lang == Cjk.Ko).Text == "안녕 하세요" && !Cjk.Search("watashi wa", false).Any(f => f.Lang == Cjk.Zh)
              && Cjk.Describe("안녕 하세요", Cjk.Ko, null)!.All(e => e.Glyph.Trim().Length > 0),
            "символы: корейская фраза сохраняет пробел, в карточке чтения пробела нет");

        var tree = Cjk.Describe("木", Cjk.Ja, null)!.Single();
        check(tree.Rows[0].Label == UiText.T("Он") && tree.Rows[0].Value.Contains("モク") && tree.Rows[1].Value.Contains('き')
              && tree.Rows.Any(r => r.Label == UiText.T("Пиньинь") && r.Value == "mù") && tree.Meaning.Contains("tree"),
            "символы: карточка кандзи показывает он, кун, пиньинь и значение");
        var be = Cjk.Describe("是", Cjk.Zh, null)!.Single();
        check(be.Rows[0].Label == UiText.T("Пиньинь") && be.Rows[0].Value.StartsWith("shì") && be.Rows.Any(r => r.Label == UiText.T("Корейский") && r.Value.Contains('시')) && be.Meaning.Length > 0,
            "символы: карточка ханьцзы начинается с пиньиня и знает корейское чтение");
        check(Cjk.Describe("き", Cjk.Ja, null)!.Single().Rows is [{ Value: "ki" }, { Value: "キ" }]
              && Cjk.Describe("한", Cjk.Ko, null)!.Single().Rows is [{ Value: "han" }, { Value: "ㅎ ㅏ ㄴ" }]
              && Cjk.Describe("ㅎ", Cjk.Ko, null)!.Single().Rows is [{ Value: "h" }, { Value: "hieut" }]
              && Cjk.Describe("作ります", Cjk.Ja, "つくります") is [{ Glyph: "作ります", Wide: true, Rows: [{ Value: "つくります · tsukurimasu" }] }, { Glyph: "作" }]
              && Cjk.Describe("—", null, null) == null,
            "символы: карточка каны, хангыля, чамо и слова; у обычного символа её нет");

        var symbols = new SymbolCatalog(Path.Combine(dir, "symbols-cjk", "symbols.json"));
        var panel = new PanelWindow(new HistoryStore(Path.Combine(dir, "symbols-cjk", "history.dat")), symbols);
        try
        {
            void Layout() { panel.Root.Measure(new Size(392, 492)); panel.Root.Arrange(new Rect(0, 0, 392, 492)); panel.Root.UpdateLayout(); }
            SymbolItem[] Shown() => [.. panel.SymbolList.Items.Cast<SymbolItem>()];
            string First() => (panel.SymbolList.SelectedItem as SymbolItem)?.Char ?? "";
            ListBoxItem Cell(string ch) => (ListBoxItem)panel.SymbolList.ItemContainerGenerator.ContainerFromItem(Shown().First(i => i.Char == ch));

            panel.Search.Text = "ki";
            check(symbols.Query == "" && symbols.Items.All(i => !i.Found), "символы: поиск по истории не ищет кандзи");
            panel.TabSymbols.IsChecked = true;
            var cells = Shown();
            check(symbols.Query == "ki" && First() == "き" && cells[0].Char == "き" && cells.Count(i => i.Char == "き") == 1
                  && new[] { "キ", "木", "気", "키" }.All(c => cells.Any(i => i.Char == c)),
                "символы: ki показывает き первой и без повтора, за ней キ, кандзи и хангыль");
            check(cells.First(i => i.Char == "木") is { Script: Cjk.Ja, Found: true } wood && wood.Group == UiText.T("Японский")
                  && cells.Last() is { Char: "키", Script: Cjk.Ko } && cells.Last().Group == UiText.T("Корейский"),
                "символы: найденное по чтению стоит в группе своего языка");
            Layout();
            check(AutomationProperties.GetHelpText(Cell("き")) == "ki" && AutomationProperties.GetHelpText(Cell("キ")) == "",
                "символы: экранный диктор получает чтение выбранной клетки, остальные его не считают");

            int resets = 0, others = 0;
            NotifyCollectionChangedEventHandler count = (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; else others++; };
            symbols.Items.CollectionChanged += count;
            panel.Search.Text = "konichiwa";
            symbols.Items.CollectionChanged -= count;
            check(resets == 1 && others == 0 && First() == "こにちわ" && Shown() is [{ Char: "こにちわ", Span: 3 }, { Char: "コニチワ" }, ..],
                "символы: konichiwa собирает кану по слогам, список меняется одним событием");

            string shapes = UiText.T("Фигуры"), math = UiText.T("Математика");
            if (char.IsLetter(shapes[0]) && char.GetUnicodeCategory(shapes[0]) != System.Globalization.UnicodeCategory.OtherLetter)
            {
                panel.Search.Text = shapes[..2];
                check(Shown().All(i => i.Group != shapes), "символы: две буквы — слог, а не начало названия группы");
            }
            panel.Search.Text = math[..Math.Min(3, math.Length)];
            check(Shown().Any(i => i.Group == math && i.Char == "±"), "символы: группа открывается по трём буквам названия");
            panel.Search.Text = UiText.T("Катакана").ToLower();
            check(Shown().Count(i => i.Group == UiText.T("Катакана")) > 80, "символы: группа каны открывается полным названием");
            panel.Search.Text = "a";
            check(First() == "à" && Shown().Any(i => i.Char == "あ") && Shown().Any(i => i.Char == "아"), "символы: a по-прежнему сначала даёт букву с диакритикой");

            panel.Search.Text = "tsukurimasu";
            string[] words = JapaneseConverter.Candidates("つくります");
            // На скрытой оконной станции прогона конвертер Windows не отвечает: тогда берём его же ответ с обычного рабочего стола, вставку слов проверяем всегда.
            if (words.Length == 0)
            {
                check(true, $"символы: конвертер Windows недоступен, слова подставлены ({JapaneseConverter.Failure ?? "пустой ответ"})");
                words = ["作ります", "造ります", "創ります"];
            }
            else check(words.Contains("作ります"), $"символы: конвертер Windows даёт слова ({string.Join(' ', words.Take(4))})");
            {
                symbols.AddWords("ki", "き", ["気"]);
                check(Shown().Length == 2, "символы: слова к уже сменившемуся запросу не добавляются");
                symbols.AddWords("tsukurimasu", "つくります", words);
                symbols.AddWords("tsukurimasu", "つくります", words);
                var word = Shown().FirstOrDefault(i => i.Char == "作ります");
                check(First() == "つくります" && Shown() is [{ Char: "つくります" }, { Char: "ツクリマス" }, { Found: true, Script: Cjk.Ja }, ..]
                      && word is { Span: 3, Reading: "つくります" } && Shown().Count(i => i.Char == "作ります") == 1 && Shown().Length <= 14,
                    "символы: слова встают за каной, без повторов, выделение остаётся на кане");
                Layout();
                check(Cell("作ります").ActualWidth == 118 && Cell("つくります").ActualWidth == 118, $"символы: слово занимает три клетки ({Cell("作ります").ActualWidth})");
                symbols.TogglePin("作ります");
                check(symbols.Items[0] is { Char: "作ります", Pinned: true, Found: false } && Shown().Count(i => i.Char == "作ります" && i.Found && i.Pinned) == 1
                      && new SymbolCatalog(Path.Combine(dir, "symbols-cjk", "symbols.json")).Items[0].Char == "作ります",
                    "символы: закреплённое слово остаётся и среди найденных, и переживает перезапуск");
                symbols.TogglePin("作ります");
            }
            Layout();
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(AppContext.BaseDirectory, "symbols-tsukurimasu.png"));
            panel.Search.Text = "shi";
            Layout();
            check(Cell("是").ActualWidth == 38 && Cell("是").FindDescendant<TextBlock>()!.FontFamily.Source.Contains("Noto Sans CJK")
                  && Cell("し").FindDescendant<TextBlock>()!.FontFamily.Source.Contains("Noto Sans CJK JP"),
                "символы: клетка знака рисуется вшитым шрифтом своего языка");
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(AppContext.BaseDirectory, "symbols-shi.png"));
            // Очистка поиска строит всю сетку заново — самая дорогая раскладка вкладки. Порог с запасом: ловит только поломку.
            var rebuild = System.Diagnostics.Stopwatch.StartNew();
            panel.Search.Text = "";
            Layout();
            rebuild.Stop();
            check(Shown().Length == symbols.Items.Count && symbols.Items.All(i => !i.Found) && Cell("—").ActualWidth == 38 && rebuild.ElapsedMilliseconds < 1500,
                $"символы: пустой поиск возвращает все постоянные клетки ({Shown().Length} клеток, раскладка {rebuild.ElapsedMilliseconds} мс)");
            panel.TabAll.IsChecked = true;

            // Карточка подсказки: тот же шаблон, что открывается над клеткой, на системном фоне подсказки.
            foreach (var (name, item) in new[]
            {
                ("word", new SymbolItem("作ります", "", false, Cjk.Ja, Found: true, Reading: "つくります")), ("kanji", new SymbolItem("生", "", false, Cjk.Ja)),
                ("hanzi", new SymbolItem("行", "", false, Cjk.Zh)), ("hangul", new SymbolItem("한", "", false, Cjk.Ko)),
                ("kana", new SymbolItem("き", "", false, Cjk.Ja)), ("plain", new SymbolItem("—", "", false)),
            })
            {
                var card = new Border
                {
                    Background = Brushes.White, Padding = new Thickness(8, 5, 8, 6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = new ContentControl { Content = item, FontFamily = (FontFamily)Application.Current.Resources["TextFont"], FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x57, 0x57, 0x57)) },
                };
                // Общая ширина подписей устанавливается вторым проходом разметки, как и в настоящей подсказке.
                card.Measure(new Size(400, 600)); card.Arrange(new Rect(0, 0, 400, 600)); card.UpdateLayout();
                var size = card.RenderSize;
                check(size.Width <= 316 && (item.Script == null ? size.Height < 32 : size.Height > 40), $"символы: карточка «{item.Char}» помещается в подсказку ({size.Width:F0}×{size.Height:F0})");
                LocalizationChecks.Save(card, 400, (int)Math.Ceiling(size.Height),Path.Combine(AppContext.BaseDirectory, $"symbols-tip-{name}.png"));
            }
        }
        finally { panel.Close(); }
    }
}
