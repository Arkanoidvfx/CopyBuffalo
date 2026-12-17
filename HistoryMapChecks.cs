using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ArkCopyBuffer;

internal sealed partial class HistoryMapWindow
{
    internal static void SelfTest(string directory, Action<bool, string> check)
    {
        var station = new System.Text.StringBuilder(256);
        if (!GetUserObjectInformation(GetProcessWindowStation(), 2, station, station.Capacity * 2, out _) || station.ToString().Equals("WinSta0", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("History map clipboard checks require an isolated noninteractive window station.");
        PanelWindow.CheckImageViewerLifecycle(directory, check);
        PanelWindow.CheckSettingsHistory(directory, check);
        Directory.CreateDirectory(directory);
        bool motion = Motion.Enabled; Motion.Enabled = false;
        var store = new HistoryStore(Path.Combine(directory, "map.dat"));
        var time = DateTime.UtcNow.AddDays(-2);
        for (int i = 0; i < 28; i++) store.Items.Add(new ClipItem { Text = i % 3 == 0 ? "Research notes\nMaterials, references and next steps" : i % 3 == 1 ? "git log --oneline --max-count=12" : "https://example.test/projects/clipboard", SourceApp = i % 3 == 0 ? "Notepad" : i % 3 == 1 ? "Terminal" : "Browser", CreatedAt = time.AddMinutes(i * 120), LastUsedAt = time.AddMinutes(i * 120) });
        var longNote = store.Items[13];
        store.UpdateText(longNote, "Review notes\n" + string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Revision {i} — verify the layout, keyboard navigation and search results.")));
        var anchor = store.Items[14]; var snap = MapEntry.Capture(anchor);
        anchor.LastUsedAt = DateTime.UtcNow;
        check(snap.Used != anchor.LastUsedAt, "snapshot keeps last-use date stable after copying");
        check(!snap.Matches("", null, null, snap.Date(false).Date.AddDays(1), null, false), "date filter uses local calendar day");
        var dated = snap with { Created = new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Local).ToUniversalTime(), Used = new DateTime(2026, 10, 26, 12, 0, 0, DateTimeKind.Local).ToUniversalTime() };
        var firstDay = new DateTime(2026, 10, 24);
        check(dated.Matches("", null, null, firstDay, firstDay, true) && !dated.Matches("", null, null, firstDay, firstDay, false), "date mode selects first-copy versus latest-use day across DST weekend");
        var midnight = new DateTime(2026, 10, 26, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
        check((snap with { Used = midnight.AddTicks(-1) }).Date(false).Date == new DateTime(2026, 10, 25) && (snap with { Used = midnight }).Date(false).Date == new DateTime(2026, 10, 26), "local midnight separates adjacent calendar days");
        check(snap.Matches("EXAMPLE.TEST", snap.Source, snap.Kind, null, null, false) && !snap.Matches("", "absent-source", null, null, null, false), "search and source filters compose independently");
        var a = new ClipItem { Text = "duplicate", CreatedAt = time, LastUsedAt = time };
        var b = new ClipItem { Text = "duplicate", CreatedAt = time, LastUsedAt = time };
        check(HistoryMap.Layout([MapEntry.Capture(a), MapEntry.Capture(b)], false).Select(n => n.Entry.Id).Distinct().Count() == 2, "duplicate contents retain distinct IDs");
        var secret = MapEntry.Capture(new ClipItem { Text = "secret", IsSensitive = true });
        check(!secret.Matches("secret", null, null, null, null, false), "sensitive contents excluded from search");
        anchor.LastUsedAt = snap.Used;
        PanelWindow.CheckSearchPaste(directory, check);
        CheckPanelSelection(directory, check);
        var window = new HistoryMapWindow(store);
        void Pump(Func<bool> complete)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!complete() && DateTime.UtcNow < until) { var frame = new DispatcherFrame(); window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); Thread.Sleep(5); }
            check(complete(), "map async work completed");
        }
        bool ControlsOutsideCanvas(HistoryMapWindow target)
        {
            target.UpdateLayout();
            var origin = target.toolSurface.TranslatePoint(new Point(0, 0), target.canvas);
            var controls = new Rect(origin, new Size(target.toolSurface.ActualWidth, target.toolSurface.ActualHeight));
            var map = new Rect(0, 0, target.canvas.ActualWidth, target.canvas.ActualHeight);
            return !controls.IntersectsWith(map);
        }
        try
        {
            window.original = window.selected = anchor.Id;
            window.Show(); window.RefreshSnapshot(); Pump(() => window.nodes.Length == 28);
            window.UpdateLayout();
            check(window.timeline.IsVisible && window.reader.ActualWidth > 600 && window.timeline.SelectedItem is HistoryTimelineEntry active && active.Entry.Id == anchor.Id, "timeline opens at the original entry beside a full-height reader");
            double oldListWidth = window.timelinePane.ActualWidth;
            window.timelineDivider.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Right) { RoutedEvent = KeyDownEvent });
            window.UpdateLayout();
            check(window.timelinePane.ActualWidth > oldListWidth + 10, "keyboard divider gives the list more room");
            double resizedWidth = window.timelinePane.ActualWidth;
            var noteRow = window.timelineRows.Single(r => r.Entry.Id == longNote.Id);
            window.timeline.ScrollIntoView(noteRow); window.UpdateLayout();
            var container = (System.Windows.Controls.ListBoxItem)window.timeline.ItemContainerGenerator.ContainerFromItem(noteRow);
            container.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = MouseEnterEvent });
            check(window.readingText.Text == longNote.Text && window.selected == anchor.Id, "timeline hover reads full content while the copy target stays pinned");
            window.CaptureMap(Path.Combine(directory, "timeline-text.png"));
            var copyShown = window.CopyDisplayed(); Pump(() => copyShown.IsCompleted); copyShown.GetAwaiter().GetResult();
            check(System.Windows.Clipboard.GetText() == longNote.Text && window.selected == longNote.Id, "reader copy commits and copies the displayed entry");
            check(Equals(window.copy.Content, window.T("Скопировано")) && Math.Abs(window.timelinePane.ActualWidth - resizedWidth) < 2, "copy confirms on the reader button and preserves pane widths");
            window.search.Text = "revision 57"; Pump(() => window.timelineRows.Length == 1 && window.readingText.VerticalOffset > 0);
            var hit = window.timelineRows.Single().Excerpt;
            check(hit.Hit == "Revision 57" && window.readingText.SelectedText == hit.Hit && window.readingText.Text == longNote.Text, "search shows the matching passage in the row and scrolls the full reader to it");
            window.CaptureMap(Path.Combine(directory, "timeline-match.png"));
            window.search.Focus(); window.FocusSearchResult();
            check(window.timeline.IsKeyboardFocusWithin, "down from search transfers keyboard focus to the retained match");
            window.search.Text = "no such revision"; Pump(() => window.nodes.Length == 0);
            check(window.clearFilters.IsVisible && window.clearFilters.Parent != window.header && !window.reader.IsVisible, "zero matches offer an inline recovery action");
            window.clearFilters.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump(() => window.nodes.Length == 28);
            window.Select(anchor.Id);
            window.SetTimeline(false);
            window.UpdateLayout(); window.CenterOn(anchor.Id);
            check(!window.rail.IsVisible && !window.inspector.IsVisible && !window.filterPanel.IsVisible && !window.clearFilters.IsVisible && window.copy.IsVisible, "wide map opens with auxiliary panes and inactive filter cue hidden and Copy available");
            window.CaptureMap(Path.Combine(directory, "map-first-wide.png"));
            window.filtersToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
            check(window.filterPanel.IsVisible && window.search.IsVisible, "search controls open on demand");
            window.filtersToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
            check(!window.filterPanel.IsVisible, "search controls close without closing the map");
            var n = window.nodes.Single(n => n.Entry.Id == anchor.Id);
            check(Math.Abs((n.Position.X + 140) * window.scale + window.offset.X - window.Center.X) < 1 && Math.Abs((n.Position.Y + 70) * window.scale + window.offset.Y - window.Center.Y) < 1, "selected ID centered exactly on both axes");
            int index = Array.FindIndex(window.nodes, node => node.Entry.Id == anchor.Id);
            var visibleIds = window.canvas.Children.OfType<System.Windows.Controls.Button>().Select(button => button.Tag).OfType<Guid>().ToHashSet();
            check(visibleIds.Contains(anchor.Id) && visibleIds.Contains(window.nodes[index - 1].Entry.Id) && visibleIds.Contains(window.nodes[index + 1].Entry.Id), "opening view shows centered item with its chronological neighbors");
            window.search.Text = "Research"; Pump(() => window.nodes.Length < 28);
            check(!window.filterPanel.IsVisible && window.clearFilters.IsVisible && window.clearFilters.ToolTip!.ToString()!.Contains("Research"), "collapsed search exposes the active-filter cue and details");
            window.clearFilters.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump(() => window.nodes.Length == 28);
            check(window.search.Text.Length == 0 && !window.clearFilters.IsVisible && !window.filterPanel.IsVisible, "clear action removes hidden search without opening controls");
            window.sources.SelectedIndex = 1; Pump(() => window.nodes.Length < 28);
            window.kinds.SelectedIndex = 1;
            check(window.clearFilters.IsVisible && window.clearFilters.ToolTip!.ToString()!.Contains(window.sources.SelectedItem!.ToString()!), "source and type filters expose the active-filter cue");
            window.clearFilters.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump(() => window.nodes.Length == 28);
            check(window.sources.SelectedIndex == 0 && window.kinds.SelectedIndex == 0 && !window.clearFilters.IsVisible, "clear action restores source and type filters");
            window.Select(anchor.Id); window.CenterOn(anchor.Id);
            var pointer = new Point(147, 193); var beforeZoom = (pointer - window.offset) / window.scale;
            window.Zoom(.8, pointer);
            check(!window.overview && Math.Abs(window.scale - .8) < .0001 && ((pointer - window.offset) / window.scale - beforeZoom).Length < .01, "detail zoom preserves the pointer anchor");
            int nearCount = window.canvas.Children.OfType<System.Windows.Controls.Button>().Count();
            var zoomWorldPoint = new Point((pointer.X - window.offset.X) / window.XScale, (pointer.Y - window.offset.Y) / window.scale);
            string clipboardBeforeZoom = System.Windows.Clipboard.GetText();
            window.Zoom(.25, pointer); window.UpdateLayout();
            var smallCards = window.canvas.Children.OfType<System.Windows.Controls.Button>().ToArray();
            var smallRects = smallCards.Select(b => new Rect(System.Windows.Controls.Canvas.GetLeft(b), System.Windows.Controls.Canvas.GetTop(b), b.Width, b.Height)).ToArray();
            var zoomWorldAfter = new Point((pointer.X - window.offset.X) / window.XScale, (pointer.Y - window.offset.Y) / window.scale);
            check(!window.overview && Math.Abs(window.scale - .25) < .0001 && (zoomWorldAfter - zoomWorldPoint).Length < .01, "25-percent zoom stays on the map and preserves the pointer anchor");
            check(smallCards.Length > nearCount + 2, "zooming out reveals substantially more nearby history");
            check(smallCards.All(b => b.Width >= 200 && b.Height >= 90) && smallRects.SelectMany((a, i) => smallRects.Skip(i + 1).Select(b => a.IntersectsWith(b))).All(overlap => !overlap), "zoomed-out cards remain large and do not overlap");
            check(smallRects.Select(r => Math.Round(r.Top)).Distinct().Count() >= 4 && smallRects.Max(r => r.Bottom) - smallRects.Min(r => r.Top) >= window.canvas.ActualHeight * .4, "zoomed-out entries use several rows and the available vertical space");
            var sampleCard = smallCards.FirstOrDefault(b => b.Content is System.Windows.Controls.StackPanel panel && panel.Children.OfType<System.Windows.Controls.TextBlock>().Count() >= 2);
            check(sampleCard?.Content is System.Windows.Controls.StackPanel content && content.Children.OfType<System.Windows.Controls.TextBlock>().Take(2).All(t => t.FontSize >= 10 && t.Text.Length > 0 && t.TranslatePoint(new Point(0, 0), content).Y + t.ActualHeight <= content.ActualHeight + 1), "zoomed-out cards retain readable date and content without vertical clipping");
            check(sampleCard?.Content is System.Windows.Controls.StackPanel multiline && multiline.Children.OfType<System.Windows.Controls.TextBlock>().Last() is { FontSize: >= 12, TextWrapping: TextWrapping.Wrap } excerpt && excerpt.MaxHeight >= excerpt.LineHeight * 2, "compact entries show readable multiline previews");
            var hoverCard = smallCards.Single(b => Equals(b.Tag, longNote.Id));
            var hovered = window.nodes.Single(n => n.Entry.Id == (Guid)hoverCard.Tag).Entry;
            hoverCard.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = MouseEnterEvent });
            check(window.readingText.Text == hovered.Text && window.readingLabel.Text == window.T("Просмотр") && window.selected == anchor.Id && System.Windows.Clipboard.GetText() == clipboardBeforeZoom && !string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(hoverCard)), "hover reads full text synchronously without selecting or copying");
            window.CaptureMap(Path.Combine(directory, "map-hover.png"));
            window.readingText.ScrollToEnd(); window.UpdateLayout();
            check(window.readingText.VerticalOffset > 0 && window.readingText.Text.EndsWith("search results.") && window.readingText.Text.Length > hovered.Preview.Length, "long hover text scrolls through the full entry");
            ((System.Windows.Controls.Grid)window.canvas.Parent).RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = MouseLeaveEvent });
            check(window.readingText.Text == anchor.Text && window.readingLabel.Text == window.T("Выбрано"), "leaving the reading area restores the pinned entry");
            window.StepEntry(-1); check(window.selected == window.nodes[index - 1].Entry.Id && window.readingEntry?.Id == window.selected, "previous entry selects and reads the chronological neighbor");
            window.StepEntry(1); check(window.selected == anchor.Id, "next entry returns to the original selection");
            window.Zoom(.25, pointer);
            var panNode = window.nodes.Single(item => item.Entry.Id == anchor.Id); var beforePan = window.ScreenRect(panNode);
            window.offset += new Vector(45, 30); window.Draw(); var afterPan = window.ScreenRect(panNode);
            check(Math.Abs(afterPan.X - beforePan.X - 45) < .01 && Math.Abs(afterPan.Y - beforePan.Y - 30) < .01 && window.selected == anchor.Id, "panning moves cards on both axes without changing selection");
            window.offset -= new Vector(45, 30); window.Draw();
            var otherCard = window.canvas.Children.OfType<System.Windows.Controls.Button>().First(b => b.Tag is Guid id && id != anchor.Id);
            var otherId = (Guid)otherCard.Tag; otherCard.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            check(window.selected == otherId && System.Windows.Clipboard.GetText() == clipboardBeforeZoom, "selecting a visible nearby entry never copies");
            window.Select(anchor.Id);
            window.CenterOn(anchor.Id); window.Zoom(.8, window.Center);
            var focusedBefore = window.ScreenRect(window.nodes.Single(item => item.Entry.Id == anchor.Id));
            var focusedPoint = new Point(focusedBefore.X + focusedBefore.Width / 2, focusedBefore.Y + focusedBefore.Height / 2);
            window.Zoom(.25, focusedPoint, pointerTarget: true);
            var focusedAfter = window.ScreenRect(window.nodes.Single(item => item.Entry.Id == anchor.Id));
            check((new Point(focusedAfter.X + focusedAfter.Width / 2, focusedAfter.Y + focusedAfter.Height / 2) - focusedPoint).Length < 1, "pointer zoom keeps the item under the cursor fixed during row reflow");
            foreach (double level in new[] { .25, .30, .35, .40, .45, .50, .51, .52, .53, .54 })
            {
                window.Zoom(level, pointer);
                var positions = window.nodes.Select(window.ScreenRect).ToArray();
                check(positions.SelectMany((left, i) => positions.Skip(i + 1).Select(right => left.IntersectsWith(right))).All(overlap => !overlap), $"timeline entries do not overlap at {level:P0}");
            }
            window.Zoom(.25, pointer); window.UpdateLayout();
            window.Zoom(.1, pointer);
            check(!window.overview && Math.Abs(window.scale - .25) < .0001 && window.selected == anchor.Id && window.calendar.SelectedDates.Count == 0 && System.Windows.Clipboard.GetText() == clipboardBeforeZoom, "minimum zoom remains on the map without changing selection, dates or clipboard");
            var allNodes = window.nodes;
            foreach (int sampleSize in new[] { 8, 18 })
            {
                window.nodes = HistoryMap.Layout(window.snapshot.Take(sampleSize), false);
                window.overview = false; window.Fit(); window.UpdateLayout();
                var viewport = new Rect(-1, -1, window.canvas.ActualWidth + 2, window.canvas.ActualHeight + 2);
                check(!window.overview && window.nodes.All(item => viewport.Contains(window.ScreenRect(item))), $"Fit frames all {sampleSize} reflowed cards without switching to overview");
            }
            window.nodes = allNodes; window.CenterOn(anchor.Id);
            window.ShowOverview();
            check(window.overview && window.summaryCards.Count > 0 && window.summaryCards.Sum(c => c.Group.Entries.Length) == 28, "explicit overview provides readable exhaustive date groups");
            check(window.summaryCards.All(c => c.Bounds.Width >= 200 && c.Bounds.Height >= 150), "overview cards retain readable dimensions independent of zoom scale");
            var group = window.summaryCards.First(c => c.Group.Entries.Any(e => e.Id == anchor.Id)).Group;
            string clipboardBefore = System.Windows.Clipboard.GetText();
            window.OpenGroup(group); window.OpenGroup(group); Pump(() => window.nodes.Length == group.Entries.Length && !window.overview && window.copy.IsEnabled && !window.groupPending);
            check(window.groupHistory.Count == 1, "rapid repeated drill requests do not duplicate navigation history");
            check(window.clearFilters.IsVisible && !window.filterPanel.IsVisible && window.calendar.SelectedDates.Count > 0, "date drill exposes the active-filter cue with filters collapsed");
            check(window.scale == 1 && window.selected == anchor.Id && System.Windows.Clipboard.GetText() == clipboardBefore, "group drill-in preserves selected ID and opens readable entries without copying");
            window.BackToOverview(); Pump(() => window.nodes.Length == 28 && window.overview);
            check(window.calendar.SelectedDates.Count == 0 && window.selected == anchor.Id && !window.clearFilters.IsVisible, "Back restores the previous dates, selected item and filter cue");
            window.OpenGroup(group); Pump(() => window.nodes.Length == group.Entries.Length && !window.groupPending);
            window.clearFilters.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump(() => window.nodes.Length == 28);
            check(window.calendar.SelectedDates.Count == 0 && window.groupHistory.Count == 0 && !window.clearFilters.IsVisible, "clear action resets date drill-down and its navigation history");
            window.ShowOverview();
            window.Fit(); var bounds = HistoryMap.Bounds(window.nodes);
            var top = window.Screen(bounds.TopLeft); var bottom = window.Screen(bounds.BottomRight);
            check(window.overview && window.summaryCards.Sum(c => c.Group.Entries.Length) == 28 || top.X >= 0 && top.Y >= 0 && bottom.X <= window.canvas.ActualWidth && bottom.Y <= window.canvas.ActualHeight, "Fit represents every match with readable groups or full cards");
            check(ControlsOutsideCanvas(window) && (!window.overview || window.summaryCards.All(c => c.Bounds.Bottom <= window.canvas.ActualHeight + 1)), "map controls remain outside the canvas and overview cards fit inside it");
            window.railOpen = window.inspectorOpen = true; window.railChosen = true; window.ResizePanes(); window.UpdateLayout();
            var oldWidth = window.canvas.ActualWidth; window.railOpen = false; window.inspectorOpen = false; window.ResizePanes(); window.UpdateLayout();
            check(window.canvas.ActualWidth > oldWidth + 400, "both side panels collapse at desktop width to expand the map");
            window.railOpen = window.inspectorOpen = true; window.ResizePanes(); window.UpdateLayout(); window.CenterOn(anchor.Id);
            store.Touch(anchor.Id, DateTime.UtcNow);
            check(window.snapshot.Single(e => e.Id == anchor.Id).Used == snap.Used && window.nodes.Any(n => n.Entry.Id == anchor.Id), "touch does not move or hide snapshot node");
            check(window.refresh.Content!.ToString() == UiText.T("Есть изменения"), "updates indicator after touch");
            var copying = window.Copy(); Pump(() => copying.IsCompleted); copying.GetAwaiter().GetResult();
            check(System.Windows.Clipboard.GetText() == anchor.Text, "explicit map copy writes text without pasting");
            var cancelled = Paster.SetClipboardAsync(a, false, store.ImagesDir, () => false); Pump(() => cancelled.IsCompleted);
            check(cancelled.IsCanceled && System.Windows.Clipboard.GetText() == anchor.Text, "cancelled copy leaves clipboard intact");
            var pasteTemp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ArkCopyBuffer")).FullName;
            var previousFolders = Directory.GetDirectories(pasteTemp).ToHashSet();
            var attachment = new ClipItem { ImageHash = "paste-cancellation", MediaKind = "text", FileName = "cancel.txt" };
            ImageFiles.WriteMedia(store.ImagesDir, attachment.ImageHash, "synthetic"u8.ToArray(), null);
            int currentChecks = 0;
            var cancelledFile = Paster.SetClipboardAsync(attachment, false, store.ImagesDir, () => ++currentChecks == 1);
            Pump(() => cancelledFile.IsCompleted);
            check(cancelledFile.IsCanceled && currentChecks == 2 && previousFolders.SetEquals(Directory.GetDirectories(pasteTemp))
                && Clipboard.GetText() == anchor.Text, "cancelling after file preparation removes its decrypted staging directory");
            var original = new ClipItem { Text = "ЯС42-000839", Html = "<b>ЯС42-000839</b>" };
            var rule = new PasteReplacement(true, "-", "вн");
            uint prepared = Paster.SetClipboardAsync(original, false, store.ImagesDir, textOverride: rule.For(original)).GetAwaiter().GetResult();
            check(Paster.ClipboardUnchanged(prepared, Native.GetClipboardSequenceNumber()), "clipboard sequence belongs to the intended write");
            var replacementData = System.Windows.Clipboard.GetDataObject();
            check(System.Windows.Clipboard.GetText() == "ЯС42вн000839" && original.Text == "ЯС42-000839"
                && replacementData?.GetDataPresent(DataFormats.Html, false) == false && replacementData.GetDataPresent(Paster.OwnFormat),
                "paste replacement writes plain text and the history marker to the isolated clipboard");
            Paster.CopyText("ЯС42зв0321312");
            check(!Paster.ClipboardUnchanged(prepared, Native.GetClipboardSequenceNumber())
                && Paster.CopyText("stale", expected: prepared) == 0 && Clipboard.GetText() == "ЯС42зв0321312",
                "intervening copy cancels stale replacement before publication");
            var mapHwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            var profiles = new PasteReplacement([new ReplacementProfile(true, "зв", "вн", [new(System.Diagnostics.Process.GetCurrentProcess().ProcessName, "ПП")])]);
            CtrlVReplacement.Prepare(profiles, IntPtr.Zero);
            string common = Clipboard.GetText();
            CtrlVReplacement.Prepare(profiles, mapHwnd);
            string own = Clipboard.GetText();
            CtrlVReplacement.Prepare(profiles, IntPtr.Zero);
            check(common == "ЯС42вн0321312" && own == "ЯС42ПП0321312" && Clipboard.GetText() == common && !CtrlVReplacement.Wanted(profiles, mapHwnd),
                "Ctrl+V replacement rewrites the clipboard per app from the original text and leaves its own windows alone");
            // Служба истории Windows меняет номер буфера без нового копирования: повторная запись того же содержимого.
            CtrlVReplacement.Prepare(profiles, mapHwnd);
            Clipboard.SetDataObject(Paster.TextClipboard(Clipboard.GetText(), excludeFromHistory: true), copy: true);
            CtrlVReplacement.Prepare(profiles, IntPtr.Zero);
            string afterDrift = Clipboard.GetText();
            Clipboard.SetDataObject(Paster.TextClipboard(afterDrift, excludeFromHistory: true), copy: true);
            CtrlVReplacement.Prepare(profiles, mapHwnd);
            check(afterDrift == common && Clipboard.GetText() == own,
                "Ctrl+V replacement keeps the original when the clipboard sequence moves without a new copy");
            Clipboard.SetDataObject(Paster.TextClipboard(own, excludeFromHistory: true, sensitive: true), copy: true);
            CtrlVReplacement.Prepare(profiles, IntPtr.Zero);
            check(Clipboard.GetText() == own && ClipboardWatcher.Sensitive(Clipboard.GetDataObject()!),
                "Ctrl+V preserves a newly marked sensitive copy that matches the previous replacement");
            Paster.CopyText("ЯС42зв0321312");
            CtrlVReplacement.Prepare(profiles, mapHwnd);
            Paster.CopyText(own, excludeFromHistory: true);
            CtrlVReplacement.Prepare(profiles, IntPtr.Zero);
            check(Clipboard.GetText() == own,
                "Ctrl+V respects a fresh application copy whose text matches an earlier replacement");
            var localOnly = Paster.TextClipboard("ЯС42зв0321312");
            localOnly.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(localOnly, true);
            CtrlVReplacement.Prepare(profiles, IntPtr.Zero);
            check(Clipboard.GetText() == "ЯС42зв0321312" && Clipboard.ContainsData("CanUploadToCloudClipboard"),
                "direct replacement leaves local-only text intact");
            Paster.CopyText("nothing to replace");
            CtrlVReplacement.Prepare(profiles, mapHwnd);
            check(Clipboard.GetText() == "nothing to replace", "Ctrl+V replacement leaves unmatched clipboard text untouched");
            const string cleanText = "  first  line \r\n\tsecond 😀!";
            const string paddedText = cleanText + " \t\r\n\u00a0\u2003\n";
            var padded = new ClipItem { Text = paddedText, Html = "<b>padded</b> ", Rtf = @"{\rtf1 padded\par}" };
            Paster.SetClipboardAsync(padded, false, store.ImagesDir).GetAwaiter().GetResult();
            var trimmedData = Clipboard.GetDataObject()!;
            check(Clipboard.GetText() == cleanText && padded.Text == paddedText
                && !trimmedData.GetDataPresent(DataFormats.Html, false) && !trimmedData.GetDataPresent(DataFormats.Rtf, false),
                "history paste removes trailing Unicode whitespace without changing indentation, internal line breaks or the saved clip");
            check(Equals(Paster.TextClipboard(paddedText).GetData(DataFormats.UnicodeText), cleanText)
                && Equals(Paster.TextClipboard(paddedText, sensitive: true).GetData(DataFormats.UnicodeText), paddedText)
                && Paster.TrimTrailingWhitespace(" \t") == " \t", "plain copy cleans text and preserves passwords and standalone whitespace");
            check(ClipStack.Plan([padded, new ClipItem { Text = "next\t" }]).Single().Text == cleanText + "\r\n\r\nnext",
                "stack paste removes trailing whitespace from each clip before joining them");
            var liveStore = new HistoryStore(Path.Combine(directory, "clipboard-cleanup.dat"));
            using (var listener = new ClipboardWatcher(liveStore))
            {
                Clipboard.SetText(paddedText);
                Pump(() => liveStore.Items.Any(i => i.Text == paddedText) && !listener.Capturing);
                check(Clipboard.GetText() == cleanText && liveStore.Items.Count == 1,
                    "ordinary Windows paste reads cleaned text without opening history or capturing the cleanup twice");
                var earlier = Native.GetClipboardSequenceNumber();
                var richCopy = new DataObject();
                richCopy.SetData(DataFormats.UnicodeText, "rich text   ");
                richCopy.SetData(DataFormats.Html, "<b>rich text</b>   ");
                Clipboard.SetDataObject(richCopy, true);
                Pump(() => liveStore.Items.Any(i => i.Text == "rich text   ") && !listener.Capturing);
                check(Clipboard.GetText() == "rich text" && !Clipboard.ContainsData(DataFormats.Html),
                    "ordinary rich text cleanup supplies matching plain text to the paste target");
                var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                check(ClipboardTextCleanup.TryWrite(hwnd, earlier, "stale") && Clipboard.GetText() == "rich text",
                    "cleanup cannot overwrite a newer copy");
                richCopy.SetData("CopyBuffalo.Test.NonTextPayload", new MemoryStream([1, 2, 3]));
                richCopy.SetData(DataFormats.UnicodeText, "mixed   ");
                Clipboard.SetDataObject(richCopy, true);
                Pump(() => liveStore.Items.Any(i => i.Text == "mixed   ") && !listener.Capturing);
                check(Clipboard.GetText() == "mixed   " && Clipboard.ContainsData("CopyBuffalo.Test.NonTextPayload"),
                    "cleanup preserves a mixed-format clipboard");
                Clipboard.SetDataObject(Paster.TextClipboard("secret   ", sensitive: true), true);
                Pump(() => liveStore.Items.Any(i => i.IsSensitive && i.Text == "secret   ") && !listener.Capturing);
                check(Clipboard.GetText() == "secret   " && Clipboard.ContainsData("CanIncludeInClipboardHistory"),
                    "ordinary password copies retain significant whitespace and privacy metadata");
                Clipboard.SetDataObject(localOnly, true);
                Pump(() => liveStore.Items.Any(i => i.Text == "ЯС42зв0321312") && !listener.Capturing);
                liveStore.Save();
                var restored = new HistoryStore(Path.Combine(directory, "clipboard-cleanup.dat"));
                restored.Load(DateTime.UtcNow);
                var restricted = restored.Items.Single(i => i.Text == "ЯС42зв0321312");
                Paster.SetClipboardAsync(restricted, false, restored.ImagesDir).GetAwaiter().GetResult();
                check(restricted.IsSensitive && Clipboard.GetText() == restricted.Text
                    && Clipboard.GetData("CanUploadToCloudClipboard") is MemoryStream cloud
                    && BitConverter.ToInt32(cloud.ToArray(), 0) == 0,
                    "cloud-only exclusion survives capture, encrypted history reload and clipboard replay");
            }
            foreach (bool dark in new[] { true, false })
            foreach (var width in new[] { 1280, 800, 801, 802 })
            {
                ((App)Application.Current).ApplyTheme(dark);
                var settled = false; window.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => settled = true)); Pump(() => settled);
                window.railOpen = width == 802;
                window.railChosen = width == 802;
                window.inspectorOpen = width == 801;
                window.Width = width >= 801 && width < 1000 ? 800 : width; window.Height = width >= 801 && width < 1000 ? 480 : 820; window.UpdateLayout(); window.ResizePanes(); window.UpdateLayout(); window.CenterOn(anchor.Id); window.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)window.root.ActualWidth, (int)window.root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var drawing = new DrawingVisual(); using (var dc = drawing.RenderOpen()) dc.DrawRectangle(new VisualBrush(window.root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(window.root.Margin.Left, window.root.Margin.Top, window.root.ActualWidth, window.root.ActualHeight), Stretch = Stretch.Fill }, null, new Rect(0, 0, window.root.ActualWidth, window.root.ActualHeight)); bitmap.Render(drawing);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.Combine(directory, $"map-{width}-{(dark ? "dark" : "light")}.png")); png.Save(file);
                if (width is 1280 or 800)
                {
                    window.Zoom(.25, window.Center); window.UpdateLayout();
                    window.CaptureMap(Path.Combine(directory, $"zoom-25-{width}-{(dark ? "dark" : "light")}.png"));
                }
                if (width == 1280)
                foreach (double density in new[] { 1.25, 1.5, 2.0 })
                {
                    var scaled = new RenderTargetBitmap((int)Math.Ceiling(window.root.ActualWidth * density), (int)Math.Ceiling(window.root.ActualHeight * density), 96 * density, 96 * density, PixelFormats.Pbgra32);
                    scaled.Render(drawing);
                    var scaledPng = new PngBitmapEncoder(); scaledPng.Frames.Add(BitmapFrame.Create(scaled));
                    using var scaledFile = File.Create(Path.Combine(directory, $"map-{width}-{(dark ? "dark" : "light")}-{density * 100:0}pct.png")); scaledPng.Save(scaledFile);
                }
            }
            window.search.Text = "no-such-synthetic-content"; Pump(() => window.nodes.Length == 0);
            check(window.heading.Text == "" && !window.copy.IsEnabled, "empty search does not suggest a stale-content refresh");
            window.UpdateLayout();
            var emptyBitmap = new RenderTargetBitmap((int)window.root.ActualWidth, (int)window.root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var emptyVisual = new DrawingVisual(); using (var dc = emptyVisual.RenderOpen()) dc.DrawRectangle(new VisualBrush(window.root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(window.root.Margin.Left, window.root.Margin.Top, window.root.ActualWidth, window.root.ActualHeight), Stretch = Stretch.Fill }, null, new Rect(0, 0, window.root.ActualWidth, window.root.ActualHeight)); emptyBitmap.Render(emptyVisual);
            var emptyPng = new PngBitmapEncoder(); emptyPng.Frames.Add(BitmapFrame.Create(emptyBitmap)); using (var file = File.Create(Path.Combine(directory, "map-empty.png"))) emptyPng.Save(file);
            window.search.Clear(); Pump(() => window.nodes.Length == 28);
            window.Select(anchor.Id); store.UpdateText(anchor, "Changed contents");
            check(window.invalid.Contains(anchor.Id) && !window.copy.IsEnabled && window.preview.Text == "", "content edit revokes preview and copy");
            check(!window.results.Items.Cast<MapEntry>().Any(e => e.Id == anchor.Id), "invalidated content removed from search list");
            window.RefreshSnapshot(); Pump(() => window.nodes.Length == 28);
            window.search.Text = "revision 57"; window.debounce.Stop();
            var pendingSearch = window.Filter();
            anchor.SourceApp = "Updated source"; window.StoreChanged();
            check(!window.copy.IsEnabled && window.preview.Text.Length == 0, "source change invalidates stale context");
            var survivingNodes = window.nodes;
            window.StoreChanged();
            check(ReferenceEquals(survivingNodes, window.nodes), "a repeated change notification preserves unaffected rows");
            Pump(() => pendingSearch.IsCompleted);
            pendingSearch.GetAwaiter().GetResult();
            check(window.appliedQuery == "revision 57" && window.nodes.Length == 1 && window.nodes[0].Entry.Id == longNote.Id,
                "an edit during a pending search keeps the new search and revokes the stale row");
            window.search.Clear(); window.debounce.Stop();
            window.RefreshSnapshot(); Pump(() => window.nodes.Length == 28);
            window.Select(anchor.Id);
            anchor.IsSensitive = true;
            check(!window.copy.IsEnabled && window.picture.Source == null && window.preview.Text.Length == 0, "sensitivity change revokes cached preview immediately");
            window.RefreshSnapshot(); Pump(() => window.nodes.Length == 28);
            window.Select(anchor.Id); window.CenterOn(anchor.Id);
            var protectedCard = window.canvas.Children.OfType<System.Windows.Controls.Button>().Single(b => Equals(b.Tag, anchor.Id));
            protectedCard.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = MouseEnterEvent });
            check(window.readingText.Text == "********" && window.readingMedia.Content == null, "instant reading never reveals protected contents");
            store.Prune(DateTime.UtcNow.AddYears(1));
            check(window.readingText.Text == "" && window.readingEntry == null, "expiry clears the reading surface synchronously");
            check(window.nodes.Length == 0 && !window.copy.IsEnabled && !window.home.IsEnabled, "expiry without Changed removes nodes and actions");
            var large = Enumerable.Range(0, 6000).Select(i => new MapEntry(Guid.NewGuid(), "item", null, null, "item", "", "text", null, null, false, time, time.AddSeconds(i))).ToArray();
            check(HistoryMap.Layout(large, false).Length == large.Length, "large history preserves every entry");
            window.nodes = HistoryMap.Layout(large, false); window.overview = false; window.Fit(); window.UpdateLayout();
            check(window.overview && window.canvas.Children.Count > 0 && window.canvas.Children.Count < 100 && window.summaryCards.Sum(c => c.Group.Entries.Length) == 6000, "large fitted map uses bounded readable groups with exact counts");
            check(window.nodes.Select(n => n.Position.Y).Distinct().Count() > 1, "nearby entries occupy distinct positions around the timeline");
            check(window.nodes.Zip(window.nodes.Skip(1)).All(p => p.First.Position.X < p.Second.Position.X), "earlier entries remain left of later entries");
            check(window.nodes.Zip(window.nodes.Skip(1)).All(p => p.Second.Position.X - p.First.Position.X >= 280), "neighboring cards do not overlap");
            var continuous = window.nodes;
            window.nodes = continuous.Where((_, i) => i % 7 != 0).ToArray();
            bool visibleMatches = true;
            foreach (var zoom in new[] { .25, .49, .55, 1.0, 2.5 })
            {
                window.scale = zoom;
                double middle = window.ScreenRect(window.nodes[2300]).Right;
                foreach (double left in new[] { -5000, middle, middle + 1, window.ScreenRect(window.nodes[^1]).Right + 1 })
                {
                    var (first, end) = window.VisibleColumns(left, left + 800);
                    var expected = window.nodes.Where(n => window.ScreenRect(n).Right >= left && window.ScreenRect(n).Left <= left + 800);
                    visibleMatches &= end - first < 32 && window.nodes[first..end].SequenceEqual(expected);
                }
            }
            check(visibleMatches, "viewport lookup agrees with a full scan across zoom levels, missing cards and map edges");
            window.nodes = continuous;
            window.overview = true; window.Fit(); window.UpdateLayout();
            check(window.canvas.Children.OfType<System.Windows.Controls.Button>().Count() == large.Select(e => e.Date(false).Date).Distinct().Count(), "day overview aggregates every local day into one reachable cluster");
            window.nodes = HistoryMap.Layout(large.Select((e, i) => e with { Used = time.AddDays(i) }), false); window.Fit();
            check(window.canvas.Children.Count > 0 && window.canvas.Children.Count < 100, "many pinned dates keep day overview rendering bounded");
            check(window.summaryCards.Sum(c => c.Group.Entries.Length) == 6000 && window.summaryCards.All(c => c.Group.Entries.Length < 6000), "long history ranges partition all entries into smaller drillable groups");
            var nested = HistoryMap.Groups(window.summaryCards[0].Group.Entries, false, 4);
            check(nested.Length > 1 && nested.Sum(g => g.Entries.Length) == window.summaryCards[0].Group.Entries.Length, "range drill-down progresses without losing entries");
            for (int i = 0; i < 104; i++) store.Items.Add(new ClipItem { Text = i % 3 == 0 ? "Review notes\nCheck the layout, keyboard navigation and zoom behavior" : i % 3 == 1 ? "https://example.test/projects/history-map/navigation" : "D:\\Projects\\Sample\\notes\\history-map-review.md", SourceApp = "", CreatedAt = time.AddDays(i < 4 ? -30 + i * 7 : 0).AddMinutes(i), LastUsedAt = time.AddDays(i < 4 ? -30 + i * 7 : 0).AddMinutes(i) });
            window.original = window.selected = store.Items[40].Id; window.Width = 1280; window.Height = 820; window.railOpen = window.inspectorOpen = true; window.ResizePanes(); window.RefreshSnapshot(); Pump(() => window.nodes.Length == 104); window.UpdateLayout();
            foreach (bool dark in new[] { true, false })
            {
                ((App)Application.Current).ApplyTheme(dark); window.UpdateLayout();
                window.CenterOn(window.selected); window.CaptureMap(Path.Combine(directory, $"review-centered-{(dark ? "dark" : "light")}.png"));
                window.Fit(); window.CaptureMap(Path.Combine(directory, $"review-fit-{(dark ? "dark" : "light")}.png"));
                window.overview = true; window.Fit(); window.CaptureMap(Path.Combine(directory, $"review-days-{(dark ? "dark" : "light")}.png"));
            }
            window.railOpen = window.inspectorOpen = false; window.ResizePanes(); window.UpdateLayout(); window.CenterOn(window.selected);
            window.CaptureMap(Path.Combine(directory, "review-workspace.png"));
            var compact = new HistoryMapWindow(store) { Width = 800, Height = 820 };
            try
            {
                compact.original = compact.selected = store.Items[40].Id; compact.Show(); compact.RefreshSnapshot(); Pump(() => compact.nodes.Length == 104); compact.UpdateLayout(); compact.ResizePanes(); compact.UpdateLayout(); compact.CenterOn(compact.selected);
                compact.Width = 640; compact.Height = 480; compact.UpdateLayout();
                check(System.Windows.Controls.Grid.GetRow(compact.reader) == 1 && compact.timeline.ActualHeight > 80 && compact.reader.ActualHeight > 80, "narrow timeline stacks the list and reading area");
                compact.CaptureMap(Path.Combine(directory, "timeline-compact.png"));
                compact.SetTimeline(false); compact.Width = 800; compact.Height = 820; compact.UpdateLayout();
                check(!compact.rail.IsVisible && !compact.inspector.IsVisible, "first compact opening keeps auxiliary panes hidden");
                compact.CaptureMap(Path.Combine(directory, "map-first-compact.png"));
                compact.previewToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); compact.UpdateLayout();
                check(compact.inspector.IsVisible && !compact.rail.IsVisible, "preview opens on demand");
                compact.Fit(); compact.CaptureMap(Path.Combine(directory, "semantic-compact.png"));
                compact.Width = 640; compact.Height = 480; compact.UpdateLayout(); compact.Fit(); compact.UpdateLayout();
                compact.CaptureMap(Path.Combine(directory, "semantic-short.png"));
                check(ControlsOutsideCanvas(compact) && compact.summaryCards.All(c => c.Bounds.Bottom <= compact.canvas.ActualHeight + 1 && c.Bounds.Right <= compact.canvas.ActualWidth + 1), "short narrow overview keeps controls outside the map and groups inside");
                var selectedGroup = compact.summaryCards.First(c => c.Group.Entries.Any(e => e.Id == compact.selected)).Group;
                compact.Zoom(compact.scale * 1.25, compact.Center); Pump(() => !compact.groupPending && compact.nodes.Length == selectedGroup.Entries.Length);
                check(compact.calendar.SelectedDates.Min() == selectedGroup.From && compact.calendar.SelectedDates.Max() == selectedGroup.To, "toolbar and keyboard zoom open the selected group rather than the canvas-center group");
                compact.BackToOverview(); Pump(() => !compact.groupPending && compact.nodes.Length == 104);
                var rangeCard = compact.summaryCards.First(c => c.Group.From != c.Group.To);
                var range = rangeCard.Group;
                compact.Zoom(compact.scale * 1.25, new Point(rangeCard.Bounds.X + 20, rangeCard.Bounds.Y + 20), pointerTarget: true); Pump(() => !compact.groupPending && compact.nodes.Length == range.Entries.Length);
                check(compact.calendar.SelectedDates.Min() == range.From && compact.month == range.From, "wheel zoom targets the pointed group and updates the calendar month");
                check(compact.overview && compact.summaryCards.Count > 1, "opening a date range drills into smaller readable groups");
                check(compact.clearFilters.IsVisible && !compact.filterPanel.IsVisible, "compact filtered map exposes a clear action while search remains closed");
                compact.UpdateLayout();
                check(compact.mapBack.IsVisible && ControlsOutsideCanvas(compact) && compact.summaryCards.All(c => c.Bounds.Bottom <= compact.canvas.ActualHeight + 1), "active-filter range overview keeps Back available and controls outside the map");
                compact.CaptureMap(Path.Combine(directory, "map-filter-active.png"));
                compact.CaptureMap(Path.Combine(directory, "semantic-range.png"));
                compact.BackToOverview(); Pump(() => !compact.groupPending && compact.nodes.Length == 104);
                compact.Width = 800; compact.Height = 820; compact.UpdateLayout();
                compact.datesToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); compact.UpdateLayout();
                check(compact.rail.IsVisible && !compact.inspector.IsVisible, "explicit compact Dates choice opens the calendar drawer");
                compact.Width = 1280; compact.UpdateLayout(); compact.Width = 800; compact.UpdateLayout();
                check(compact.rail.IsVisible, "explicit pane choices survive width changes");
            }
            finally { compact.Close(); }

            var imageDir = Path.Combine(directory, "thumbnail-fixture"); Directory.CreateDirectory(imageDir);
            var imageStore = new HistoryStore(Path.Combine(imageDir, "map.dat"));
            var strip = new DrawingVisual();
            using (var dc = strip.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(23, 38, 49)), null, new Rect(0, 0, 932, 126));
                void TerminalLine(string text, Brush ink, double y) => dc.DrawText(new FormattedText(text,
                    System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 22, ink, 1), new Point(22, y));
                TerminalLine("D:\\Projects\\CopyBuffalo> dotnet build -c Release", Brushes.White, 12);
                TerminalLine("Build succeeded.", Brushes.LightGreen, 50);
                TerminalLine("0 warnings    0 errors", Brushes.LightSteelBlue, 85);
            }
            var bitmapFixture = new RenderTargetBitmap(932, 126, 96, 96, PixelFormats.Pbgra32); bitmapFixture.Render(strip); bitmapFixture.Freeze();
            ImageFiles.Write(imageStore.ImagesDir, "synthetic-map-image", bitmapFixture);
            var imageItem = new ClipItem { ImageHash = "synthetic-map-image", ImageWidth = 932, ImageHeight = 126, SourceApp = "ShareX", ImageDir = imageStore.ImagesDir, CreatedAt = time, LastUsedAt = time };
            var protectedImage = new ClipItem { ImageHash = "synthetic-map-image", ImageWidth = 8, ImageHeight = 8, ImageDir = imageStore.ImagesDir, CreatedAt = time, LastUsedAt = time, IsSensitive = true };
            imageStore.Items.Add(imageItem); imageStore.Items.Add(protectedImage);
            foreach (var (source, text, hoursAgo) in new[] { ("Notepad", "Карта истории\nПроверить чтение длинного снимка на масштабе 69%.", 1), ("Terminal", "dotnet build -c Release", 2), ("Explorer", @"D:\Projects\CopyBuffalo\Assets", 23) })
                imageStore.Items.Add(new ClipItem { Text = text, SourceApp = source, CreatedAt = time.AddHours(-hoursAgo), LastUsedAt = time.AddHours(-hoursAgo) });
            var fixtureColors = new[] { Colors.CornflowerBlue, Colors.SeaGreen, Colors.Coral, Colors.MediumPurple };
            for (int i = 0; i < fixtureColors.Length; i++)
            {
                var drawing = new DrawingVisual();
                using (var dc = drawing.RenderOpen())
                {
                    dc.DrawRectangle(new SolidColorBrush(fixtureColors[i]), null, new Rect(0, 0, 120, 72));
                    dc.DrawRectangle(Brushes.White, null, new Rect(10 + i * 6, 14, 34, 34));
                    dc.DrawLine(new Pen(Brushes.White, 4), new Point(55, 22), new Point(105, 22));
                    dc.DrawLine(new Pen(Brushes.White, 4), new Point(55, 36), new Point(90 + i * 4, 36));
                }
                var thumbnailFixture = new RenderTargetBitmap(120, 72, 96, 96, PixelFormats.Pbgra32); thumbnailFixture.Render(drawing); thumbnailFixture.Freeze();
                string hash = "map-sample-" + i; ImageFiles.Write(imageStore.ImagesDir, hash, thumbnailFixture);
                imageStore.Items.Add(new ClipItem { ImageHash = hash, ImageWidth = 120, ImageHeight = 72, ImageDir = imageStore.ImagesDir, CreatedAt = time.AddMinutes(i + 1), LastUsedAt = time.AddMinutes(i + 1) });
            }
            var imageWindow = new HistoryMapWindow(imageStore);
            try
            {
                imageWindow.original = imageWindow.selected = imageItem.Id; imageWindow.Show(); imageWindow.RefreshSnapshot(); Pump(() => imageWindow.nodes.Length == imageStore.Items.Count);
                imageWindow.UpdateLayout();
                Pump(() => imageWindow.readingMedia.Content is System.Windows.Controls.Image { Source: BitmapSource { PixelWidth: 932 } });
                var stripImage = (System.Windows.Controls.Image)imageWindow.readingMedia.Content;
                check(stripImage.ActualWidth > 580 && stripImage.ActualWidth / stripImage.ActualHeight > 7, "932 by 126 strip renders at reading width with original aspect and detail");
                ((App)Application.Current).ApplyTheme(true);
                imageWindow.CaptureMap(Path.Combine(directory, "timeline-strip.png"));
                double fittedWidth = stripImage.ActualWidth;
                imageWindow.imageZoom.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); imageWindow.UpdateLayout();
                check(imageWindow.enlarged && stripImage.ActualWidth >= fittedWidth * 1.95 && imageWindow.imageViewport.ScrollableWidth > 0, "image zoom doubles the fitted size and exposes scrolling");
                imageWindow.imageViewport.ScrollToRightEnd(); imageWindow.UpdateLayout();
                check(imageWindow.imageViewport.HorizontalOffset > 0, "zoomed strip can be read to its far edge");
                imageWindow.CaptureMap(Path.Combine(directory, "timeline-zoom.png"));
                imageWindow.imageZoom.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); imageWindow.UpdateLayout();
                check(!imageWindow.enlarged && Math.Abs(stripImage.ActualWidth - fittedWidth) < 2, "fit restores the complete strip without changing selection");
                imageWindow.SetTimeline(false); imageWindow.UpdateLayout(); imageWindow.Zoom(.69, imageWindow.Center);
                imageWindow.CaptureMap(Path.Combine(directory, "map-strip-69.png"));
                imageWindow.UpdateLayout(); imageWindow.CenterOn(imageItem.Id); imageWindow.Zoom(.25, imageWindow.Center); imageWindow.UpdateLayout();
                Pump(() => imageWindow.mapThumbnailLoads.Count == 0 && imageWindow.mapThumbnails.Count >= 4);
                check(imageWindow.readingMedia.Content is System.Windows.Controls.Image { Source: not null }, "reading area renders the selected image from the thumbnail cache");
                imageWindow.CaptureMap(Path.Combine(directory, "zoom-images-wide.png"));
                imageWindow.Width = 800; imageWindow.UpdateLayout(); imageWindow.CaptureMap(Path.Combine(directory, "zoom-images-compact.png"));
                var thumbnails = imageWindow.canvas.Children.OfType<System.Windows.Controls.Button>().Select(b => b.Content).OfType<System.Windows.Controls.DockPanel>().SelectMany(p => p.Children.OfType<System.Windows.Controls.Image>()).ToArray();
                check(thumbnails.Count(i => i.Source != null) >= 4, "zoomed-out image cards display distinct synthetic thumbnails");
                check(thumbnails.All(i => i.Stretch == Stretch.Uniform), "image previews preserve their full aspect ratio without cropping");
                var entry = imageWindow.snapshot.Single(e => e.Id == imageItem.Id);
                var holder = new System.Windows.Controls.Image(); int frame = imageWindow.BeginMapFrame();
                _ = imageWindow.RequestMapThumbnail(holder, entry, frame); Pump(() => holder.Source != null);
                check(holder.Source is BitmapSource, "visible non-sensitive image thumbnail loads asynchronously");
                var secretHolder = new System.Windows.Controls.Image();
                _ = imageWindow.RequestMapThumbnail(secretHolder, imageWindow.snapshot.Single(e => e.Id == protectedImage.Id), frame);
                check(secretHolder.Source == null, "sensitive image never receives a cached thumbnail");
                Pump(() => imageWindow.mapThumbnailLoads.Count == 0 && imageWindow.mapThumbnailGate.CurrentCount == 3);
                imageWindow.ClearMapThumbnails(); frame = imageWindow.BeginMapFrame();
                var invalidHolder = new System.Windows.Controls.Image();
                for (int i = 0; i < 3; i++) imageWindow.mapThumbnailGate.Wait();
                Task<BitmapSource?>? invalidWork = null;
                try { _ = imageWindow.RequestMapThumbnail(invalidHolder, entry, frame); invalidWork = imageWindow.mapThumbnailLoads[entry.Hash!]; imageItem.IsSensitive = true; }
                finally { imageWindow.mapThumbnailGate.Release(3); }
                Pump(() => invalidWork!.IsCompleted);
                check(invalidWork!.IsCanceled && invalidHolder.Source == null && imageWindow.invalid.Contains(imageItem.Id), "sensitivity change cancels an in-flight image thumbnail");
                imageItem.IsSensitive = false; imageWindow.RefreshSnapshot(); Pump(() => imageWindow.nodes.Length == imageStore.Items.Count);
                Pump(() => imageWindow.mapThumbnailLoads.Count == 0 && imageWindow.mapThumbnailGate.CurrentCount == 3);
                entry = imageWindow.snapshot.Single(e => e.Id == imageItem.Id); imageWindow.ClearMapThumbnails(); frame = imageWindow.BeginMapFrame();
                var closedHolder = new System.Windows.Controls.Image();
                for (int i = 0; i < 3; i++) imageWindow.mapThumbnailGate.Wait();
                Task<BitmapSource?>? closedWork = null;
                try { _ = imageWindow.RequestMapThumbnail(closedHolder, entry, frame); closedWork = imageWindow.mapThumbnailLoads[entry.Hash!]; imageWindow.Close(); }
                finally { imageWindow.mapThumbnailGate.Release(3); }
                Pump(() => closedWork!.IsCompleted);
                check(closedWork!.IsCanceled && closedHolder.Source == null && imageWindow.mapThumbnails.Count == 0, "closing map cancels queued thumbnail work and clears cache");
            }
            finally { if (!imageWindow.closed) imageWindow.Close(); }
        }
        finally { window.Close(); Motion.Enabled = motion; ((App)Application.Current).ApplyTheme(); }
        check(window.observed.Count == 0 && window.closed, "window cleanup detaches subscriptions");
    }
    void CaptureMap(string path)
    {
        UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual(); using (var dc = drawing.RenderOpen()) dc.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight), Stretch = Stretch.Fill }, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); bitmap.Render(drawing);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(path); png.Save(file);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetUserObjectInformation(IntPtr handle, int index, System.Text.StringBuilder value, int length, out int needed);
}

