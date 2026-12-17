using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using QRCoder;

namespace ArkCopyBuffer;

/// <summary>Страница «Телефон»: приём текста с телефона, QR-код и данные сопряжения.</summary>
partial class PanelWindow
{
    PhoneListener? _phone;
    bool _loadingPhone, _showDownload;
    public PhoneListener? Phone { get => _phone; set { _phone = value; RefreshPhone(); } }

    void RefreshPhone()
    {
        if (_phone == null) return;
        _loadingPhone = true;
        PhoneToggle.IsChecked = _phone.Enabled;
        PhoneClipboardToggle.IsChecked = _phone.SetsClipboard;
        _loadingPhone = false;
        var host = PhoneListener.LanAddress();
        PhoneHost.Text = host ?? "—";
        PhonePort.Text = PhoneListener.Port.ToString();
        PhoneToken.Text = "";
        PhoneDetails.Visibility = Visibility.Collapsed;
        PhoneStatus.Text = _phone.Error != null ? UiText.F($"Порт {PhoneListener.Port} занят: {_phone.Error}")
            : host == null ? UiText.T("Сеть не найдена: подключите ПК к локальной сети.")
            : _phone.Enabled ? UiText.F($"Приём включён · порт {PhoneListener.Port}") : UiText.T("Приём выключен");
        bool ready = host != null && _phone.Enabled && _phone.Error == null;
        bool pairing = ready && !_showDownload;
        var install = UiText.T("Установить на Android");
        var pair = UiText.T("Код сопряжения");
        PhoneHeading.Text = pairing ? pair : install;
        PhoneGuide.Text = pairing ? UiText.T("Подключите оба устройства к одной сети. В CopyBuffalo Phone нажмите «Сканировать код» и наведите камеру на этот QR-код. Никому его не показывайте.")
            : UiText.T("Наведите камеру телефона на код. Откройте CopyBuffaloPhone.apk с GitHub и нажмите «Установить».") + " " +
              (ready ? UiText.T("После установки вернитесь к коду сопряжения.") : !_phone.Enabled ? UiText.T("Затем включите приём выше.") : "");
        PhoneQr.Source = QrImage(pairing ? _phone.Pairing(host!) : AppUpdater.PhoneDownload);
        PhoneMode.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        PhoneMode.Content = pairing ? install : pair;
        PhoneManual.Visibility = pairing ? Visibility.Visible : Visibility.Collapsed;
        PhoneCopyButton.IsEnabled = pairing;
    }

    void PhoneMode_Click(object sender, RoutedEventArgs e)
    {
        _showDownload = !_showDownload;
        RefreshPhone();
    }

    void PhoneManual_Click(object sender, RoutedEventArgs e)
    {
        bool reveal = PhoneDetails.Visibility != Visibility.Visible && PhoneCopyButton.IsEnabled;
        PhoneToken.Text = reveal ? _phone!.PairingCode : "";
        PhoneDetails.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
        if (reveal) PhoneSettingsView.ScrollToEnd();
    }

    internal static BitmapSource QrImage(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(6);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    void Phone_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingPhone || _phone == null) return;
        _phone.SetsClipboard = PhoneClipboardToggle.IsChecked == true;
        if (sender == PhoneToggle) _showDownload = false;
        _phone.Enabled = PhoneToggle.IsChecked == true;
        RefreshPhone();
    }

    void PhoneRegenerate_Click(object sender, RoutedEventArgs e) { _phone?.Regenerate(); RefreshPhone(); }

    /// <summary>Данные сопряжения в буфер — для ручного ввода на телефоне; в историю не попадают.</summary>
    void PhoneCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_phone == null || PhoneListener.LanAddress() is not { } host) return;
        Paster.CopyText(_phone.Pairing(host), excludeFromHistory: true, sensitive: true);
        ShowInfo(InfoKind.Success, UiText.T("Скопировано"), "");
    }
}
