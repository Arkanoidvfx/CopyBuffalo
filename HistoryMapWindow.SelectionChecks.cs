using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ArkCopyBuffer;

internal sealed partial class HistoryMapWindow
{
    /// <summary>Отметки панели на карте: значки, Shift+колесо, похожие, «только выбранные», меню и клавиши.</summary>
    internal static void CheckPanelSelection(string directory, Action<bool, string> check)
    {
        var path = Path.Combine(directory, "map-selection");
        var store = new HistoryStore(Path.Combine(path, "history.dat"));
        var now = DateTime.UtcNow.AddMinutes(-10);
        store.Add("заметка между снимками", null, null, now);
        var panel = new PanelWindow(store, new SymbolCatalog(Path.Combine(path, "symbols.json")));
        var images = new List<ClipItem>();
        foreach (var color in new[] { "#A35118", "#226872", "#704B9E", "#315FA2", "#447347" })
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle((Brush)new BrushConverter().ConvertFromString(color)!, null, new Rect(0, 0, 220, 100));
                dc.DrawText(new FormattedText($"Карта {images.Count + 1}", CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight,
                    new Typeface((FontFamily)panel.FindResource("TextFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 20, Brushes.White, 1), new Point(16, 18));
            }
            var bitmap = new RenderTargetBitmap(220, 100, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual); bitmap.Freeze();
            var (bgra, hash) = ImageFiles.Normalize(bitmap);
            ImageFiles.Write(store.ImagesDir, hash, bgra);
            store.AddImage(hash, 220, 100, now.AddSeconds(images.Count + 1), sourceApp: "Игра");
            var item = store.Items.Single(i => i.ImageHash == hash); item.ImageDir = store.ImagesDir; images.Add(item);
        }
        var map = new HistoryMapWindow(store, panel) { Width = 1280, Height = 820 };
        void Pump(Func<bool> complete)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!complete() && DateTime.UtcNow < until) { var frame = new DispatcherFrame(); map.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); Thread.Sleep(5); }
            check(complete(), "map selection async work completed");
        }
        Button? Card(ClipItem item) => map.canvas.Children.OfType<Button>().FirstOrDefault(b => Equals(b.Tag, item.Id));
        void Press(Key key) => map.SelectionKey(map, new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(map), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        try
        {
            map.original = map.selected = images[1].Id; map.Show(); map.RefreshSnapshot(); Pump(() => map.nodes.Length == 6);
            map.SetTimeline(false); map.UpdateLayout();
            check(map.selectionBar.Visibility == Visibility.Collapsed, "карта: без отметок полоса выбора скрыта");

            panel.ToggleSeriesItem(images[1]); Pump(() => map.marks.Count == 1);
            map.CenterOn(images[1].Id);
            check(map.marks[images[1].Id] == 1 && map.selectionBar.Visibility == Visibility.Visible && Card(images[1])?.Content is Grid,
                "карта: отметка из панели видна значком, полоса выбора появляется");

            map.WheelMark(images[1].Id, 1); map.WheelMark(null, 1);
            check(panel.SeriesItems.SequenceEqual([images[1], images[2], images[3]]), "карта + Shift+колесо: под курсором уже отмечена, щелчки отмечают следующие вправо");
            map.WheelMark(null, -1);
            check(panel.SeriesItems.SequenceEqual([images[1], images[2]]) && map.selected == images[2].Id, "карта + Shift+колесо: обратный щелчок снимает только последнюю отметку жеста");
            map.wheelMarked.Clear();
            var text = store.Items.Single(i => !i.IsImage);
            map.WheelMark(text.Id, 1);
            check(panel.SeriesItems.Contains(images[0]) && !text.InSeries, "карта + Shift+колесо: текст пропускается, отмечаются только картинки");
            map.wheelMarked.Clear();

            panel.ApplySimilar(images[0], new() { [images[0].ImageHash!] = 0, [images[3].ImageHash!] = 0.05, [images[4].ImageHash!] = 0.3 });
            Pump(() => map.marks.Count == 4);
            map.CenterOn(images[4].Id);
            var far = map.snapshotById[images[4].Id];
            check(map.Dimmed(far) && map.Dimmed(map.snapshotById[text.Id]) && !map.Dimmed(map.snapshotById[images[3].Id]) && Card(images[4])?.Opacity < 1,
                "карта + похожие: далёкие и текст приглушены, отмеченные похожие яркие");
            map.CaptureMap(Path.Combine(directory, "map-selection-similar.png"));

            map.onlyMarked.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Pump(() => map.nodes.Length == 4);
            check(map.nodes.All(n => map.marks.ContainsKey(n.Entry.Id)) && map.clearFilters.Visibility == Visibility.Visible, "карта: «только выбранные» собирает отмеченные вместе и считается фильтром");
            map.SetTimeline(true); map.UpdateLayout();
            check(map.timelineRows.Length == 4 && map.timelineRows.All(r => r.Item is { InSeries: true } && !r.Dim), "хронология: строки знают свою отметку");
            map.CaptureMap(Path.Combine(directory, "timeline-selection.png"));

            var menu = map.ShowEntryMenu(images[0].Id);
            var headers = menu?.Items.OfType<MenuItem>().Select(i => i.Header as string).ToArray() ?? [];
            check(menu is { IsOpen: true } && headers.Contains(UiText.T("Снять отметку")) && headers.Contains(UiText.T("Распознать текст"))
                && !headers.Contains(UiText.T("Открыть карту истории")) && !headers.Contains(UiText.T("На весь экран")), "карта: правый клик открывает меню записи панели без пунктов самой панели");
            if (menu != null) menu.IsOpen = false;

            Clipboard.Clear();
            var copying = map.CopyMarked(); Pump(() => copying.IsCompleted);
            check(Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Count == 4, "карта: Ctrl+C копирует все отмеченные картинки файлами");

            map.Focus(); Press(System.Windows.Input.Key.Escape); Pump(() => map.marks.Count == 0);
            check(panel.SeriesItems.Count == 0 && !map.marksOnly && map.IsVisible, "карта: Esc сначала снимает отметки, окно остаётся открытым");
            Pump(() => map.nodes.Length == 6);

            map.Select(text.Id); map.canvas.Focus(); Press(System.Windows.Input.Key.Delete);
            check(!store.Items.Contains(text), "карта: Del удаляет выбранную запись");
        }
        finally { panel.EndImageSeries(); map.Close(); panel.Close(); }
    }
}
