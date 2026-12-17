using System.Collections;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

internal static class LocalizationChecks
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var english = UiText.Resources.GetResourceSet(CultureInfo.GetCultureInfo("en"), true, true)!;
        var russian = UiText.Resources.GetResourceSet(CultureInfo.GetCultureInfo("ru"), true, true)!;
        var en = english.Cast<DictionaryEntry>().ToDictionary(p => (string)p.Key, p => (string)p.Value!);
        var ru = russian.Cast<DictionaryEntry>().ToDictionary(p => (string)p.Key, p => (string)p.Value!);
        Require(en.Count > 500 && en.Keys.ToHashSet().SetEquals(ru.Keys), "Both languages contain the complete catalog");
        foreach (var (key, source) in ru)
        {
            Require(key == UiText.Key(source), "Stable resource key: " + key);
            Require(en[key].Length > 0 && !Regex.IsMatch(en[key], "[А-Яа-яЁё]"), "English translation: " + key);
            string[] Slots(string value) => Regex.Matches(value, @"(?<!\{)\{(\d+)(?:,[^}:]+)?(?::[^}]+)?\}(?!\})").Select(m => m.Value).Order().ToArray();
            Require(Slots(source).SequenceEqual(Slots(en[key])), "Format arguments preserved: " + key);
        }
        foreach (string language in UiText.Languages)
        {
            var catalog = UiText.Resources.GetResourceSet(language == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language), true, false)
                ?? throw new InvalidOperationException("Missing language catalog: " + language);
            var entries = catalog.Cast<DictionaryEntry>().ToDictionary(p => (string)p.Key, p => (string)p.Value!);
            Require(en.Keys.ToHashSet().SetEquals(entries.Keys), "Complete catalog: " + language);
            foreach (var (key, text) in entries)
            {
                Require(!string.IsNullOrWhiteSpace(text), "Nonempty translation: " + language + ":" + key);
                string[] Slots(string value) => Regex.Matches(value, @"(?<!\{)\{(\d+)(?:,[^}:]+)?(?::[^}]+)?\}(?!\})").Select(m => m.Value).Order().ToArray();
                Require(Slots(en[key]).SequenceEqual(Slots(text)), "Format arguments: " + language + ":" + key);
            }
        }
        string expectedClipboard = UiText.Language switch { "en" => "Clipboard", "ru" => "Буфер", "zh-Hans" => "剪贴板", "zh-Hant" or "zh-HK" => "剪貼簿", "ja" => "クリップボード", "hi" => "क्लिपबोर्ड", _ => throw new InvalidOperationException() };
        Require(UiText.T("Буфер") == expectedClipboard, "Selected language is used");
        Require(CultureInfo.CurrentUICulture.Name == UiText.Language, "Built-in WPF controls use the selected UI culture");
        CheckFonts();
        var data = Path.Combine(directory, "synthetic");
        var store = new HistoryStore(Path.Combine(data, "history.dat"));
        var now = DateTime.Today.AddHours(14).AddMinutes(30).ToUniversalTime();
        foreach (var text in new[] { "Thanks! I'll send the updated files tomorrow.", @"D:\Projects\Demo\exports\final-cut.mp4", "ffmpeg -i input.mp4 -vn audio.wav", "Weekend plans\nPick up groceries\nBack up project files\nCall Alex" })
            store.Add(text, null, null, now = now.AddMinutes(1), "Demo");
        store.Save();
        var before = SHA256.HashData(File.ReadAllBytes(storePath()));
        PanelWindow.CheckLocalization(store, directory);
        TextMergeWindow.RenderLocalization(store, directory);
        Require(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(storePath()))), "Rendering and language selection do not change saved history");
        string snapshot = JsonSerializer.Serialize(new { store.Items, store.Groups });
        TextEditorWindow.RenderLocalization(store, directory);
        var editorSaved = new HistoryStore(storePath()); editorSaved.Load(DateTime.UtcNow);
        Require(snapshot == JsonSerializer.Serialize(new { editorSaved.Items, editorSaved.Groups }), "Closing the editor preserves history content and metadata");
        var unicode = new HistoryStore(Path.Combine(data, "unicode.dat"));
        const string content = "Пользовательский текст — не переводить. 中文測試 日本語 हिन्दी क्षत्रिय प्रशिक्षण 🙂";
        unicode.Add(content, null, null, DateTime.UtcNow, "Demo"); unicode.Save();
        var loaded = new HistoryStore(Path.Combine(data, "unicode.dat")); loaded.Load(DateTime.UtcNow);
        Require(loaded.Items.Single().Text == content, "User content remains unchanged in either UI language");
        File.WriteAllText(Path.Combine(directory, "PASS.txt"), $"PASS: {en.Count} strings in {UiText.Languages.Length} catalogs, format specifiers, bundled fonts, selection, UI renders and synthetic history ({UiText.Language}). No window shown or real clipboard used.");
        string storePath() => Path.Combine(data, "history.dat");
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void CheckFonts()
    {
        var faces = new List<GlyphTypeface>();
        foreach (var family in new[] { "IBM Plex Sans", "IBM Plex Mono", "Noto Sans CJK SC", "Noto Sans CJK TC", "Noto Sans CJK HK", "Noto Sans CJK JP", "IBM Plex Sans Devanagari" })
        {
            var font = new FontFamily(new Uri("pack://application:,,,/"), "./Assets/Fonts/#" + family);
            foreach (var weight in new[] { FontWeights.Normal, family.StartsWith("Noto", StringComparison.Ordinal) ? FontWeights.Bold : FontWeights.SemiBold })
            {
                Require(new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal).TryGetGlyphTypeface(out var glyph)
                    && glyph.FontUri.Scheme == "pack" && glyph.FamilyNames.Values.Contains(family), "Bundled font face: " + family);
                faces.Add(glyph!);
            }
        }
        foreach (string symbolFamily in new[] { "Segoe UI", "Segoe UI Symbol" })
            if (new Typeface(symbolFamily).TryGetGlyphTypeface(out var symbols)) faces.Add(symbols);
        var values = UiText.Resources.GetResourceSet(CultureInfo.GetCultureInfo(UiText.Language), true, true)!
            .Cast<DictionaryEntry>().Select(p => (string)p.Value!).Concat(UiText.Languages.Select(l => UiText.NativeName(CultureInfo.GetCultureInfo(l))));
        foreach (var rune in string.Concat(values).EnumerateRunes().Distinct())
        {
            if (System.Text.Rune.IsWhiteSpace(rune) || System.Text.Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            Require(faces.Any(g => g.CharacterToGlyphMap.TryGetValue(rune.Value, out ushort glyph) && glyph != 0), "UI glyph: U+" + rune.Value.ToString("X"));
        }
    }

    internal static void Save(FrameworkElement element, int width, int height, string path)
    {
        element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height)); element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}

