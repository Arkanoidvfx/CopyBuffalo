using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

/// <summary>`--pin-livetest dir`: drives the REAL mouse and Alt key over a synthetic panel for about 15 s.
/// The OS move and size loops cannot be faked, so this is the only test of the drag-out, resize and crop.
/// Every press lands on the test's own windows: the thumbnail, the pin, its menu. Interactive desktop only.</summary>
static class ImagePinChecks
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    const uint LeftDown = 2, LeftUp = 4, RightDown = 8, RightUp = 0x10;
    static string _file = "";
    static volatile bool _rowDrag; // a row drag started: drop it back on the test panel, never on another app
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int cbSize, flags; public IntPtr active, focus, capture, menuOwner, moveSize, caret; public Native.RECT caretRect; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    static string Describe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "0";
        var name = new System.Text.StringBuilder(256); GetClassName(hwnd, name, 256);
        uint thread = GetWindowThreadProcessId(hwnd, out uint pid);
        return $"0x{hwnd:X} {name} pid={pid} tid={thread}";
    }

    internal static void Live(string directory)
    {
        int failures = 0;
        string file = _file = Path.Combine(directory, "pin-livetest.log");
        File.WriteAllText(file, "");
        var beat = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        beat.Tick += (_, _) => File.AppendAllText(file, $"       {DateTime.Now:HH:mm:ss.fff} ui alive, cursor {(Native.GetCursorPos(out var cp) ? $"{cp.X},{cp.Y}" : "?")} lbutton={Native.IsDown(1)}\n");
        beat.Start();
        ImagePin.Trace = line => { if (line == "row drag") _rowDrag = true; File.AppendAllText(file, $"       {DateTime.Now:HH:mm:ss.fff} {line}\n"); };
        // A hung OS loop would leave the button or Alt held: release them and exit on our own.
        uint ui = GetCurrentThreadId();
        File.AppendAllText(file, $"     ui thread {ui}, pid {Environment.ProcessId}\n");
        new Thread(() =>
        {
            for (int i = 0; i < 80; i++)
            {
                Thread.Sleep(500);
                var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
                if (GetGUIThreadInfo(ui, ref info) && (info.flags != 0 || info.capture != IntPtr.Zero))
                    File.AppendAllText(file, $"       probe flags=0x{info.flags:X} capture={Describe(info.capture)} movesize={Describe(info.moveSize)} menu={Describe(info.menuOwner)} fg={Describe(Native.GetForegroundWindow())}\n");
            }
        }) { IsBackground = true }.Start();
        new Thread(() =>
        {
            Thread.Sleep(45000);
            File.AppendAllText(file, "HUNG\n");
            mouse_event(LeftUp | RightUp, 0, 0, 0, IntPtr.Zero);
            Native.SendKeys((0x87, true), (0x87, false), (Native.VK_MENU, false));
            Environment.Exit(2);
        }) { IsBackground = true }.Start();
        // Appended line by line: a hung OS loop still leaves the steps before it.
        void Check(bool ok, string message) { File.AppendAllText(file, (ok ? "ok   " : "FAIL ") + message + "\n"); if (!ok) failures++; }

        var store = new HistoryStore(Path.Combine(directory, "history.dat"));
        // Left half red, right half blue: 2:1, so aspect and crop offsets are easy to check.
        var pixels = new byte[600 * 300 * 4];
        for (int i = 0; i < 600 * 300; i++) { bool left = i % 600 < 300; pixels[i * 4] = (byte)(left ? 40 : 220); pixels[i * 4 + 2] = (byte)(left ? 220 : 40); pixels[i * 4 + 3] = 255; }
        ImageFiles.Write(store.ImagesDir, "pin", BitmapSource.Create(600, 300, 96, 96, PixelFormats.Bgra32, null, pixels, 600 * 4));
        var item = new ClipItem { ImageDir = store.ImagesDir, ImageHash = "pin", ImageWidth = 600, ImageHeight = 300, CreatedAt = DateTime.Now, LastUsedAt = DateTime.Now };
        store.Items.Add(item);
        var panel = new PanelWindow(store, new SymbolCatalog(Path.Combine(directory, "symbols.json"))) { ImageZoomDelayMs = 300 };
        panel.Show();
        panel.KeepOpen = true; // the test's own focus changes must not auto-hide it
        panel.UpdateLayout();

        Task.Run(() =>
        {
            try { Drive(panel, item, Check); }
            catch (Exception ex) { Check(false, "live test crashed: " + ex); }
            finally
            {
                mouse_event(LeftUp | RightUp, 0, 0, 0, IntPtr.Zero);
                Native.SendKeys((Native.VK_MENU, false));
                File.AppendAllText(file, failures == 0 ? "PASS\n" : $"{failures} FAILED\n");
                panel.Dispatcher.Invoke(() =>
                {
                    foreach (var pin in Application.Current.Windows.OfType<ImagePin>().ToList()) pin.Close();
                    panel.Close();
                    Application.Current.Shutdown(failures == 0 ? 0 : 1);
                });
            }
        });
    }

    static void Drive(PanelWindow panel, ClipItem item, Action<bool, string> check)
    {
        T Ui<T>(Func<T> f) => panel.Dispatcher.Invoke(f);
        int focusTaken = 0;
        void Wait(int ms) { Thread.Sleep(ms); panel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); }
        void Move(int x, int y) { SetCursorPos(x, y); Thread.Sleep(30); }
        void Drag(Point from, int dx, int dy)
        {
            File.AppendAllText(_file, $"     {DateTime.Now:HH:mm:ss.fff} drag {from.X},{from.Y} by {dx},{dy}\n");
            Move((int)from.X, (int)from.Y);
            mouse_event(LeftDown, 0, 0, 0, IntPtr.Zero); Thread.Sleep(80);
            for (int step = 1; step <= 8; step++) Move((int)from.X + dx * step / 8, (int)from.Y + dy * step / 8);
            if (_rowDrag) { for (int step = 7; step >= 0; step--) Move((int)from.X + dx * step / 8, (int)from.Y + dy * step / 8); Thread.Sleep(100); }
            File.AppendAllText(_file, $"     {DateTime.Now:HH:mm:ss.fff} moved, releasing{(_rowDrag ? " (row drag: back on the panel)" : "")}\n");
            mouse_event(LeftUp, 0, 0, 0, IntPtr.Zero);
            File.AppendAllText(_file, $"     {DateTime.Now:HH:mm:ss.fff} released\n");
            Wait(250);
            if (Pin() is { } p && Native.GetForegroundWindow() == Ui(() => new WindowInteropHelper(p).Handle)) focusTaken++;
        }
        void Click(Point at, bool right = false)
        {
            Move((int)at.X, (int)at.Y);
            mouse_event(right ? RightDown : LeftDown, 0, 0, 0, IntPtr.Zero); Thread.Sleep(50);
            mouse_event(right ? RightUp : LeftUp, 0, 0, 0, IntPtr.Zero); Wait(300);
        }
        // A lone Alt release would open the foreground app's menu bar: F24 in between cancels that.
        void AltUp() { Native.SendKeys((0x87, true), (0x87, false), (Native.VK_MENU, false)); Wait(200); }
        Point Center(FrameworkElement e) => Ui(() => e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2)));
        ImagePin? Pin() => Ui(() => Application.Current.Windows.OfType<ImagePin>().FirstOrDefault());
        Native.RECT Rect(ImagePin pin) { Native.GetWindowRect(Ui(() => new WindowInteropHelper(pin).Handle), out var r); return r; }
        Point Mid(Native.RECT r) => new((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        bool Near(int a, int b) => Math.Abs(a - b) <= 2;
        bool Through(ImagePin pin) => (Native.GetWindowLongPtr(Ui(() => new WindowInteropHelper(pin).Handle), Native.GWL_EXSTYLE).ToInt64() & 0x20) != 0;
        bool Hit(ImagePin pin, Point p) => GetAncestor(WindowFromPoint(new Native.POINT { X = (int)p.X, Y = (int)p.Y }), 2) == Ui(() => new WindowInteropHelper(pin).Handle);

        Image Thumbnail()
        {
            for (int t = 0; t < 40; t++)
            {
                if (Ui(() => Descendants(panel).OfType<Image>().FirstOrDefault(i => i.DataContext == item && i.Parent is Grid g && g.Parent is Border { Name: "ImagePreview" } && i.ActualWidth > 0)) is { } found) return found;
                Wait(50);
            }
            throw new InvalidOperationException("the thumbnail never appeared");
        }
        void Hover()
        {
            var at = Center(Thumbnail());
            Move((int)at.X, (int)at.Y - 80);
            for (int step = 1; step <= 4; step++) Move((int)at.X, (int)at.Y - 80 + 20 * step);
            for (int t = 0; t < 60 && !Ui(() => panel.ZoomOpen); t++) Wait(50);
            Wait(300); // grow animation
        }

        // 1. Hover the thumbnail until the zoom opens, then drag the zoomed picture out.
        Wait(800); // the panel's appear animation: until it is opaque the mouse passes through it
        var thumb = Thumbnail();
        var c = Center(thumb);
        Hover();
        var zh = Ui(() => panel.ZoomHandle);
        if (zh != IntPtr.Zero && Native.GetWindowRect(zh, out var zr))
            File.AppendAllText(_file, $"     zoom popup {Describe(zh)} rect {zr.Left},{zr.Top}-{zr.Right},{zr.Bottom} exstyle 0x{Native.GetWindowLongPtr(zh, Native.GWL_EXSTYLE).ToInt64():X} under cursor: {Describe(WindowFromPoint(new Native.POINT { X = (int)c.X, Y = (int)c.Y }))}\n");
        using (var shot = new System.Drawing.Bitmap(1000, 600))
        {
            using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(Math.Max(0, (int)c.X - 500), Math.Max(0, (int)c.Y - 300), 0, 0, shot.Size);
            shot.Save(Path.Combine(Path.GetDirectoryName(_file)!, "hover.png"));
        }
        check(Ui(() => panel.ZoomOpen), $"pin live: hovering the thumbnail opens the zoom (thumb {c.X:0},{c.Y:0} over={Ui(() => thumb.IsMouseOver)} " +
            $"panel visible={Ui(() => panel.IsVisible)} alt={Native.IsDown(0x12)} ctrl={Native.IsDown(0x11)} lbutton={Native.IsDown(1)} fg-is-panel={Native.GetForegroundWindow() == Ui(() => new WindowInteropHelper(panel).Handle)})");
        if (!Ui(() => panel.ZoomOpen)) return; // a drag now would be a row drag that drops into another app
        var zoom = Ui(() => panel.ZoomPictureBounds(item));
        check(zoom is { } z0 && Near((z0.Right - z0.Left), 2 * (z0.Bottom - z0.Top)), "pin live: the zoom shows the whole 2:1 picture");
        var z = zoom ?? default;
        Drag(c, 160, 90);
        var pin = Pin();
        check(pin != null && Ui(() => !panel.ZoomOpen), "pin live: dragging the zoomed image out creates a pin and closes the zoom");
        if (pin == null) return;
        var r = Rect(pin);
        // The move loop starts once the drag passes the threshold, a few pixels in: allow that much slack.
        check(Near(r.Right - r.Left, z.Right - z.Left) && Near(r.Bottom - r.Top, z.Bottom - z.Top), "pin live: the pin has the zoom's size");
        check(Near(r.Left, z.Left + 160) && Near(r.Top, z.Top + 90), $"pin live: the grabbed point stays under the cursor ({r.Left - z.Left},{r.Top - z.Top} of 160,90)");
        for (int t = 0; t < 40 && Ui(() => pin.FullWidth) != 600; t++) Wait(50);
        check(Ui(() => pin.FullWidth) == 600, "pin live: the full-resolution picture replaces the zoom preview");
        check(!Ui(() => pin.IsActive), $"pin live: the pin never takes focus (foreground is pin: {Native.GetForegroundWindow() == Ui(() => new WindowInteropHelper(pin).Handle)})");
        check(!Ui(() => panel.RowDragging), "pin live: the row drag did not start");

        // 2. Hover shows the close button.
        Move((int)Mid(r).X, (int)Mid(r).Y); Wait(200);
        check(Ui(() => pin.CloseShown), "pin live: hovering shows the close button");

        // 3. Right edge: resize at the same aspect.
        var before = r;
        Drag(new Point(r.Right - 3, Mid(r).Y), 100, 0);
        r = Rect(pin);
        check(r.Left == before.Left && r.Top == before.Top && Near(r.Right - r.Left, before.Right - before.Left + 100) && Near(r.Right - r.Left, 2 * (r.Bottom - r.Top)),
            $"pin live: dragging the right edge resizes at 2:1 ({before.Left},{before.Top} {before.Right - before.Left}x{before.Bottom - before.Top} -> {r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top})");

        // 4. Alt + left edge: crop at the same scale, then uncrop back to the whole image.
        Move((int)Mid(r).X, (int)Mid(r).Y);
        Native.SendKeys((Native.VK_MENU, true)); Wait(200);
        check(Ui(() => pin.Cropping) && !Ui(() => pin.CloseShown), "pin live: holding Alt shows the crop frame");
        before = r;
        Drag(new Point(r.Left + 3, Mid(r).Y), 80, 0);
        r = Rect(pin);
        var view = Ui(() => pin.View);
        double scale = (before.Right - before.Left) / 600.0;
        check(Near(r.Left, before.Left + 80) && r.Right == before.Right && r.Top == before.Top && r.Bottom == before.Bottom
              && Math.Abs(view.X - 80 / scale / 600) < .01, $"pin live: Alt + left edge crops at the same scale ({before.Left}-{before.Right} -> {r.Left}-{r.Right}, view x {view.X:0.###})");
        Drag(new Point(r.Left + 3, Mid(r).Y), -300, 0);
        r = Rect(pin);
        check(r.Left == before.Left && r.Right == before.Right && Ui(() => pin.View) == new Rect(0, 0, 1, 1), "pin live: uncropping stops at the whole image");
        AltUp();
        check(!Ui(() => pin.Cropping), "pin live: releasing Alt leaves crop mode");

        // 5. Move by dragging the middle.
        before = r;
        Drag(new Point(Mid(r).X, Mid(r).Y), 40, 30);
        r = Rect(pin);
        check(Near(r.Left, before.Left + 40) && Near(r.Top, before.Top + 30) && r.Right - r.Left == before.Right - before.Left, "pin live: dragging the middle moves the pin");
        Move((int)Mid(r).X, (int)Mid(r).Y);
        mouse_event(0x0800, 0, 0, unchecked((uint)-120), IntPtr.Zero); Wait(200); // MOUSEEVENTF_WHEEL, one notch down
        var small = Rect(pin);
        mouse_event(0x0800, 0, 0, 120, IntPtr.Zero); Wait(200);
        var wheeled = Rect(pin);
        check(small.Right - small.Left < r.Right - r.Left && Near((int)Mid(small).X, (int)Mid(r).X) && Near(wheeled.Right - wheeled.Left, r.Right - r.Left),
            $"pin live: the wheel scales the pin about its middle ({r.Right - r.Left} -> {small.Right - small.Left} -> {wheeled.Right - wheeled.Left})");
        r = wheeled;

        // 6. Menu: exactly Close, Opacity, Click through; clicking elsewhere on the pin closes it.
        Click(Mid(r), right: true);
        var menu = Ui(() => pin.ContextMenu);
        check(Ui(() => menu.IsOpen && menu.Items.Count == 3), "pin live: right-click opens the three-item menu");
        var menuRect = Ui(() => { var tl = menu.PointToScreen(new Point()); return new System.Windows.Rect(tl, new Size(menu.ActualWidth, menu.ActualHeight)); });
        var outside = new Point(r.Left + 10, r.Top + 10);
        check(!menuRect.Contains(outside), "pin live: the menu opens at the cursor, clear of the pin's corner");
        Click(outside);
        check(!Ui(() => menu.IsOpen) && Rect(pin).Left == r.Left, "pin live: clicking the pin outside the menu closes it without moving the pin");

        // 7. Opacity slider: drag its thumb left.
        Click(Mid(r), right: true);
        var thumbOf = Ui(() => Descendants(menu).OfType<Thumb>().First());
        Drag(Center(thumbOf), -75, 0);
        double opacity = Ui(() => pin.Opacity);
        check(opacity < .8 && opacity >= .2 && Ui(() => menu.IsOpen), $"pin live: the slider changes opacity and keeps the menu open ({opacity:0.00})");

        // 8. Click through: clicks pass, the close button stays hidden; Alt lifts it so the menu can turn it off.
        var through = Ui(() => menu.Items.OfType<MenuItem>().Last());
        Click(Center(through));
        Move((int)Mid(r).X, (int)Mid(r).Y); Wait(200);
        check(Ui(() => through.IsChecked) && Through(pin) && !Hit(pin, Mid(r)) && !Ui(() => pin.CloseShown),
            "pin live: click through lets the mouse through and hides the close button");
        Native.SendKeys((Native.VK_MENU, true)); Wait(200);
        check(!Through(pin) && Hit(pin, Mid(r)), "pin live: holding Alt makes a click-through pin reachable");
        Click(Mid(r), right: true);
        check(Ui(() => menu.IsOpen), "pin live: Alt + right-click opens the menu of a click-through pin");
        Click(Center(through));
        AltUp();
        check(!Ui(() => through.IsChecked) && !Through(pin) && Hit(pin, Mid(r)), "pin live: unchecking click through makes the pin take clicks again");

        // 9. The close button closes the pin.
        Move((int)Mid(r).X, (int)Mid(r).Y); Wait(200);
        var close = Ui(() => pin.CloseButton);
        Click(Center(close));
        Wait(200); // the leave animation
        check(Pin() == null, "pin live: the close button closes the pin after its leave animation");

        // 10. A second pin closes from the menu.
        var again = Center(Thumbnail());
        File.AppendAllText(_file, $"     thumbnail now at {again.X:0},{again.Y:0} (was {c.X:0},{c.Y:0})\n");
        c = again;
        Hover();
        if (!Ui(() => panel.ZoomOpen)) { check(false, $"pin live: the zoom opens again (panel visible {Ui(() => panel.IsVisible)})"); return; }
        Drag(c, -120, 60);
        pin = Pin();
        check(pin != null, $"pin live: a second image pins the same way (panel visible {Ui(() => panel.IsVisible)}, zoom {Ui(() => panel.ZoomOpen)})");
        if (pin == null) return;
        r = Rect(pin);
        Click(Mid(r), right: true);
        Click(Center(Ui(() => pin.ContextMenu.Items.OfType<MenuItem>().First())));
        Wait(200);
        check(Pin() == null, "pin live: the menu's Close closes the pin");
        check(focusTaken == 0, $"pin live: no move or resize left the pin focused ({focusTaken})");
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }
}
