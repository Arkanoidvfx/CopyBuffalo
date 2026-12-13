using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ArkCopyBuffer;

partial class PanelWindow
{
    sealed class SiteCapture(Uri address)
    {
        internal Uri Address { get; } = address;
        internal CancellationTokenSource Cancel { get; } = new();
        internal TaskCompletionSource Navigate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal BitmapSource? Frame { get; set; }
        internal bool Finished { get; set; }
    }

    readonly DispatcherTimer _siteUnload = new() { Interval = TimeSpan.FromSeconds(3) };
    SiteCapture? _siteCapture;
    bool _siteVisible;

    void PrepareSitePeek(Uri address)
    {
        _siteUnload.Stop();
        if (_siteCapture?.Address.AbsoluteUri == address.AbsoluteUri) return;
        UnloadSitePeek();
        _siteCapture = new SiteCapture(address);
        _ = CaptureSitePeekAsync(_siteCapture);
    }

    async Task CaptureSitePeekAsync(SiteCapture capture)
    {
        var token = capture.Cancel.Token;
        try
        {
            // Skip rows crossed in passing. Only local startup overlaps the configured hover delay.
            await Task.Delay(100, token);
            var final = await WebsitePreview.CaptureAsync(capture.Address, token, frame =>
            {
                capture.Frame = frame;
                RenderSitePeek(capture);
            }, capture.Navigate.Task);
            capture.Frame = final ?? capture.Frame;
            capture.Finished = true;
            RenderSitePeek(capture);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void ShowSitePeek(Uri address)
    {
        PrepareSitePeek(address);
        var capture = _siteCapture!;
        _siteVisible = true;
        PeekSiteViewport.Width = Math.Min(TextPeekWidth - 34, 340 * WebsitePreview.AspectRatio);
        PeekSiteViewport.Height = PeekSiteViewport.Width / WebsitePreview.AspectRatio;
        PeekSiteViewport.Visibility = Visibility.Visible;
        AutomationProperties.SetName(PeekSiteImage, PeekTitle.Text);
        capture.Navigate.TrySetResult();
        RenderSitePeek(capture);
    }

    void RenderSitePeek(SiteCapture capture)
    {
        if (!_siteVisible || !ReferenceEquals(_siteCapture, capture) || !TextPeek.IsOpen ||
            _peekHover?.IsMouseOver != true || HoverPreviewBlocked) return;

        PeekMeta.Text = !capture.Finished ? UiText.T("Загрузка страницы…")
            : capture.Frame == null ? UiText.Get("SD1A7FFD7C5B0ACE0") : "";
        PeekSiteProgress.IsIndeterminate = Motion.Enabled && !capture.Finished;
        PeekSiteProgress.Visibility = capture.Finished ? Visibility.Collapsed : Visibility.Visible;
        if (capture.Frame is { } image)
        {
            bool first = PeekSiteImage.Source == null;
            PeekSiteImage.Source = image;
            if (first) Motion.To(PeekSiteImage, OpacityProperty, 1, Motion.Normal, from: 0);
        }
        else if (capture.Finished) PeekSiteViewport.Visibility = Visibility.Collapsed;
    }

    void CancelSitePeek()
    {
        _siteVisible = false;
        PeekSiteProgress.IsIndeterminate = false;
        if (_siteCapture == null) return;
        if (!_siteCapture.Navigate.Task.IsCompleted) UnloadSitePeek();
        else if (!_siteUnload.IsEnabled) _siteUnload.Start();
    }

    void UnloadSitePeek()
    {
        _siteUnload.Stop();
        var capture = _siteCapture;
        _siteCapture = null;
        _siteVisible = false;
        capture?.Cancel.Cancel();
        capture?.Cancel.Dispose();
        ClearSitePeek();
    }

    void ClearSitePeek()
    {
        PeekSiteImage.Source = null;
        PeekSiteProgress.IsIndeterminate = false;
        PeekSiteViewport.Visibility = Visibility.Collapsed;
    }
}
