using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ArkCopyBuffer;

/// <summary>Отметки картинок и видео общие с панелью: выбранное на карте копируется и вставляется пачкой, меню записи то же.</summary>
internal sealed partial class HistoryMapWindow
{
    readonly PanelWindow? panel;
    readonly Dictionary<Guid, int> marks = []; // запись → номер в очереди
    readonly List<ClipItem> wheelMarked = []; // отмечены текущим жестом Shift+колесо, обратный щелчок снимает последнюю
    int wheelDirection;
    Guid markAnchor;
    bool marksOnly, marksPending;
    readonly StackPanel selectionBar = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock selectionCount = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 4, 0) };
    Button copyAll = null!, pasteAll = null!, onlyMarked = null!;
    const double NearSimilar = ImageSimilarity.Threshold + .04; // промахи порога видны ярко: их добирают Shift+колесом

    void BuildSelection(DockPanel navigation)
    {
        if (panel is not { } owner) return;
        selectionBar.Children.Add(selectionCount);
        copyAll = Button("Копировать все", () => _ = CopyMarked()); copyAll.ToolTip = "Ctrl+C";
        pasteAll = Button("Вставить все", () => owner.PasteSeries(all: true)); pasteAll.ToolTip = "Ctrl+Enter";
        onlyMarked = Button("Только выбранные", () => { marksOnly = !marksOnly; UpdateSelectionBar(); Schedule(); });
        var clear = Button("Снять выбор", owner.EndImageSeries); clear.ToolTip = "Esc";
        foreach (var b in new[] { copyAll, pasteAll, onlyMarked, clear }) selectionBar.Children.Add(b);
        selectionBar.ToolTip = T("Alt+клик — отметить, Shift+клик — диапазон, Shift+колесо — несколько подряд. Ctrl+C — копировать все, Ctrl+Enter — вставить все, Esc — снять выбор.");
        DockPanel.SetDock(selectionBar, Dock.Left); navigation.Children.Insert(1, selectionBar);
        owner.SeriesChanged += SeriesChanged;
        Closed += (_, _) => owner.SeriesChanged -= SeriesChanged;
        ReadMarks();
    }

    // Похожие отмечаются по одной: перерисовать карту один раз после всех.
    void SeriesChanged()
    {
        if (marksPending || closed) return;
        marksPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => { marksPending = false; if (!closed) ApplyMarks(); }));
    }

    void ApplyMarks()
    {
        ReadMarks();
        if (marksOnly && marks.Count == 0) { marksOnly = false; UpdateSelectionBar(); Schedule(); }
        Draw();
    }

    void ReadMarks()
    {
        marks.Clear();
        if (panel == null) return;
        foreach (var item in panel.SeriesItems) marks[item.Id] = item.SeriesNumber;
        if (marks.Count == 0) wheelMarked.Clear();
        UpdateSelectionBar(); DimRows();
    }

    void UpdateSelectionBar()
    {
        if (panel == null) return;
        selectionBar.Visibility = marks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        selectionCount.Text = UiText.F($"Выбрано: {marks.Count}");
        int left = panel.SeriesItems.Count(i => !i.SeriesInserted);
        pasteAll.Content = UiText.F($"Вставить все · {left}"); pasteAll.IsEnabled = left > 0;
        onlyMarked.BorderBrush = Brush(marksOnly ? "Accent" : "ControlStroke");
        UpdateFilterIndicator();
    }

    bool Dimmed(MapEntry entry) => panel?.SimilarRank is { } rank && !marks.ContainsKey(entry.Id)
        && !(entry.Hash != null && rank.TryGetValue(entry.Hash, out var distance) && distance <= NearSimilar);

    void DimRows() { foreach (var row in timelineRows) row.Dim = Dimmed(row.Entry); }

    /// <summary>Рамка и номер очереди у отмеченной карточки; в режиме похожих остальные приглушены.</summary>
    object MarkCard(Button card, MapEntry entry, object content)
    {
        if (marks.TryGetValue(entry.Id, out int number))
        {
            if (entry.Id != selected) card.BorderBrush = Brush("AccentRing");
            card.BorderThickness = new Thickness(2);
            var badge = new Border { Padding = new Thickness(5, 1, 5, 1), MinWidth = 20, Height = 22, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1), IsHitTestVisible = false, Background = Brush("MenuSurface"), BorderBrush = Brush("AccentRing"),
                Child = new TextBlock { Text = number.ToString(Culture), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush("TextPrimary"), HorizontalAlignment = HorizontalAlignment.Center } };
            card.Content = null; // содержимое переходит в сетку со значком
            var grid = new Grid(); grid.Children.Add((UIElement)content); grid.Children.Add(badge);
            return grid;
        }
        if (Dimmed(entry)) card.Opacity = .35;
        return content;
    }

    Dictionary<Guid, ClipItem> LiveItems() => store.Items.ToDictionary(i => i.Id);

    ClipItem? Markable(Guid id, Dictionary<Guid, ClipItem> live) =>
        live.TryGetValue(id, out var item) && item.IsVisualMedia && snapshotById.TryGetValue(id, out var entry) && !invalid.Contains(id) && entry.ContentMatches(item) ? item : null;

    /// <summary>Alt или Ctrl — отметить, Shift — отметить всё от прошлой отметки до этой. Текст выбирается как обычно.</summary>
    bool MarkClick(Guid id)
    {
        if (panel == null) return false;
        var modifiers = Keyboard.Modifiers;
        bool toggle = modifiers is ModifierKeys.Alt or ModifierKeys.Control, range = modifiers == ModifierKeys.Shift && marks.Count > 0;
        var live = LiveItems();
        if (!toggle && !range || Markable(id, live) is not { } item) return false;
        if (toggle) panel.ToggleSeriesItem(item);
        else
        {
            int to = Array.FindIndex(nodes, n => n.Entry.Id == id), from = Array.FindIndex(nodes, n => n.Entry.Id == markAnchor);
            if (from < 0) from = Enumerable.Range(0, nodes.Length).Where(i => marks.ContainsKey(nodes[i].Entry.Id)).DefaultIfEmpty(to).MinBy(i => Math.Abs(i - to));
            for (int i = Math.Min(from, to); i <= Math.Max(from, to) && i >= 0; i++)
                if (Markable(nodes[i].Entry.Id, live) is { InSeries: false } next) panel.ToggleSeriesItem(next);
        }
        markAnchor = id;
        Select(id);
        return true;
    }

    /// <summary>Shift+колесо: каждый щелчок отмечает следующую картинку по ходу прокрутки, обратный снимает последнюю из этого жеста.</summary>
    /// <param name="direction">+1 — дальше по хронологии (вправо на карте), −1 — назад.</param>
    void WheelMark(Guid? pointed, int direction)
    {
        if (panel == null || nodes.Length == 0) return;
        if (wheelMarked.Count > 0 && direction != wheelDirection)
        {
            var last = wheelMarked[^1]; wheelMarked.RemoveAt(wheelMarked.Count - 1);
            if (last.InSeries) panel.ToggleSeriesItem(last);
            if (wheelMarked.Count > 0) Select(wheelMarked[^1].Id);
            return;
        }
        wheelDirection = direction;
        var live = LiveItems();
        ClipItem? next = wheelMarked.Count == 0 && pointed is { } at && Markable(at, live) is { InSeries: false } under ? under : null;
        Guid from = wheelMarked.Count > 0 ? wheelMarked[^1].Id : pointed ?? selected;
        int start = Array.FindIndex(nodes, n => n.Entry.Id == from);
        if (start < 0 && next == null) return; // откуда крутить, уже нет на карте (запись удалили): не прыгать к самой старой
        for (int i = start + direction; next == null && i >= 0 && i < nodes.Length; i += direction)
            if (Markable(nodes[i].Entry.Id, live) is { InSeries: false } candidate) next = candidate;
        if (next == null) return;
        panel.ToggleSeriesItem(next);
        if (!next.InSeries) return;
        wheelMarked.Add(next); markAnchor = next.Id;
        Select(next.Id); Reveal(next.Id);
    }

    void Reveal(Guid id)
    {
        if (timelineMode || overview || nodes.FirstOrDefault(n => n.Entry.Id == id) is not { } node) return;
        var rect = ScreenRect(node);
        if (rect.Left >= 0 && rect.Right <= canvas.ActualWidth) return;
        offset.X += canvas.ActualWidth / 2 - (rect.Left + rect.Width / 2); Draw();
    }

    MapNode? NodeAt(Point at)
    {
        var (first, end) = VisibleColumns(at.X, at.X);
        for (int i = first; i < end; i++) if (ScreenRect(nodes[i]).Contains(at)) return nodes[i];
        return null;
    }

    ContextMenu? ShowEntryMenu(Guid id)
    {
        if (panel == null || !LiveItems().TryGetValue(id, out var item) || !snapshotById.TryGetValue(id, out var entry) || invalid.Contains(id) || !entry.ContentMatches(item)) return null;
        if (selected != id) Select(id);
        // Карточка под курсором пересоздаётся при выборе: меню держится за корень окна, а место берёт у мыши.
        return panel.ShowMenu(item, root, PlacementMode.MousePoint, fromMap: true);
    }

    /// <summary>Клавиши панели: Alt+Пробел — отметить, Ctrl+C и Ctrl+Enter — все отмеченные, Ctrl+P — закрепить, Del — удалить, Esc — снять отметки.</summary>
    void SelectionKey(object sender, KeyEventArgs e)
    {
        if (panel == null || Keyboard.FocusedElement is TextBoxBase) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var item = LiveItems().GetValueOrDefault(selected);
        bool current = item != null && snapshotById.TryGetValue(selected, out var entry) && !invalid.Contains(selected) && entry.ContentMatches(item);
        if (key == Key.Escape && marks.Count > 0) panel.EndImageSeries();
        else if (modifiers == ModifierKeys.Alt && key is Key.Space or Key.Enter && current && item!.IsVisualMedia) { if (!e.IsRepeat) { panel.ToggleSeriesItem(item); markAnchor = item.Id; } }
        else if (modifiers == ModifierKeys.Control && key == Key.Enter && marks.Count > 0) { if (!e.IsRepeat) panel.PasteSeries(all: true); }
        else if (modifiers == ModifierKeys.Control && key == Key.C && marks.Count > 0) { if (!e.IsRepeat) _ = CopyMarked(); }
        else if (modifiers == ModifierKeys.Control && key == Key.P && current) { if (!e.IsRepeat) store.TogglePin(item!); }
        else if (modifiers == ModifierKeys.None && key == Key.Delete && current && !overview) store.Remove(item!);
        else return;
        e.Handled = true;
    }

    void SelectionKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftShift or Key.RightShift) wheelMarked.Clear();
    }

    async Task CopyMarked()
    {
        if (panel == null) return;
        var items = panel.SeriesItems.Where(store.Items.Contains).ToArray();
        if (items.Length == 0) return;
        int version = ++copyVersion;
        bool Current() => !closed && version == copyVersion && items.All(store.Items.Contains);
        try
        {
            if (items.Length == 1) await Paster.SetClipboardAsync(items[0], false, store.ImagesDir, Current);
            else await Paster.SetImageSeriesClipboardAsync(items, store.ImagesDir, Current);
            if (Current()) { status.Visibility = Visibility.Collapsed; copyAll.Content = T("Скопировано"); copyFeedback.Stop(); copyFeedback.Start(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed) { App.Log(ex); SetStatus("Не удалось скопировать. Повторите попытку."); } }
    }
}
