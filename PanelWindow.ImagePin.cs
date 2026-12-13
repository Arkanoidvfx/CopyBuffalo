using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ArkCopyBuffer;

partial class PanelWindow
{
    (ClipItem Item, Native.RECT Bounds, ImageSource? Preview, Native.POINT Grab)? _pinFrom;

    /// <summary>A press on an image whose hover zoom is open: a drag from here pins the zoomed picture
    /// to the screen instead of starting the row drag. Remembers where the zoom shows the picture.</summary>
    void ArmImagePin(ClipItem item)
    {
        _pinFrom = null;
        ImagePin.Trace?.Invoke($"arm: tip open={_zoomTip?.IsOpen} target over={_zoomTarget?.IsMouseOver} same item={_zoomTarget?.DataContext == item}");
        if (!item.IsImage || item.ImageWidth <= 0 || item.ImageHeight <= 0
            || _zoomTip is not { IsOpen: true, Content: Image preview } || _zoomTarget is not { IsMouseOver: true } target
            || target.DataContext != item) return;
        // The zoom image is Stretch=Uniform in a fixed box: the picture is the centered part that keeps its aspect.
        double aspect = (double)item.ImageWidth / item.ImageHeight, w = preview.Width, h = preview.Height;
        double dw = Math.Min(w, h * aspect), dh = dw / aspect;
        var topLeft = preview.PointToScreen(new Point((w - dw) / 2, (h - dh) / 2));
        var bottomRight = preview.PointToScreen(new Point((w + dw) / 2, (h + dh) / 2));
        _pinFrom = (item, new Native.RECT
        {
            Left = (int)Math.Round(topLeft.X), Top = (int)Math.Round(topLeft.Y),
            Right = (int)Math.Round(bottomRight.X), Bottom = (int)Math.Round(bottomRight.Y)
        }, preview.Source, Native.GetCursorPos(out var grab) ? grab : default);
    }

    /// <summary>Turns the armed drag into a pinned picture that follows the cursor until the button is released.</summary>
    bool PinDraggedImage()
    {
        if (_pinFrom is not { } from) return false;
        _pinFrom = null;
        // The move loop below pumps messages and WPF sends the list synthetic mouse moves: with the row drag
        // still armed they would start an OLE drag inside the move loop, which then never ends.
        _dragStart = null;
        _dragItem = null;
        _suppressClick = true;
        CancelZoom();
        StopGif();
        // The drag threshold has already moved the cursor: shift the pin so the grabbed point stays under it.
        var bounds = from.Bounds;
        if (Native.GetCursorPos(out var now))
        {
            int dx = now.X - from.Grab.X, dy = now.Y - from.Grab.Y;
            (bounds.Left, bounds.Right, bounds.Top, bounds.Bottom) = (bounds.Left + dx, bounds.Right + dx, bounds.Top + dy, bounds.Bottom + dy);
        }
        var pin = new ImagePin(from.Preview, from.Item.ImageWidth, from.Item.ImageHeight, bounds, from.Item.Preview);
        ImagePin.Trace?.Invoke($"pin at {bounds.Left},{bounds.Top} {bounds.Right - bounds.Left}x{bounds.Bottom - bounds.Top}");
        pin.Show();
        ImagePin.Trace?.Invoke("pin shown");
        ShowFullPin(pin, from.Item);
        Mouse.Capture(null);
        pin.FollowCursor();
        // The move loop held the mouse: WPF still thinks it is over the thumbnail and would skip the next MouseEnter.
        Mouse.Synchronize();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => _suppressClick = false);
        return true;
    }

    // For ImagePinChecks.
    internal bool ZoomOpen => _zoomTip?.IsOpen == true;
    internal IntPtr ZoomHandle => _zoomTip?.Content is Visual v && PresentationSource.FromVisual(v) is System.Windows.Interop.HwndSource s ? s.Handle : IntPtr.Zero;
    internal bool RowDragging => _dragging;
    internal Native.RECT? ZoomPictureBounds(ClipItem item) { ArmImagePin(item); var bounds = _pinFrom?.Bounds; _pinFrom = null; return bounds; }

    static async void ShowFullPin(ImagePin pin, ClipItem item)
    {
        try
        {
            // shortcut: decodes at most 8192 px a side; a pin cropped deep into a larger capture shows it softer. Raise if that matters.
            if (await LoadPreviewImage(item, new Size(8192, 8192)) is { } full && pin.IsVisible) pin.Source = full;
        }
        catch (Exception ex) { App.Trace($"Image pin: {ex.Message}"); }
    }
}
