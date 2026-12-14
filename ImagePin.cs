using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ArkCopyBuffer;

/// <summary>An image dragged out of the hover zoom. Stays on top until closed and never takes focus.
/// Drag moves it, edges resize it at its aspect; while Alt is held the edges crop instead (orange frame):
/// the picture keeps its scale, drag in to cut, drag out to reveal more. The wheel scales it about its middle; closing
/// sinks it away. Mechanics cut down from OnTopReplica2026.</summary>
sealed class ImagePin : Window
{
    const long ThickFrame = 0x40000; // WS_THICKFRAME
    const int Grip = 8, MinCrop = 24, MinSide = 24; // px of edge that resizes; smallest crop, in image pixels; smallest resize, in screen px
    static readonly Brush CropBrush = Frozen(Color.FromRgb(255, 145, 0));
    readonly Canvas _stage = new() { ClipToBounds = true };
    readonly Image _image = new() { Stretch = Stretch.Fill };
    readonly Border _frame = new() { BorderBrush = CropBrush, BorderThickness = new Thickness(3), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly Button _close;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly double _width, _height; // the image in its own pixels
    readonly Native.RECT _start;
    Rect _view = new(0, 0, 1, 1);     // the part shown, as fractions of the image
    Rect _dragView;
    Native.RECT _dragBounds;
    double _dragScale;                // screen px per image px during a crop drag
    bool _clickThrough, _cropMode, _dragCrop, _leaving, _left;
    IntPtr _hwnd;

    /// <param name="bounds">Where the picture starts, in screen pixels: right over the zoom it was dragged from.</param>
    internal ImagePin(ImageSource? preview, int width, int height, Native.RECT bounds, string name)
    {
        (_width, _height, _start) = (Math.Max(1, width), Math.Max(1, height), bounds);
        Title = name;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
        _image.Source = preview;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(_image, name);
        _stage.Children.Add(_image);
        _stage.SizeChanged += (_, _) => Fit();

        _close = (Button)XamlReader.Parse("""
            <Button xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Width="26" Height="26" Margin="0,10,10,0" HorizontalAlignment="Right" VerticalAlignment="Top"
                    Focusable="False" Visibility="Collapsed">
              <Button.Template>
                <ControlTemplate TargetType="Button">
                  <Border x:Name="Chip" CornerRadius="13" Background="#D91B1B1D" BorderBrush="#33FFFFFF" BorderThickness="1">
                    <TextBlock Text="&#xE8BB;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="10" Foreground="#F4F4F4"
                               HorizontalAlignment="Center" VerticalAlignment="Center"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Chip" Property="Background" Value="#F0C42B1C"/></Trigger>
                    <Trigger Property="IsPressed" Value="True"><Setter TargetName="Chip" Property="Background" Value="#FF9E2216"/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Button.Template>
            </Button>
            """);
        AutomationProperties.SetName(_close, UiText.T("Закрыть"));
        _close.Click += (_, _) => Close();
        // Alpha 1 under the picture: a layered window lets clicks through fully transparent pixels of a PNG.
        Content = new Grid { Background = Frozen(Color.FromArgb(1, 0, 0, 0)), Children = { _stage, _frame, _close } };
        ContextMenu = Menu();

        _poll.Tick += (_, _) => Poll();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            const long noActivate = 0x08000000; // WS_EX_NOACTIVATE: a reference picture never steals focus
            long style = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(style | noActivate | Native.WS_EX_TOOLWINDOW));
            Place();
            HwndSource.FromHwnd(_hwnd).AddHook(Hook);
            _poll.Start();
        };
        // Moving onto a monitor with another DPI rescales the window once (WM_DPICHANGED): put it back over the zoom.
        Loaded += (_, _) => Place();
        Closed += (_, _) => { _poll.Stop(); _image.Source = null; };
    }

    void Place() => Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, _start.Left, _start.Top,
        _start.Right - _start.Left, _start.Bottom - _start.Top, Native.SWP_NOACTIVATE);

    /// <summary>Swaps the zoom preview for the full-resolution picture once it is decoded.</summary>
    internal ImageSource? Source { set => _image.Source = value; }

    // For ImagePinChecks.
    internal static Action<string>? Trace;
    internal int FullWidth => (_image.Source as System.Windows.Media.Imaging.BitmapSource)?.PixelWidth ?? 0;
    internal bool CloseShown => _close.Visibility == Visibility.Visible;
    internal bool Cropping => _cropMode && _frame.Visibility == Visibility.Visible;
    internal Rect View => _view;
    internal Button CloseButton => _close;

    ContextMenu Menu()
    {
        var close = new MenuItem { Header = UiText.T("Закрыть"), Tag = "" };
        close.Click += (_, _) => Close();
        var slider = new Slider { Minimum = 20, Maximum = 100, Value = 100, Width = 150, IsMoveToPointEnabled = true, Margin = new Thickness(0, 6, 0, 0),
                                  SmallChange = 5, LargeChange = 10 };
        var label = new TextBlock();
        void ShowOpacity() => label.Text = $"{UiText.T("Непрозрачность")}  {slider.Value:0}%";
        slider.ValueChanged += (_, e) => { Opacity = e.NewValue / 100; ShowOpacity(); };
        ShowOpacity();
        AutomationProperties.SetName(slider, UiText.T("Непрозрачность"));
        var opacity = new MenuItem { Header = new StackPanel { Children = { label, slider } }, StaysOpenOnClick = true };
        var through = new MenuItem { Header = UiText.T("Клики насквозь"), IsCheckable = true };
        through.Click += (_, _) => { _clickThrough = through.IsChecked; ApplyClickThrough(); };
        return new ContextMenu { Items = { close, opacity, through } };
    }

    /// <summary>Alt held over the picture = crop mode, released = done. Polled, not a key event, because the pin
    /// never has focus. Alt also lifts click-through for as long as it is held: the way back to the menu.</summary>
    void Poll()
    {
        if (!Native.GetCursorPos(out var p) || !Native.GetWindowRect(_hwnd, out var r)) return;
        bool over = p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        bool alt = Native.IsDown(Native.VK_MENU) && !Native.IsDown(Native.VK_CONTROL);
        if (alt && over && !_cropMode) SetCropMode(true);
        else if (_cropMode && !alt && !Native.IsDown(0x01)) SetCropMode(false); // a running edge drag finishes first
        var close = over && !_clickThrough && !_cropMode ? Visibility.Visible : Visibility.Collapsed;
        if (_close.Visibility != close) _close.Visibility = close;
    }

    void SetCropMode(bool on)
    {
        _cropMode = on;
        _frame.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ApplyClickThrough();
    }

    /// <summary>A layered window (AllowsTransparency) with WS_EX_TRANSPARENT lets every click through to the window behind.</summary>
    void ApplyClickThrough()
    {
        const long transparent = 0x20;
        long style = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        long next = _clickThrough && !_cropMode ? style | transparent : style & ~transparent;
        if (next != style) Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(next));
    }

    /// <summary>The whole image is shown at the window's size; the part outside _view lies outside the clipped stage.
    /// One scale for both axes, from the width (crops and resizes keep it): a window whose height drifts from the crop
    /// shows a little more or less of the picture instead of stretching it.</summary>
    void Fit()
    {
        double w = _stage.ActualWidth / _view.Width, h = w * _height / _width;
        _image.Width = w; _image.Height = h;
        Canvas.SetLeft(_image, -_view.X * w);
        Canvas.SetTop(_image, -_view.Y * h);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case 0x020A: // WM_MOUSEWHEEL: one notch = 10 % bigger or smaller
                Zoom(Math.Sign((short)(wParam.ToInt64() >> 16)));
                handled = true;
                break;
            case 0x0084: // WM_NCHITTEST: edges size, the rest is client (a press there drags, see OnMouseLeftButtonDown)
                long lp = lParam.ToInt64();
                int x = (short)(lp & 0xFFFF), y = (short)((lp >> 16) & 0xFFFF);
                if (!Native.GetWindowRect(hwnd, out var r)) break;
                bool left = x < r.Left + Grip, right = x >= r.Right - Grip, top = y < r.Top + Grip, bottom = y >= r.Bottom - Grip;
                int hit = top && left ? 13 : top && right ? 14 : bottom && left ? 16 : bottom && right ? 17
                        : left ? 10 : right ? 11 : top ? 12 : bottom ? 15 : 0;
                if (hit == 0) break;
                handled = true;
                return hit;
            case 0x0021: // WM_MOUSEACTIVATE
                handled = true;
                return 3; // MA_NOACTIVATE
            case 0x00A1 when wParam.ToInt32() is >= 10 and <= 17: // WM_NCLBUTTONDOWN on an edge
                // Windows runs its size loop only for a window with a sizing frame. The frame lives just for this
                // drag: kept, it would let the move loop snap the pin to screen halves. WM_NCCALCSIZE hides it.
                long style = Native.GetWindowLongPtr(hwnd, -16).ToInt64(); // GWL_STYLE
                Native.SetWindowLongPtr(hwnd, -16, new IntPtr(style | ThickFrame));
                try { KeepFocus(() => SendMessage(hwnd, 0x0112, new IntPtr(0xF000 + wParam.ToInt32() - 9), lParam)); } // SC_SIZE + WMSZ_* edge
                finally { Native.SetWindowLongPtr(hwnd, -16, new IntPtr(style)); }
                handled = true;
                return IntPtr.Zero;
            case 0x0083: // WM_NCCALCSIZE: the client is the whole window, frame or not
                handled = true;
                return IntPtr.Zero;
            case 0x0232: // WM_EXITSIZEMOVE
                Trace?.Invoke("exit size/move");
                break;
            case 0x0231: // WM_ENTERSIZEMOVE
                Trace?.Invoke("enter size/move");
                _dragCrop = _cropMode || Native.IsDown(Native.VK_MENU); // Poll may not have ticked yet
                Native.GetWindowRect(hwnd, out _dragBounds);
                _dragView = _view;
                _dragScale = (_dragBounds.Right - _dragBounds.Left) / (_view.Width * _width);
                break;
            case 0x0214: // WM_SIZING
                var rect = Marshal.PtrToStructure<Native.RECT>(lParam);
                if (_dragCrop) CropToEdges(ref rect); else KeepAspect(ref rect, wParam.ToInt32());
                Marshal.StructureToPtr(rect, lParam, false);
                handled = true;
                return 1;
        }
        return IntPtr.Zero;
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!e.Handled) FollowCursor(); // handled: the close button
    }

    /// <summary>Moves with the cursor until the left button is released.</summary>
    internal void FollowCursor() => KeepFocus(() => { try { DragMove(); } catch (InvalidOperationException) { } }); // the button was already up

    /// <summary>The OS move and size loops activate the window despite WS_EX_NOACTIVATE: hand focus back.</summary>
    void KeepFocus(Action loop)
    {
        var before = Native.GetForegroundWindow();
        Trace?.Invoke("loop start");
        loop();
        Trace?.Invoke("loop end");
        if (before == _hwnd || before == IntPtr.Zero || Native.GetForegroundWindow() != _hwnd) return;
        Native.SetForegroundWindow(before);
        // Activation raises a topmost window (the panel) over the pin that was just dropped: put the pin back on top.
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | 0x2 | Native.SWP_NOACTIVATE); // SWP_NOMOVE
    }

    double Aspect => _view.Width * _width / (_view.Height * _height);

    void KeepAspect(ref Native.RECT r, int edge)
    {
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (edge is 3 or 6) w = (int)Math.Round(h * Aspect); else h = (int)Math.Round(w / Aspect); // WMSZ_TOP / WMSZ_BOTTOM
        if (Math.Min(w, h) < MinSide) (w, h) = w < h ? (MinSide, (int)Math.Round(MinSide / Aspect)) : ((int)Math.Round(MinSide * Aspect), MinSide);
        if (edge is 1 or 4 or 7) r.Left = r.Right - w; else r.Right = r.Left + w;   // left edges move the left side
        if (edge is 3 or 4 or 5) r.Top = r.Bottom - h; else r.Bottom = r.Top + h;   // top edges move the top side
    }

    /// <summary>Each window edge moves the matching crop edge by the same distance in image pixels,
    /// so the picture keeps its scale: drag in to cut, drag out to reveal up to the whole image.</summary>
    void CropToEdges(ref Native.RECT r)
    {
        var d = _dragBounds;
        double s = _dragScale, min = Math.Min(MinCrop, Math.Min(_width, _height));
        double gl = _dragView.Left * _width, gt = _dragView.Top * _height, gr = _dragView.Right * _width, gb = _dragView.Bottom * _height;
        double l = gl + (r.Left - d.Left) / s, t = gt + (r.Top - d.Top) / s;
        double rr = gr + (r.Right - d.Right) / s, b = gb + (r.Bottom - d.Bottom) / s;
        l = Math.Max(0, Math.Min(l, rr - min));
        t = Math.Max(0, Math.Min(t, b - min));
        rr = Math.Min(_width, Math.Max(rr, l + min));
        b = Math.Min(_height, Math.Max(b, t + min));
        // Put the window edges exactly where the clamped crop says.
        r.Left = d.Left + (int)Math.Round((l - gl) * s);
        r.Top = d.Top + (int)Math.Round((t - gt) * s);
        r.Right = d.Right + (int)Math.Round((rr - gr) * s);
        r.Bottom = d.Bottom + (int)Math.Round((b - gb) * s);
        _view = new Rect(l / _width, t / _height, (rr - l) / _width, (b - t) / _height);
    }

    static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Scales the window about its middle at its current aspect (cropped or not), like OnTopReplica's wheel.</summary>
    void Zoom(int dir)
    {
        if (dir == 0 || _leaving || !Native.GetWindowRect(_hwnd, out var r)) return;
        double w0 = r.Right - r.Left, h0 = r.Bottom - r.Top, scale = dir > 0 ? 1.1 : 1 / 1.1;
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        var mid = new Native.POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        double maxW = Native.GetMonitorInfo(Native.MonitorFromPoint(mid, Native.MONITOR_DEFAULTTONEAREST), ref info)
            ? info.rcMonitor.Right - info.rcMonitor.Left : double.MaxValue;
        int w = (int)Math.Round(Math.Min(w0 * scale, Math.Max(w0, maxW))), h = (int)Math.Round(w * h0 / w0);
        if (Math.Min(w, h) < 48 && dir < 0 || w == (int)w0) return; // smallest: a grabbable 48 px; largest: the monitor's width
        Native.SetWindowPos(_hwnd, IntPtr.Zero, mid.X - w / 2, mid.Y - h / 2, w, h, Native.SWP_NOACTIVATE | 0x4); // SWP_NOZORDER
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _left || !Motion.Enabled || !IsVisible) return;
        e.Cancel = true; // closes for real once it has sunk away
        Leave();
    }

    /// <summary>OnTopReplica's leave: 0.2 s, faster and faster, shrinks to 92 % about a point below the middle, drops
    /// 10 DIP and fades out. Clicks go through at once: nothing should grab a picture on its way out.
    /// shortcut: no 7° perspective lean (WPF 2D has no perspective); add it with Viewport3D if the flat sink looks off.</summary>
    void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _poll.Stop();
        _close.Visibility = _frame.Visibility = Visibility.Collapsed;
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64() | 0x20));
        var root = (FrameworkElement)Content;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var frame = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(10) };
        frame.Tick += (_, _) =>
        {
            double u = Math.Min(1, clock.Elapsed.TotalSeconds / 0.2), m = u * u, s = 1 - 0.08 * m;
            root.RenderTransform = new MatrixTransform(s, 0, 0, s, (1 - s) * root.ActualWidth / 2, (1 - s) * root.ActualHeight * 0.6 + 10 * m);
            root.Opacity = 1 - u * u * (3 - 2 * u);
            if (u < 1) return;
            frame.Stop();
            _left = true;
            Close();
        };
        frame.Start();
    }

    internal static void SelfTest(Action<bool, string> check)
    {
        var pin = new ImagePin(null, 1000, 500, new Native.RECT { Left = 100, Top = 100, Right = 600, Bottom = 350 }, "test")
            { _dragBounds = new Native.RECT { Left = 100, Top = 100, Right = 600, Bottom = 350 }, _dragScale = .5 };
        pin._dragView = pin._view;
        var cut = new Native.RECT { Left = 150, Top = 100, Right = 600, Bottom = 300 };
        pin.CropToEdges(ref cut);
        check(cut.Left == 150 && cut.Bottom == 300 && Math.Abs(pin._view.X - .1) < 1e-9 && Math.Abs(pin._view.Height - .8) < 1e-9,
            "image pin: cropping an edge cuts the image at the same scale");
        var past = new Native.RECT { Left = 0, Top = 100, Right = 900, Bottom = 350 };
        pin.CropToEdges(ref past);
        check(past.Left == 100 && past.Right == 600 && pin._view == new Rect(0, 0, 1, 1), "image pin: uncropping stops at the whole image");
        var wide = new Native.RECT { Left = 0, Top = 0, Right = 400, Bottom = 50 };
        pin.KeepAspect(ref wide, 2);
        check(wide.Bottom == 200, "image pin: resizing keeps the aspect");
        pin.Close();

        var shown = new ImagePin(null, 400, 200, new Native.RECT { Left = 100, Top = 100, Right = 500, Bottom = 300 }, "shown");
        shown.Show();
        try
        {
            IntPtr Hit(int x, int y) => SendMessage(shown._hwnd, 0x0084, IntPtr.Zero, new IntPtr((y << 16) | (x & 0xFFFF)));
            check(Native.GetWindowRect(shown._hwnd, out var r) && r.Left == 100 && r.Right == 500 && r.Bottom == 300,
                "image pin: opens exactly over the zoomed picture");
            check(Hit(102, 200) == 10 && Hit(498, 298) == 17 && Hit(300, 200) == 1, "image pin: edges size, the middle is client");
            bool Through() => (Native.GetWindowLongPtr(shown._hwnd, Native.GWL_EXSTYLE).ToInt64() & 0x20) != 0;
            shown._clickThrough = true; shown.ApplyClickThrough();
            bool on = Through();
            shown.SetCropMode(true);
            bool altLifts = !Through();
            shown.SetCropMode(false);
            check(on && altLifts && Through() && shown._frame.Visibility == Visibility.Collapsed,
                "image pin: click-through passes clicks; holding Alt lifts it while the crop frame shows");
            shown._clickThrough = false; shown.ApplyClickThrough();
            SendMessage(shown._hwnd, 0x020A, new IntPtr(120 << 16), IntPtr.Zero);
            check(Native.GetWindowRect(shown._hwnd, out var big) && big.Right - big.Left == 440 && big.Bottom - big.Top == 220
                  && big.Left + big.Right == 600 && big.Top + big.Bottom == 400, "image pin: a wheel notch scales it 10 % about its middle");
            SendMessage(shown._hwnd, 0x020A, new IntPtr(-120 << 16), IntPtr.Zero);
            check(Native.GetWindowRect(shown._hwnd, out var back) && back.Right - back.Left == 400 && back.Bottom - back.Top == 200,
                "image pin: the wheel back scales it back");

            // A vertical crop whose window height drifts from the crop must not stretch the picture.
            shown._view = new Rect(0, .25, 1, .5);
            Native.SetWindowPos(shown._hwnd, IntPtr.Zero, 100, 100, 400, 130, Native.SWP_NOACTIVATE | 0x4);
            shown.UpdateLayout();
            check(Math.Abs(shown._image.Width / shown._image.Height - 2) < .01,
                $"image pin: a vertical crop never stretches the picture (picture {shown._image.Width:0}x{shown._image.Height:0})");
        }
        finally { shown.Close(); }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
}
