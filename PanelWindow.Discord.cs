using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;

namespace ArkCopyBuffer;

/// <summary>
/// Строка «Discord» под аккаунтом Moment Player: вход тем же профилем с сервера плеера (DiscordAccount), поэтому скины открыты и без плеера на этом ПК.
/// Панель прячется, как только браузер забирает фокус, — код со страницы входа сразу кладём в буфер, без записи в историю.
/// </summary>
partial class PanelWindow
{
    /// <summary>Проверки подставляют свой браузер и свой буфер: настоящие не трогаются.</summary>
    internal Action<Uri> OpenDiscordPage = page => Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    internal Action<string> CopyDiscordCode = code => Paster.CopyText(code, excludeFromHistory: true);

    DiscordAccount.Login? _discordLogin;
    bool _discordStarting;
    CancellationTokenSource? _discordWork; // вход или обновление профиля: новое действие отменяет прежнее
    DateTime _discordFetchedAt;            // последняя попытка обновить профиль в этом запуске
    (string Text, DateTime At)? _discordNote; // всегда о том, что не вышло
    static readonly TimeSpan DiscordRefreshEvery = TimeSpan.FromMinutes(2), DiscordNoteFor = TimeSpan.FromMinutes(10);

    /// <summary>Рисует строку по текущему состоянию: вход идёт, вошли или нет. Сообщение под ней живёт до следующего действия, но не дольше десяти минут.</summary>
    void RefreshDiscord()
    {
        var login = _discordLogin;
        var profile = login == null && !_discordStarting ? DiscordAccount.Cached() : null;
        DiscordAvatarBox.Visibility = profile != null ? Visibility.Visible : Visibility.Collapsed;
        DiscordCode.Visibility = login != null ? Visibility.Visible : Visibility.Collapsed;
        DiscordCancelButton.Visibility = login != null ? Visibility.Visible : Visibility.Collapsed;
        DiscordButton.Visibility = _discordStarting ? Visibility.Collapsed : Visibility.Visible;
        if (_discordStarting)
        {
            DiscordText.Title = "Discord";
            DiscordText.Hint = UiText.T("Открываю браузер…");
        }
        else if (login != null)
        {
            DiscordText.Title = UiText.T("Жду подтверждения в браузере…");
            DiscordText.Hint = UiText.T("Если страница спросит код, вставьте его: он уже в буфере обмена.");
            DiscordCode.Text = $"{login.Code[..3]} {login.Code[3..]}";
            DiscordButton.Content = UiText.T("Открыть страницу ещё раз");
        }
        else if (profile != null)
        {
            DiscordText.Title = profile.Account.Nick;
            DiscordText.Hint = UiText.T("Вход через Discord: скины из Moment Player открыты и без плеера на этом компьютере.");
            DiscordAvatarLetter.Text = profile.Account.Nick.EnumerateRunes().First().ToString().ToUpperInvariant();
            DiscordAvatar.Fill = AvatarBrush(profile.Account.AvatarFile());
            DiscordButton.Content = UiText.T("Выйти");
        }
        else
        {
            DiscordText.Title = "Discord";
            DiscordText.Hint = UiText.T("Войдите через Discord, и скины из Moment Player будут здесь даже без плеера на этом компьютере.");
            DiscordButton.Content = UiText.T("Войти через Discord");
        }
        string? note = _discordNote is { } n && DateTime.UtcNow - n.At < DiscordNoteFor ? n.Text : null;
        DiscordNote.Text = note ?? "";
        DiscordNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void DiscordNoteSet(string text) => _discordNote = (text, DateTime.UtcNow);

    /// <summary>Профиль с сервера пришёл, сменился или вход кончился: аккаунт, скины и превью новых скинов — заново.</summary>
    void DiscordChanged()
    {
        RefreshMomentAccount();
        RefreshPlayerSkins();
        if (LookSettingsView.Visibility == Visibility.Visible) RefreshSkinChoices();
    }

    async void DiscordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_discordLogin is { } waiting) { ShowDiscordPage(waiting.Page); return; }
        if (DiscordAccount.Cached() != null) { await SignOutDiscord(); return; }

        _discordWork?.Cancel();
        var work = _discordWork = new CancellationTokenSource();
        _discordNote = null;
        _discordStarting = true;
        RefreshDiscord();
        DiscordAccount.Login? login = null;
        try { login = await DiscordAccount.StartAsync(work.Token); }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { DiscordNoteSet(UiText.T("Нет связи с сервером. Попробуйте ещё раз.")); }
        catch (DiscordAccount.ServerError ex) { App.Log(ex); DiscordNoteSet(UiText.T("Вход через Discord сейчас недоступен. Попробуйте позже.")); }
        _discordStarting = false;
        if (login == null || work.IsCancellationRequested) { RefreshDiscord(); return; }

