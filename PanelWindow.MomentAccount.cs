using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

/// <summary>Строка «Аккаунт Moment Player» в общих настройках: кто найден на этом ПК и подключён ли он.</summary>
partial class PanelWindow
{
    bool _loadingMoment;
    /// <summary>Проверки подставляют выдуманный аккаунт: настоящий профиль владельца в них не читается.</summary>
    internal Func<MomentAccount?> MomentSource = MomentAccount.Find;
    internal Func<bool> MomentLinked = () => MomentAccount.Linked;
    internal Func<IReadOnlySet<string>> MomentCollection = MomentAccount.ReadOwnedTimelines;
    (string Path, ImageBrush Brush)? _momentAvatar; // 160 px PNG декодируем один раз, а не при каждом открытии настроек

    /// <summary>Читает профиль плеера заново: аккаунт мог появиться или смениться, пока панель была скрыта.</summary>
    void RefreshMomentAccount()
    {
        RefreshDiscord();
        var account = MomentSource();
        bool linked = account != null && MomentLinked();
        _loadingMoment = true;
        MomentAccountToggle.IsChecked = linked;
        _loadingMoment = false;
        // Выключенный переключатель бледнел бы вместе с подсказкой, а она здесь главное: без аккаунта показываем только её.
        // Профиль, пришедший через Discord, — тоже аккаунт: «не найден» над ним только путал бы.
        MomentAccountToggle.Visibility = account == null ? Visibility.Collapsed : Visibility.Visible;
        MomentAccountMissing.Visibility = account == null && DiscordAccount.Cached() == null ? Visibility.Visible : Visibility.Collapsed;
        if (account == null) return;
        MomentAccountText.Title = account.Nick;
        MomentAccountText.Hint = linked ? UiText.T("Подключён к CopyBuffalo") : UiText.T("Подключить этот аккаунт к CopyBuffalo");
        // Без установленного плеера картинки нет: остаётся первая буква имени на круге.
        MomentAvatarLetter.Text = char.ConvertFromUtf32(char.ConvertToUtf32(account.Nick, 0)).ToUpperInvariant();
        MomentAvatar.Fill = AvatarBrush(account.AvatarFile());
    }

    ImageBrush? AvatarBrush(string? path)
    {
        if (path == null) return null;
        if (_momentAvatar is { } cached && cached.Path == path) return cached.Brush;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // файл плеера не держим открытым: его обновление не должно споткнуться о нас
            image.DecodePixelWidth = 96;                  // 32 px при масштабе до 300%
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            _momentAvatar = (path, brush);
            return brush;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    void MomentAccount_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingMoment) return;
        try { MomentAccount.Linked = MomentAccountToggle.IsChecked == true; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { App.Log(ex); }
        RefreshMomentAccount(); // показываем то, что сохранилось на самом деле
        RefreshPlayerSkins();   // без связи скин из плеера снимается сразу, а не при следующем запуске
    }
}
