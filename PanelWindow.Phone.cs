using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using QRCoder;

namespace ArkCopyBuffer;

/// <summary>Страница «Телефон»: приём текста с телефона, QR-код и данные сопряжения.</summary>
partial class PanelWindow
{
    PhoneListener? _phone;
    bool _loadingPhone;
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
        PhoneToken.Text = _phone.PairingCode;
        PhoneStatus.Text = _phone.Error != null ? UiText.F($"Порт {PhoneListener.Port} занят: {_phone.Error}")
            : host == null ? UiText.T("Сеть не найдена: подключите ПК к локальной сети.")
            : _phone.Enabled ? UiText.F($"Приём включён · порт {PhoneListener.Port}") : UiText.T("Приём выключен");
        // QR только при включённом приёме: иначе телефон сканирует код, а порт закрыт — «PC not reachable».
        bool ready = host != null && _phone.Enabled && _phone.Error == null;
        PhoneQr.Source = ready ? QrImage(_phone.Pairing(host!)) : null;
        PhoneCopyButton.IsEnabled = ready;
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