        _discordLogin = login;
        try { CopyDiscordCode(login.Code); }
        catch (System.Runtime.InteropServices.ExternalException ex) { App.Log(ex); } // буфер занят: код всё равно на экране
        RefreshDiscord();
        ShowDiscordPage(login.Page);
        await PollDiscord(login, work.Token);
    }

    void ShowDiscordPage(Uri page)
    {
        try { OpenDiscordPage(page); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            App.Log(ex);
            DiscordNoteSet(UiText.T("Не удалось открыть браузер."));
            RefreshDiscord();
        }
    }

    /// <summary>Опрос, пока пользователь в браузере. Обрыв связи и 5xx не прерывают вход: до конца его десяти минут ждём дальше.</summary>
    async Task PollDiscord(DiscordAccount.Login login, CancellationToken cancel)
    {
        while (DateTime.UtcNow < login.Until)
        {
            try { await Task.Delay(DiscordAccount.PollEvery, cancel); }
            catch (OperationCanceledException) { return; }
            if (cancel.IsCancellationRequested) return; // отменили, пока продолжение ждало UI-поток
            DiscordAccount.Outcome outcome;
            try { (outcome, _) = await DiscordAccount.FinishAsync(login, cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException || ex is DiscordAccount.ServerError { Transient: true }) { continue; }
            catch (DiscordAccount.ServerError ex) { App.Log(ex); EndDiscordLogin(UiText.T("Вход через Discord сейчас недоступен. Попробуйте позже.")); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                App.Log(ex);
                EndDiscordLogin(UiText.T("Не удалось сохранить вход на диск. Попробуйте ещё раз."));
                return;
            }
            if (cancel.IsCancellationRequested) { DiscordChanged(); return; } // ответ пришёл после «Отмены»: строка — по тому, что уже на диске, новый вход не трогаем
            switch (outcome)
            {
                case DiscordAccount.Outcome.Pending: continue;
                case DiscordAccount.Outcome.Linked: _discordFetchedAt = DateTime.UtcNow; EndDiscordLogin(null); return;
                case DiscordAccount.Outcome.NoProfile: EndDiscordLogin(UiText.T("У этого аккаунта Discord нет профиля Moment Player. Сначала подключите Discord в плеере.")); return;
                default: EndDiscordLogin(UiText.T("Время входа вышло. Начните заново.")); return;
            }
        }
        if (!cancel.IsCancellationRequested) EndDiscordLogin(UiText.T("Время входа вышло. Начните заново."));
    }

    void EndDiscordLogin(string? note)
    {
        _discordLogin = null;
        if (note != null) DiscordNoteSet(note);
        DiscordChanged();
    }

    void DiscordCancel_Click(object sender, RoutedEventArgs e)
    {
        _discordWork?.Cancel();
        _discordLogin = null;
        _discordNote = null;
        RefreshDiscord();
    }

    async Task SignOutDiscord()
    {
        _discordWork?.Cancel(); // обновление профиля в пути не должно вернуть сессию
        _discordNote = null;
        var leaving = DiscordAccount.SignOutAsync(); // здесь сессия стёрта сразу, сервер узнает, когда ответит
        DiscordChanged();
        await leaving;
    }

    /// <summary>
    /// Скин мог выпасть в плеере или Discord там отключили: профиль с сервера заново, когда открыты «Общие» или «Вид»,
    /// не чаще раза в две минуты. Без сети остаётся последний профиль.
    /// </summary>
    async void RefreshDiscordProfile()
    {
        if (_discordLogin != null || _discordStarting || DateTime.UtcNow - _discordFetchedAt < DiscordRefreshEvery || DiscordAccount.Cached() == null) return;
        _discordWork?.Cancel();
        var work = _discordWork = new CancellationTokenSource();
        _discordFetchedAt = DateTime.UtcNow; // и при неудаче: страница, открытая без сети, не стучится на сервер каждый раз
        DiscordProfile? profile;
        try { profile = await DiscordAccount.RefreshAsync(work.Token); }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return; }
        catch (Exception ex) when (ex is DiscordAccount.ServerError or IOException or UnauthorizedAccessException or CryptographicException) { App.Log(ex); return; }
        if (work.IsCancellationRequested) return;
        if (profile == null) DiscordNoteSet(UiText.T("Вход через Discord закончился. Войдите снова."));
        DiscordChanged();
    }
}
