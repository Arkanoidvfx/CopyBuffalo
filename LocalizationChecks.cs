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
            panel.ShowStorageSettings_Click(panel.StorageSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "storage.png"));
            panel.ShowVfxSettings_Click(panel.VfxSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "vfx.png"));
            panel.ShowReplacementSettings_Click(panel.ReplacementSettingsTab, new RoutedEventArgs());
            LocalizationChecks.Save(panel.Root, 792, 700, Path.Combine(directory, "replacement.png"));
            LocalizationChecks.Save(panel.Root, 792, 1000, Path.Combine(directory, "replacement-full.png"));
        }
        finally { panel.Close(); }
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