partial class PanelWindow
{
    internal static void CheckSettingsHistory(string directory, Action<bool, string> check)
    {
        var store = new HistoryStore(Path.Combine(directory, "settings-history.dat"));
        const string source = "ЯС42-000839";
        store.Items.Add(new ClipItem { Text = source });
        store.Items.Add(new ClipItem { Text = "Protected text", IsSensitive = true });
        store.Items.Add(new ClipItem { Text = "Image", ImageHash = "synthetic" });
        var panel = new PanelWindow(store, new SymbolCatalog(Path.Combine(directory, "settings-symbols.json")));
        int externalPastes = 0;
        panel.PasteRequested += (_, _) => externalPastes++;
        try
        {
            panel.Show();
            panel.OpenSettings();
            panel.ShowSettingsPage(6); // поля автозамены на своей вкладке
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            panel.PasteReplacementRule = new(true, "ЯС42-", "first-second");
            panel.ReplacementBoxes[0].To.Focus();
            panel.ReplacementBoxes[0].To.Select(6, 6);
            check(!panel.HandleSettingsHistoryHotkey(IntPtr.Zero) && panel.HandleSettingsHistoryHotkey(panel._hwnd)
                && panel.SettingsFlyout.IsVisible && panel.SettingsHistoryPicker.IsVisible,
                "settings history: Win+V opens a picker only from the settings window");
            check(panel.SettingsHistoryList.Items.Count == 1 && panel.SettingsHistoryCopy.IsEnabled,
                "settings history: the picker offers only eligible text");
            panel.SettingsHistorySearch.Text = "no match";
            check(!panel.SettingsHistoryList.HasItems && !panel.SettingsHistoryCopy.IsEnabled,
                "settings history: filtering removes the stale selection");
            panel.SettingsHistorySearch.Text = "000839";
            LocalizationChecks.Save(panel.Root, 792, 600, Path.Combine(directory, "settings-history.png"));
            panel.SettingsHistoryCopy.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            check(System.Windows.Clipboard.GetText() == source && store.Items.Count == 3 && externalPastes == 0
                && panel.ReplacementBoxes[0].To.Text == "first-second" && !panel.PickingSettingsHistory,
                "settings history: copying uses the original text without external paste or a duplicate");
            check(panel.ReplacementBoxes[0].To.IsKeyboardFocused && panel.ReplacementBoxes[0].To.SelectionStart == 6 && panel.ReplacementBoxes[0].To.SelectionLength == 6,
                "settings history: focus and selection return to the same field");
            System.Windows.Input.ApplicationCommands.Paste.Execute(null, panel.ReplacementBoxes[0].To);
            check(panel.ReplacementBoxes[0].To.Text == "first-" + source && panel.ReplacementBoxes[0].From.Text == "ЯС42-",
                "settings history: Ctrl+V changes only the selected range in the original field");
            panel.ReplacementBoxes[0].From.Focus();
            panel.ReplacementBoxes[0].From.Select(1, 2);
            bool cancelled = panel.HandleSettingsHistoryHotkey(panel._hwnd) && panel.HandleSettingsHistoryHotkey(panel._hwnd);
            check(cancelled && !panel.PickingSettingsHistory && panel.ReplacementBoxes[0].From.IsKeyboardFocused
                && panel.ReplacementBoxes[0].From.SelectionStart == 1 && panel.ReplacementBoxes[0].From.SelectionLength == 2
                && System.Windows.Clipboard.GetText() == source, "settings history: pressing Win+V again returns to the field without copying");
        }
        finally { panel.Close(); }
    }

    internal static void CheckSearchPaste(string directory, Action<bool, string> check)
    {
        var panel = new PanelWindow(new HistoryStore(Path.Combine(directory, "search.dat")), new SymbolCatalog(Path.Combine(directory, "symbols.json")));
        try
        {
            const string text = "Кириллица 中文 \U0001F9AC";
            System.Windows.Clipboard.SetText(text);
            System.Windows.Input.ApplicationCommands.Paste.Execute(null, panel.Search);
            check(panel.Search.Text == text, "native paste accepts Unicode into empty search");
            panel.Search.SelectAll(); System.Windows.Clipboard.SetText("replacement");
            System.Windows.Input.ApplicationCommands.Paste.Execute(null, panel.Search);
            check(panel.Search.Text == "replacement", "native paste replaces search selection");
            System.Windows.Input.ApplicationCommands.Undo.Execute(null, panel.Search);
            check(panel.Search.Text == text, "native undo restores previous search");
            check(panel.List.Focusable && panel.PinnedList.Focusable && panel.List.FocusVisualStyle != null, "history lists expose a visible keyboard focus mode");
        }
        finally { panel.Close(); }
    }
}