partial class PanelWindow
{
    internal static void CheckLocalization(HistoryStore store, string directory)
    {
        var panel = new PanelWindow(store, new SymbolCatalog(Path.Combine(directory, "synthetic", "symbols.json")));
        try
        {
            Motion.Enabled = false; panel.Root.Opacity = 1;
            LocalizationChecks.Require(panel.Title == UiText.T("Буфер обмена"), "Panel title");
            LocalizationChecks.Require(Records(1) == UiText.T("запись") && Records(21) == UiText.T(UiText.Language == "ru" ? "запись" : "записей"), "Entry plurals");
            LocalizationChecks.Require(LinesWord(1) == UiText.T("строка") && LinesWord(21) == UiText.T(UiText.Language == "ru" ? "строка" : "строк"), "Line plurals");
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "history.png"));
            // Тот же список во всех скинах: рисунок фона не должен спорить с текстом записей.
            var startSkin = Skin.Kind; // прогон может идти целиком в скине: после своих проверок возвращаем его
            panel.ShowInfo(InfoKind.Caution, UiText.T("Не удалось прочитать звуковые дорожки."), "ffmpeg: exit code 1"); // плашка предупреждения тоже в цветах скина
            foreach (var kind in Enum.GetValues<SkinKind>().Where(k => k != SkinKind.None))
            {
                Skin.Kind = kind; ((App)Application.Current).ApplyTheme(); panel.RefreshPanelTransparency(); panel.Root.UpdateLayout();
                LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, $"history-{kind.ToString().ToLowerInvariant()}.png"));
            }
            panel._transient = null; panel.RefreshInfo();
            Skin.Kind = startSkin; ((App)Application.Current).ApplyTheme(); panel.RefreshPanelTransparency(); panel.Root.UpdateLayout();
            LocalizationChecks.Require(panel.TabAll.Content.ToString() == UiText.T("Буфер"), "History tab label");

            double hintsWidth = panel.KeyHints.ActualWidth - panel.KeyHints.Padding.Left - panel.KeyHints.Padding.Right;
            foreach (var (left, right) in new[] { (panel.HintPaste, panel.HintQuick), (panel.HintSelect, panel.HintStack) })
            {
                double need = left.ColumnDefinitions.Sum(c => c.ActualWidth) + right.ColumnDefinitions.Sum(c => c.ActualWidth) + 8;
                LocalizationChecks.Require(need <= hintsWidth, $"Key hints fit in one row: {need:0} of {hintsWidth:0}");
            }

            panel.KeepOpen = true;
            panel.PinEnergy.Visibility = Visibility.Visible; panel.PinEnergy.Opacity = 1; panel.PinSpark.Visibility = Visibility.Collapsed; // окно не показано, поэтому кромку включаем сами
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "keep-open-still.png"));
            panel.PinSpark.Visibility = Visibility.Visible;
            panel.PlacePinOrbit(0.3);
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "keep-open.png"));
            panel.PlacePinOrbit(0.72);
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "keep-open-2.png"));
            panel.PinEnergy.Visibility = Visibility.Collapsed;
            panel.TabPinned.IsChecked = true;
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "keep-open-pinned-tab.png"));
            var tabs = (FrameworkElement)panel.TabsHost.Children[0];
            LocalizationChecks.Require(tabs.ActualWidth <= panel.TabsHost.ActualWidth + 0.5, $"Header tabs fit beside its buttons on the busiest tab: {tabs.ActualWidth:0} of {panel.TabsHost.ActualWidth:0}");
            panel.KeepOpen = false;
            panel.TabAll.IsChecked = true;
            panel.Root.UpdateLayout();
            panel.BeginStack();
            panel._stackWatch.Stop();
            panel.GrowStack(store.Items[0]);
            panel.GrowStack(null);
            panel.GrowStack(null);
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "stack.png"));
            panel.RefreshMergeMarks();
            LocalizationChecks.Save(panel.Root, 392, 492, Path.Combine(directory, "stack.png"));
            var newest = (ListBoxItem)panel.List.ItemContainerGenerator.ContainerFromItem(store.Items[0]);
            var badge = (Border)newest.Template.FindName("Key", newest);
            LocalizationChecks.Require(badge.Visibility == Visibility.Visible && ((TextBlock)badge.Child).Text == "3", "Newest clip of a stack of three is pasted last");
            LocalizationChecks.Require(panel.StackHint.Text.Contains('3', StringComparison.Ordinal), "Stack hint shows the count");
            panel.CloseStack();
            panel.Root.UpdateLayout();
            LocalizationChecks.Require(badge.Visibility == Visibility.Collapsed, "Closing a stack clears its numbers");
            panel.Search.ApplyTemplate();
            var clear = (Button)panel.Search.Template.FindName("PART_Clear", panel.Search);
            LocalizationChecks.Require(clear.ToolTip?.ToString() == UiText.T("Очистить поиск (Esc)"), "Application-level styles use the selected language from startup");
            var editMenu = panel.Search.ContextMenu;
            LocalizationChecks.Require(editMenu != null && editMenu.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == UiText.T("Вырезать"))
                && editMenu.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == UiText.T("Выделить всё")), "Standard editing menu is localized");
            panel.MomentSource = () => new MomentAccount("00010002000013aabbccddeeff001122", "KrabBaron", 20);
            panel.OpenSettings();
            int asked = 0, kept = store.Items.Count, clips = store.Items.Count(i => !i.Pinned);
            panel.ConfirmClear = count => { asked = count; return false; };
            panel.ClearHistoryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            LocalizationChecks.Require(clips > 0 && asked == clips && store.Items.Count == kept, "Clear history asks first and keeps everything on Cancel");
            bool? pause = null;
            panel.PauseToggleRequested += on => { pause = on; panel.SetPaused(on); };
            panel.PauseToggle.IsChecked = true;
            LocalizationChecks.Require(pause == true && panel.InfoBar.Visibility == Visibility.Visible, "Settings pause recording");
            panel.SetPaused(false);
            LocalizationChecks.Require(panel.PauseToggle.IsChecked == false && pause == true, "Resuming elsewhere updates the setting without asking back");
            string? chosen = null;
            panel.LanguageChanged += language => { chosen = language; panel.SetLanguagePreference(language); };
            panel.ConfirmLanguageRestart = () => true;
            string other = UiText.Language == "en" ? "ru" : "en";
            var target = panel.LanguageChoices.Children.OfType<Button>().Single(b => (string)b.Tag == other);
            LocalizationChecks.Require(panel.LanguageChoices.Children.Count == UiText.Languages.Length, "All language choices are reachable");
            target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            LocalizationChecks.Require(chosen == other, "Language selection emits preference without restarting");
            panel.SetLanguagePreference(UiText.Language);
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "language.png"));
            var rule = new PasteReplacement([new ReplacementProfile(true, "зв", "вн", [new("Telegram", "ПП"), new("ERP", "12")]), new ReplacementProfile(false, "-", "")]);
            panel.PasteReplacementRule = rule;
            PasteReplacement? changedRule = null;
            panel.PasteReplacementChanged += value => changedRule = value;
            panel.ReplacementBoxes[0].To.Text = "";
            LocalizationChecks.Require(changedRule?.Profiles is [{ To: "", Apps.Length: 2 }, { Enabled: false }] && rule.Profiles[0].To == "вн"
                && panel.ReplacementBoxes[0].From.IsEnabled && !panel.ReplacementBoxes[1].From.IsEnabled,
                "Enabled replacement accepts a literal sequence and can delete it");
            panel.AddReplacementProfileButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            LocalizationChecks.Require(changedRule?.Profiles.Length == 3 && panel.ReplacementBoxes.Count == 3, "Adding a replacement profile adds an empty card");
            static IEnumerable<DependencyObject> Logical(DependencyObject root) =>
                LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(child => Logical(child).Prepend(child));
            void AddApp() => Logical(panel.ReplacementProfiles.Children[2]).OfType<Button>()
                .Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == UiText.T("Добавить приложение")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AddApp();
            AddApp();
            LocalizationChecks.Require(changedRule?.Profiles[2].Apps.Length == 1, "Adding an app twice reuses the blank row instead of stacking empty ones");
            var started = System.Diagnostics.Stopwatch.StartNew();
            var running = PasteTarget.Running();
            LocalizationChecks.Require(started.ElapsedMilliseconds < 250, $"App picker lists running apps quickly ({started.ElapsedMilliseconds} ms)");
            string self = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
            LocalizationChecks.Require(running.All(a => a.Process.Length > 0 && a.Title.Length > 0 && !a.Process.Equals(self, StringComparison.OrdinalIgnoreCase))
                && running.DistinctBy(a => a.Process, StringComparer.OrdinalIgnoreCase).Count() == running.Count, "App picker lists each running window app once, without CopyBuffalo");
            panel.PasteReplacementRule = rule;
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "view-settings.png"));
            panel.AutoUpdate = true;
            panel.SetUpdateStatus(UiText.T("У вас последняя версия."), false, false);
            LocalizationChecks.Require(panel.UpdateVersion.Text == $"CopyBuffalo {AppUpdater.VersionText}", "Update section uses the product name");
            panel.GeneralSettingsView.ScrollToEnd(); panel.Root.UpdateLayout();
            panel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            panel.GeneralSettingsView.ScrollToVerticalOffset(panel.GeneralSettingsView.ExtentHeight); panel.Root.UpdateLayout();
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "updates.png"));
            var button = panel.UpdateButton.TranslatePoint(new Point(), panel.Root);
            LocalizationChecks.Require(button.Y >= 0 && button.Y + panel.UpdateButton.ActualHeight <= panel.Root.ActualHeight, "Update button fits");
            LocalizationChecks.Require(panel.MomentAccountToggle.Visibility == Visibility.Visible && panel.MomentAccountMissing.Visibility == Visibility.Collapsed &&panel.MomentAccountText.Title == "KrabBaron"
                && panel.MomentAccountText.Hint == UiText.T(panel.MomentAccountToggle.IsChecked == true ? "Подключён к CopyBuffalo" : "Подключить этот аккаунт к CopyBuffalo")
                && panel.MomentAvatarLetter.Text == "K", "A Moment Player account on this PC is offered by its name");
            panel.MomentSource = () => null;
            panel.ShowGeneralSettings_Click(panel.GeneralSettingsTab, new RoutedEventArgs());
            panel.GeneralSettingsView.ScrollToEnd(); panel.Root.UpdateLayout();
            LocalizationChecks.Require(panel.MomentAccountToggle.Visibility == Visibility.Collapsed && panel.MomentAccountToggle.IsChecked == false
                && panel.MomentAccountMissing.Visibility == Visibility.Visible && panel.MomentAccountMissing.Title == UiText.T("Аккаунт не найден"),
                "Without Moment Player the account row says how to get one instead of offering a dead switch");
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "account-missing.png"));
            // Скины: реестр и сохранение владельца Moment Player подменены, проверяется только страница «Вид».
            var krab = new MomentAccount("00010002000013aabbccddeeff001122", "KrabBaron", 20);
            var app = (App)Application.Current;
            SkinKind? worn = null;
            panel.SkinChanged += kind => { worn = kind; Skin.Kind = kind; app.ApplyTheme(); panel.RefreshPanelTransparency(); };
            void Look() { var opened = System.Diagnostics.Stopwatch.StartNew(); panel.ShowLookSettings_Click(panel.LookSettingsTab, new RoutedEventArgs()); panel.Root.UpdateLayout(); LocalizationChecks.Require(opened.ElapsedMilliseconds < 1000, $"The look page opens without baking skins on the UI thread ({opened.ElapsedMilliseconds} ms)"); TextEditorWindow.PumpUntil(() => panel.SkinPreviewsWarm); panel.Root.UpdateLayout(); }
            void ShowPlayerSkins() { panel.LookSettingsView.ScrollToVerticalOffset(panel.PlayerSkinSection.TranslatePoint(new Point(), panel.LookSettingsView).Y + panel.LookSettingsView.VerticalOffset - 60); panel.Root.UpdateLayout(); }
            string Tip(SkinKind kind) => panel.SkinTile(kind).ToolTip as string ?? "";
            Skin.Kind = SkinKind.None; panel.SkinShown = SkinKind.None; app.ApplyTheme(); // прогон мог начаться в скине
            panel.MomentLinked = () => false;
            panel.MomentCollection = () => Skin.Player.Select(s => s.Source).ToHashSet();
            Look();
            LocalizationChecks.Require(panel.PlayerSkinSection.Visibility == Visibility.Collapsed && panel.PlayerSkinLocked.Visibility == Visibility.Collapsed
                && panel.PlayerSkinChoices.Children.Count == 0 && panel.PlainSkinPreview.Content != null && panel.ObsidianSkinPreview.Content != null,
                "Without Moment Player the look page offers two skins and builds none of the player's");
            LocalizationChecks.Require(panel.SkinNote.Text == UiText.T("Светлая или тёмная тема и цвет акцента — как в Windows."), "The note describes the chosen skin");
            panel.ObsidianSkinChoice.IsChecked = true;
            LocalizationChecks.Require(worn == SkinKind.Obsidian && panel.PlainSkinChoice.IsChecked == false
                && panel.SkinNote.Text == UiText.T("Тёмное вулканическое стекло и бирюза во всех окнах, меню и полях. Заменяет тему Windows."),
                "Choosing a skin tile puts it on and unchecks the others");
            panel.MomentSource = () => krab;
            Look();
            string connect = UiText.T("Подключите аккаунт Moment Player в общих настройках: скины, которые выпали вам там, появятся здесь.");
            LocalizationChecks.Require(panel.PlayerSkinSection.Visibility == Visibility.Visible && panel.PlayerSkinChoices.Children.Count == Skin.Player.Length
                && Skin.Player.All(s => !panel.SkinTile(s.Kind).IsEnabled && Tip(s.Kind) == connect)
                && panel.PlayerSkinLocked.Visibility == Visibility.Visible && panel.PlayerSkinLocked.Text == connect,
                "An owner who switched the account off sees every player skin locked and is told to connect");
            ShowPlayerSkins();
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "skin-locked.png"));
            panel.LookSettingsView.ScrollToVerticalOffset(panel.ShardsToggle.TranslatePoint(new Point(), panel.LookSettingsView).Y + panel.LookSettingsView.VerticalOffset - 300); panel.Root.UpdateLayout();
            LocalizationChecks.Require(System.Windows.Media.VisualTreeHelper.GetParent(panel.ShardsToggle) is FrameworkElement { Parent: var page } && ReferenceEquals(page, panel.LookSettingsView),
                "The skin frame switch sits on the look page, under the skin tiles");
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "skin-frame-toggle.png"));
            LocalizationChecks.Require(panel.PlayerSkinConnect.Visibility == Visibility.Visible, "The locked skins offer a way to the account switch");
            panel.PlayerSkinConnect.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            LocalizationChecks.Require(panel.GeneralSettingsView.Visibility == Visibility.Visible && panel.MomentAccountToggle.Visibility == Visibility.Visible, // окно проверки не показано: фокус в нём не ставится, его не проверить
                "Connect account opens General settings at the account switch");
            panel.MomentLinked = () => true;
            int collectionReads = 0;
            panel.MomentCollection = () => { collectionReads++; return new HashSet<string>(); };
            Look();
            LocalizationChecks.Require(collectionReads == 1, "The look page reads the owned collection once for all skin tiles");
            LocalizationChecks.Require(panel.PlayerSkinLocked.Visibility == Visibility.Visible
                && panel.PlayerSkinLocked.Text == UiText.T("Скины с замком ещё не выпали вам в Moment Player. Когда выпадут там из лутбокса, появятся и здесь.")
                && Tip(SkinKind.Glass) == UiText.T("Эпический скин из Moment Player. Когда он выпадет там из лутбокса, появится и здесь.")
                && Tip(SkinKind.Ritual) == UiText.T("Легендарный скин из Moment Player. Когда он выпадет там из лутбокса, появится и здесь.")
                && Tip(SkinKind.Quasar) == UiText.T("Секретный скин из Moment Player. Когда получите его там, он откроется и здесь."),
                "A connected account without the skins is told where they drop, by rarity");
            string Shown(SkinKind kind) => ((TextBlock)((StackPanel)panel.SkinTile(kind).Content).Children[1]).Text;
            LocalizationChecks.Require(Skin.Player.All(s => Shown(s.Kind) == "? ? ?" && panel.SkinPreviewOf(s.Kind) == null
                && System.Windows.Automation.AutomationProperties.GetName(panel.SkinTile(s.Kind)) == UiText.T("Закрытый скин")),
                "A locked skin is a closed shell: no preview, no name, not even for a screen reader");
            ShowPlayerSkins();
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "skin-shells.png"));
            LocalizationChecks.Require(panel.PlayerSkinConnect.Visibility == Visibility.Collapsed, "A connected account is not asked to connect again");
            panel.MomentCollection = () => new HashSet<string> { "orbit", "ritual", "trophy" };
            Look();
            LocalizationChecks.Require(panel.SkinTile(SkinKind.Glass).IsEnabled && panel.SkinTile(SkinKind.Ritual).IsEnabled && !panel.SkinTile(SkinKind.Ocean).IsEnabled
                && panel.SkinTile(SkinKind.Quasar).IsEnabled
                && Tip(SkinKind.Ritual) == "" && worn == SkinKind.Obsidian, "Only the skins dropped in Moment Player open, and none is put on by itself");
            LocalizationChecks.Require(Shown(SkinKind.Ritual) == UiText.T("Ритуал") && panel.SkinPreviewOf(SkinKind.Ritual) != null && Shown(SkinKind.Ocean) == "? ? ?",
                "An opened skin shows its name and preview, the others stay shells");
            panel.SkinTile(SkinKind.Ritual).IsChecked = true;
            LocalizationChecks.Require(worn == SkinKind.Ritual && panel.ObsidianSkinChoice.IsChecked == false && panel.SkinShown == SkinKind.Ritual
                && panel.SkinNote.Text == UiText.F($"Легендарный скин из Moment Player: {UiText.T("гранатовые пластины, печати и шёлковые складки")} во всех окнах, меню и полях. Заменяет тему Windows."),
                "Putting on a Moment Player skin takes the other skin off and describes it");
            panel.SkinTile(SkinKind.Glass).IsChecked = true;
            LocalizationChecks.Require(worn == SkinKind.Glass && panel.SkinTile(SkinKind.Ritual).IsChecked == false, "Player skins are one choice with the others");
            panel.Root.UpdateLayout(); ShowPlayerSkins();
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "skin-glass.png"));
            panel.MomentCollection = () => Skin.Player.Select(s => s.Source).ToHashSet();
            Look(); ShowPlayerSkins();
            LocalizationChecks.Require(Skin.Player.All(s => panel.SkinTile(s.Kind).IsEnabled) && panel.PlayerSkinLocked.Visibility == Visibility.Collapsed, "A full collection has no locks and no note");
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "skins-all.png"));
            panel.MomentLinked = () => false;
            Look();
            LocalizationChecks.Require(worn == SkinKind.None && panel.SkinShown == SkinKind.None && !panel.SkinTile(SkinKind.Glass).IsEnabled,
                "Disconnecting the account takes its skin off");
            panel.MomentSource = () => null;
            CheckDiscord(panel, directory, Look, ShowPlayerSkins);
            Skin.Kind = startSkin; panel.SkinShown = startSkin; app.ApplyTheme(); panel.RefreshPanelTransparency();
            panel.ShowStorageSettings_Click(panel.StorageSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "storage.png"));
            panel.ShowVfxSettings_Click(panel.VfxSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "vfx.png"));
            panel.ShowReplacementSettings_Click(panel.ReplacementSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "replacement.png"));
            LocalizationChecks.Save(panel.Root, 792, 1000, Path.Combine(directory, "replacement-full.png"));
            using var phone = new PhoneListener(store, 0, "0123456789abcdef0123456789abcdef");
            panel.Phone = phone;
            panel.ShowPhoneSettings_Click(panel.PhoneSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "phone.png"));
            if (panel.PhoneCopyButton.IsEnabled)
            {
                LocalizationChecks.Require(panel.PhoneToken.Text.Length == 0, "Manual code starts hidden");
                panel.PhoneManual_Click(panel.PhoneManual, new RoutedEventArgs());
                LocalizationChecks.Require(panel.PhoneToken.Text == phone.PairingCode, "Manual setup shows the current code");
                panel.PhoneMode_Click(panel.PhoneMode, new RoutedEventArgs());
                LocalizationChecks.Require(!panel.PhoneCopyButton.IsEnabled && panel.PhoneToken.Text.Length == 0,
                    "Download mode clears the pairing code");
            }
            phone.Enabled = false;
            panel.RefreshPhone();
            LocalizationChecks.Require(panel.PhoneQr.Source != null && !panel.PhoneCopyButton.IsEnabled &&
                panel.PhoneMode.Visibility == Visibility.Collapsed, "Install QR available without enabling receiving");
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "phone-install.png"));
        }
        finally { panel.Close(); }
    }

    /// <summary>
    /// Строка «Discord»: сервер подменён, браузер и буфер тоже, файл входа — в папке проверки, так что вход владельца не трогается.
    /// Вызывается без аккаунта плеера на этом ПК: скины открывает только профиль через Discord.
    /// </summary>
    static void CheckDiscord(PanelWindow panel, string directory, Action look, Action showPlayerSkins)
    {
        var (statePath, http, poll) = (DiscordAccount.StatePath, DiscordAccount.Http, DiscordAccount.PollEvery);
        var answers = new Dictionary<string, (System.Net.HttpStatusCode, string)>();
        var calls = new List<string>();
        DiscordAccount.StatePath = Path.Combine(directory, "discord-ui", "discord.dat");
        DiscordAccount.Http = DiscordAccount.NewClient(new DiscordAccount.FakeServer(request =>
        {
            string call = request.RequestUri!.AbsolutePath.Split('/')[^1];
            lock (calls) calls.Add(call);
            return answers.TryGetValue(call, out var answer) ? answer : (System.Net.HttpStatusCode.NotFound, "{}");
        }));
        DiscordAccount.PollEvery = TimeSpan.FromMilliseconds(20);
        Uri? opened = null;
        string? copied = null;
        panel.OpenDiscordPage = page => opened = page;
        panel.CopyDiscordCode = code => copied = code;
        int Calls(string call) { lock (calls) return calls.Count(c => c == call); }
        void General() { panel.ShowGeneralSettings_Click(panel.GeneralSettingsTab, new RoutedEventArgs()); panel.GeneralSettingsView.ScrollToEnd(); panel.Root.UpdateLayout(); }
        void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void Wait(int ms) { var waited = System.Diagnostics.Stopwatch.StartNew(); TextEditorWindow.PumpUntil(() => waited.ElapsedMilliseconds >= ms); }
        string Label(Button button) => button.Content as string ?? "";
        const string page = "https://discord.com/oauth2/authorize?response_type=code&client_id=1&scope=identify&state=cbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string started = $$"""{"login_id":"cbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","code":"042917","url":"{{page}}","expires_in":600}""";
        const string profile = """{"status":"linked","party_id":"00010002000013aabbccddeeff001122","nick":null,"avatar":0,"owned":["orbit"],"save_at":null}""";
        try
        {
            General();
            LocalizationChecks.Require(Label(panel.DiscordButton) == UiText.T("Войти через Discord") && panel.DiscordAvatarBox.Visibility == Visibility.Collapsed
                && panel.DiscordText.Hint == UiText.T("Войдите через Discord, и скины из Moment Player будут здесь даже без плеера на этом компьютере.")
                && panel.DiscordCode.Visibility == Visibility.Collapsed && panel.DiscordNote.Visibility == Visibility.Collapsed
                && panel.MomentAccountMissing.Visibility == Visibility.Visible, "Signed out, the Discord row offers a sign-in under the missing local account");
            var button = panel.DiscordButton.TranslatePoint(new Point(), panel.Root);
            LocalizationChecks.Require(button.X >= 0 && button.X + panel.DiscordButton.ActualWidth <= panel.Root.ActualWidth && panel.DiscordButton.ActualHeight < 48,
                "The Discord button fits on one line");
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "discord-out.png"));

            answers["start"] = (System.Net.HttpStatusCode.ServiceUnavailable, """{"error":"not_configured"}""");
            Press(panel.DiscordButton);
            TextEditorWindow.PumpUntil(() => panel.DiscordNote.Visibility == Visibility.Visible);
            LocalizationChecks.Require(panel.DiscordNote.Text == UiText.T("Вход через Discord сейчас недоступен. Попробуйте позже.")
                && opened == null && copied == null && panel.DiscordButton.Visibility == Visibility.Visible, "A server without Discord sign-in says so and opens nothing");
            General();
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "discord-error.png"));

            answers["start"] = (System.Net.HttpStatusCode.OK, started);
            answers["finish"] = (System.Net.HttpStatusCode.OK, """{"status":"pending"}""");
            Press(panel.DiscordButton);
            TextEditorWindow.PumpUntil(() => panel.DiscordCode.Visibility == Visibility.Visible && Calls("finish") > 0);
            LocalizationChecks.Require(opened?.AbsoluteUri == page && copied == "042917" && panel.DiscordCode.Text == "042 917"
                && panel.DiscordCancelButton.Visibility == Visibility.Visible && panel.DiscordNote.Visibility == Visibility.Collapsed
                && panel.DiscordText.Title == UiText.T("Жду подтверждения в браузере…") && Label(panel.DiscordButton) == UiText.T("Открыть страницу ещё раз"),
                "A started sign-in opens Discord's page, puts the code on the clipboard, shows it and keeps polling");
            General();
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "discord-waiting.png"));
            opened = null;
            Press(panel.DiscordButton);
            LocalizationChecks.Require(opened?.AbsoluteUri == page && Calls("start") == 2, "Waiting, the button opens the same page again instead of a new sign-in");
            Press(panel.DiscordCancelButton);
            int polls = Calls("finish");
            Wait(200);
            LocalizationChecks.Require(Calls("finish") == polls && panel.DiscordCode.Visibility == Visibility.Collapsed && panel.DiscordCancelButton.Visibility == Visibility.Collapsed
                && Label(panel.DiscordButton) == UiText.T("Войти через Discord") && DiscordAccount.Cached() == null,
                $"Cancel stops waiting and polling (finish {polls} -> {Calls("finish")}, code {panel.DiscordCode.Visibility}, cancel {panel.DiscordCancelButton.Visibility}, button «{Label(panel.DiscordButton)}»)");

            answers["finish"] = (System.Net.HttpStatusCode.OK, """{"status":"no_profile"}""");
            Press(panel.DiscordButton);
            TextEditorWindow.PumpUntil(() => panel.DiscordNote.Visibility == Visibility.Visible);
            LocalizationChecks.Require(panel.DiscordNote.Text == UiText.T("У этого аккаунта Discord нет профиля Moment Player. Сначала подключите Discord в плеере.")
                && panel.DiscordCode.Visibility == Visibility.Collapsed && DiscordAccount.Cached() == null, "A Discord user without a player profile is told where to connect first");

            answers["finish"] = (System.Net.HttpStatusCode.OK, profile);
            Press(panel.DiscordButton);
            TextEditorWindow.PumpUntil(() => panel.DiscordAvatarBox.Visibility == Visibility.Visible);
            LocalizationChecks.Require(panel.DiscordText.Title == "KrabBaron" && panel.DiscordAvatarLetter.Text == "K" && Label(panel.DiscordButton) == UiText.T("Выйти")
                && panel.DiscordNote.Visibility == Visibility.Collapsed && panel.DiscordCode.Visibility == Visibility.Collapsed
                && panel.MomentAccountMissing.Visibility == Visibility.Collapsed && DiscordAccount.Cached()?.Owned.Contains("orbit") == true,
                "A finished sign-in shows the profile in place of «no account found»");
            General();
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "discord-linked.png"));
            look();
            LocalizationChecks.Require(panel.PlayerSkinSection.Visibility == Visibility.Visible && panel.SkinTile(SkinKind.Glass).IsEnabled && !panel.SkinTile(SkinKind.Ocean).IsEnabled
                && panel.PlayerSkinConnect.Visibility == Visibility.Collapsed && Calls("profile") == 0,
                "Skins the Discord profile owns open without the player, with no second server call right after sign-in");
            showPlayerSkins();
            LocalizationChecks.Save(panel.Root, 792, 650, Path.Combine(directory, "discord-skins.png"));

            // Discord отключили в плеере: следующее обновление профиля получает 401 и вход здесь кончается.
            answers["profile"] = (System.Net.HttpStatusCode.Unauthorized, """{"error":"signed_out"}""");
            panel._discordFetchedAt = DateTime.MinValue;
            General();
            TextEditorWindow.PumpUntil(() => panel.DiscordNote.Visibility == Visibility.Visible);
            LocalizationChecks.Require(Calls("profile") == 1 && DiscordAccount.Cached() == null && panel.DiscordNote.Text == UiText.T("Вход через Discord закончился. Войдите снова.")
                && Label(panel.DiscordButton) == UiText.T("Войти через Discord") && panel.MomentAccountMissing.Visibility == Visibility.Visible,
                "A session the player ended is dropped on the next refresh, with a note");

            Press(panel.DiscordButton);
            TextEditorWindow.PumpUntil(() => panel.DiscordAvatarBox.Visibility == Visibility.Visible);
            General(); look(); General();
            LocalizationChecks.Require(Calls("profile") == 1 && panel.DiscordNote.Visibility == Visibility.Collapsed,
                "Settings opened again within two minutes of the last refresh do not ask the server again, and a new sign-in clears the old note");
            answers["signout"] = (System.Net.HttpStatusCode.OK, """{"ok":true}""");
            Press(panel.DiscordButton);
            LocalizationChecks.Require(DiscordAccount.Cached() == null && Label(panel.DiscordButton) == UiText.T("Войти через Discord")
                && panel.DiscordAvatarBox.Visibility == Visibility.Collapsed && panel.MomentAccountMissing.Visibility == Visibility.Visible, "Sign-out takes effect at once");
            TextEditorWindow.PumpUntil(() => Calls("signout") == 1);
            LocalizationChecks.Require(Calls("signout") == 1, "Sign-out tells the server");
            look();
            LocalizationChecks.Require(panel.PlayerSkinSection.Visibility == Visibility.Collapsed, "Signed out and without the player, the player skins are hidden again");
        }
        finally
        {
            panel._discordWork?.Cancel();
            (DiscordAccount.StatePath, DiscordAccount.Http, DiscordAccount.PollEvery) = (statePath, http, poll);
        }
    }
}

partial class TextEditorWindow
{
    internal static void RenderLocalization(HistoryStore store, string directory)
    {
        var item = store.Items.First();
        var window = new TextEditorWindow(store, item);
        bool closed = false; window.Closed += (_, _) => closed = true;
        try
        {
            LocalizationChecks.Save(window.Sheet, 1060, 640, Path.Combine(directory, "editor.png"));
            LocalizationChecks.Require(window.Title == UiText.T("Редактировать текст — CopyBuffalo") && window.Editor.Text == item.Text, "Editor title is localized without changing the entry");
            window.ToggleFindReplace_Click(window, new RoutedEventArgs());
            window.ReplaceFrom.Text = "ЯС42-";
            window.ReplaceTo.Text = "ЯС42вн";
            LocalizationChecks.Save(window.Sheet, 760, 420, Path.Combine(directory, "editor-replace.png"));
            LocalizationChecks.Require(window.ReplaceFrom.ActualWidth >= 64 && window.ReplaceTo.ActualWidth >= 64
                && window.ReplaceAllButton.ActualWidth >= window.ReplaceAllButton.DesiredSize.Width - 1,
                "Find and replace fields and action fit the editor's minimum size");
        }
        finally { window.Close(); PumpUntil(() => closed); }
    }
}

partial class TextMergeWindow
{
    internal static void RenderLocalization(HistoryStore store, string directory)
    {
        var window = new TextMergeWindow(store, ["ffmpeg -i \"\" -i \"<second clip>\" -filter_complex hstack output.mp4", @"D:\Clips\left.mp4", @"D:\Clips\right.mp4", "Two camera angles, side by side."]);
        try
        {
            window._model.AssignInOrder(); window.UpdateResult();
            window.Sheet.Background = (Brush)window.FindResource("WindowSurface");
            LocalizationChecks.Save(window.Sheet, 1132, 584, Path.Combine(directory, "merge.png"));
            LocalizationChecks.Require(window.Title == UiText.T("Объединить тексты — CopyBuffalo"), "Merge window title");
        }
        finally { window.Close(); }
    }
}
