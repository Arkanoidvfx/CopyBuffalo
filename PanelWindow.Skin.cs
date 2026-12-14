using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ArkCopyBuffer;

/// <summary>
/// Выбор скина в «Виде»: плитки, одна выбрана. Превью нарисованы кистями самих скинов, поэтому скин видно до того, как надеть.
/// Скины из Moment Player — отдельной сеткой: она есть, если плеер стоит на этом ПК; выбрать плитку можно, когда скин выпал у подключённого аккаунта.
/// Пока скин не открыт, плитка — закрытая оболочка цвета редкости с «?»: ни превью, ни имени, как в коллекции плеера.
/// </summary>
partial class PanelWindow
{
    bool _loadingSkin;
    public event Action<SkinKind>? SkinChanged;
    readonly Dictionary<SkinKind, (RadioButton Tile, ContentControl Preview, Border Lock)> _playerSkinTiles = [];

    internal object? SkinPreviewOf(SkinKind kind) => PlayerSkinTiles()[kind].Preview.Content;

    internal RadioButton SkinTile(SkinKind kind) => kind switch
    {
        SkinKind.None => PlainSkinChoice,
        SkinKind.Obsidian => ObsidianSkinChoice,
        _ => PlayerSkinTiles()[kind].Tile,
    };

    public SkinKind SkinShown
    {
        get => PlainSkinChoice.IsChecked == true ? SkinKind.None : ObsidianSkinChoice.IsChecked == true ? SkinKind.Obsidian
            : _playerSkinTiles.FirstOrDefault(t => t.Value.Tile.IsChecked == true).Key; // ничего не отмечено — значит None
        set
        {
            _loadingSkin = true;
            SkinTile(value).IsChecked = true;
            _loadingSkin = false;
            RefreshSkinNote();
        }
    }

    void Skin_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingSkin || !IsInitialized) return; // IsChecked из разметки срабатывает, пока соседние плитки ещё не созданы
        RefreshSkinNote();
        if (_vfxReady && SkinShown != Skin.Kind) SkinChanged?.Invoke(SkinShown);
    }

    static string Describe(PlayerSkin skin) => skin.Secret
        ? UiText.F($"Секретный скин из Moment Player: {UiText.T(skin.Motif)} во всех окнах, меню и полях. Заменяет тему Windows.")
        : skin.Legendary
        ? UiText.F($"Легендарный скин из Moment Player: {UiText.T(skin.Motif)} во всех окнах, меню и полях. Заменяет тему Windows.")
        : UiText.F($"Эпический скин из Moment Player: {UiText.T(skin.Motif)} во всех окнах, меню и полях. Заменяет тему Windows.");

    void RefreshSkinNote() => SkinNote.Text = SkinShown switch
    {
        SkinKind.None => UiText.T("Светлая или тёмная тема и цвет акцента — как в Windows."),
        SkinKind.Obsidian => UiText.T("Тёмное вулканическое стекло и бирюза во всех окнах, меню и полях. Заменяет тему Windows."),
        var kind => Describe(Skin.Of(kind)!),
    };

    /// <summary>Плитки скинов плеера строятся один раз, при первом показе: у кого плеера нет, их нет вовсе.</summary>
    Dictionary<SkinKind, (RadioButton Tile, ContentControl Preview, Border Lock)> PlayerSkinTiles()
    {
        if (_playerSkinTiles.Count > 0) return _playerSkinTiles;
        var style = (Style)PlayerSkinChoices.FindResource("SkinChoice");
        var icons = (FontFamily)PlayerSkinChoices.FindResource("IconFont");
        foreach (var skin in Skin.Player)
        {
            var preview = new ContentControl { Focusable = false, IsTabStop = false };
            // Редкость — цветами плеера (эпик #7a45d6, легенда #d99a1e, секретный #d6407f): на превью, а не у имени — длинным именам нужна вся ширина.
            var rarity = skin.Secret ? Color.FromRgb(0xD6, 0x40, 0x7F) : skin.Legendary ? Color.FromRgb(0xD9, 0x9A, 0x1E) : Color.FromRgb(0x7A, 0x45, 0xD6);
            // Не открыт: закрытая оболочка цвета редкости — тёмное стекло, в нём «?» и замок; что внутри, не видно. Объяснение — в подсказке и строкой под плитками.
            var locked = new Border
            {
                CornerRadius = new CornerRadius(5), Height = 64, BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, rarity.R, rarity.G, rarity.B)),
                Background = new LinearGradientBrush(Color.FromArgb(0xFF, (byte)(rarity.R / 4), (byte)(rarity.G / 4), (byte)(rarity.B / 4)), Color.FromRgb(0x0C, 0x0C, 0x10), 90),
                Child = new Grid
                {
                    Children =
                    {
                        new TextBlock { Text = "?", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, rarity.R, rarity.G, rarity.B)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) },
                        new TextBlock { Text = "", FontFamily = icons, FontSize = 10, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(6, 6, 0, 0) },
                    },
                },
            };
            var badge = new Border
            {
                CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 5, 5),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(rarity),
                Child = new TextBlock
                {
                    Text = skin.Secret ? UiText.T("СЕКРЕТ") : skin.Legendary ? UiText.T("ЛЕГЕНДА") : UiText.T("ЭПИК"), FontSize = 9, FontWeight = FontWeights.SemiBold, // «LEGENDARY» не должен наезжать на акцент превью
                    Foreground = skin.Legendary && !skin.Secret ? new SolidColorBrush(Color.FromRgb(0x2A, 0x16, 0x00)) : Brushes.White, // белый на золоте не читается
                },
            };
            var tile = new RadioButton
            {
                GroupName = "Skin", Style = style,
                Content = new StackPanel { Children = { new Grid { Children = { preview, locked, badge } }, new TextBlock { Margin = new Thickness(3, 8, 3, 0), TextTrimming = TextTrimming.CharacterEllipsis } } },
            };
            tile.Checked += Skin_Checked;
            PlayerSkinChoices.Children.Add(tile);
            _playerSkinTiles[skin.Kind] = (tile, preview, locked);
        }
        return _playerSkinTiles;
    }

    /// <summary>Без плеера сетки скинов из него нет: ей нечего обещать. Иначе строка под сеткой говорит, чего не хватает.</summary>
    void RefreshPlayerSkins()
    {
        var account = MomentSource();
        var discord = DiscordAccount.Cached(); // профиль через Discord открывает скины и без плеера на этом ПК
        bool local = account != null && MomentLinked(), linked = local || discord != null, anyLocked = false;
        PlayerSkinSection.Visibility = account != null || discord != null ? Visibility.Visible : Visibility.Collapsed;
        if (account == null && discord == null && _playerSkinTiles.Count == 0) return;
        IReadOnlySet<string>? ownedSkins = !linked ? null : !local ? discord!.Owned
            : discord == null ? MomentCollection() : MomentCollection().Union(discord.Owned).ToHashSet();
        string connect = UiText.T("Подключите аккаунт Moment Player в общих настройках: скины, которые выпали вам там, появятся здесь.");
        foreach (var skin in Skin.Player)
        {
            var (tile, preview, locked) = PlayerSkinTiles()[skin.Kind];
            bool owned = ownedSkins?.Contains(skin.Source) == true;
            anyLocked |= !owned;
            tile.IsEnabled = owned;
            locked.Visibility = owned ? Visibility.Collapsed : Visibility.Visible;
            if (!owned) preview.Content = null; // закрытый скин не узнать и по превью
            string name = owned ? UiText.T(skin.Name) : "? ? ?";
            ((TextBlock)((StackPanel)tile.Content).Children[1]).Text = name;
            AutomationProperties.SetName(tile, owned ? name : UiText.T("Закрытый скин"));
            string? why = owned ? null : !linked ? connect : skin.Secret
                ? UiText.T("Секретный скин из Moment Player. Когда получите его там, он откроется и здесь.")
                : skin.Legendary
                ? UiText.T("Легендарный скин из Moment Player. Когда он выпадет там из лутбокса, появится и здесь.")
                : UiText.T("Эпический скин из Moment Player. Когда он выпадет там из лутбокса, появится и здесь.");
            tile.ToolTip = why;
            AutomationProperties.SetHelpText(tile, why ?? Describe(skin));
            if (owned || tile.IsChecked != true) continue;
            // Связь с аккаунтом сняли при надетом скине: возвращаем тему Windows.
            SkinShown = SkinKind.None;
            if (_vfxReady && Skin.Kind == skin.Kind) SkinChanged?.Invoke(SkinKind.None);
        }
        string? note = account == null && discord == null ? null : !linked ? connect
            : anyLocked ? UiText.T("Скины с замком ещё не выпали вам в Moment Player. Когда выпадут там из лутбокса, появятся и здесь.") : null;
        PlayerSkinLocked.Text = note ?? "";
        PlayerSkinLocked.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
        PlayerSkinConnect.Visibility = account != null && !linked ? Visibility.Visible : Visibility.Collapsed;
    }

    void PlayerSkinConnect_Click(object sender, RoutedEventArgs e)
    {
        ShowSettingsPage(0);
        GeneralSettingsView.UpdateLayout();
        MomentAccountToggle.BringIntoView();
        MomentAccountToggle.Focus();
    }

    /// <summary>
    /// Превью строятся при открытии «Вида» и при смене темы: плитка «Тема Windows» показывает текущую тему.
    /// Превью скинов плеера не зависят от темы — строятся один раз, когда сетка впервые видна.
    /// </summary>
    void RefreshSkinChoices()
    {
        RefreshSkinNote();
        PlainSkinPreview.Content = SkinPreview(Skin.Look(SkinKind.None));
        ObsidianSkinPreview.Content = SkinPreview(Skin.Look(SkinKind.Obsidian));
        if (PlayerSkinSection.Visibility != Visibility.Visible) return;
        foreach (var (kind, (tile, preview, _)) in PlayerSkinTiles())
        {
            if (!tile.IsEnabled || preview.Content != null || !_warming.Add(kind)) continue;
            // Кромка скина печётся 50–700 мс: вся коллекция в UI-потоке замораживала «Вид» на секунды. Пока печётся — плитка цвета скина того же размера.
            var top = Skin.Of(kind)!.Colors.Top;
            preview.Content = new Border { Height = 64, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb((byte)(top >> 16), (byte)(top >> 8), (byte)top)), Tag = Warming };
            _ = WarmPreviewAsync(kind);
        }
    }

    static readonly object Warming = new();
    readonly HashSet<SkinKind> _warming = [];
    internal bool SkinPreviewsWarm => _warming.Count == 0;

    async Task WarmPreviewAsync(SkinKind kind)
    {
        try { await Task.Run(() => Skin.Bake(kind)); }
        catch (Exception ex) { App.Log(ex); } // не запеклось — Look испечёт сам, как раньше
        finally { _warming.Remove(kind); }
        var (tile, preview, _) = PlayerSkinTiles()[kind];
        if (tile.IsEnabled && (preview.Content == null || preview.Content is Border { Tag: var tag } && tag == Warming)) preview.Content = SkinPreview(Skin.Look(kind));
    }

    LiveState _live;
    TranslateTransform? _liveShift; // прошлый сдвиг: его петли останавливаем сами, иначе они крутятся до сборки мусора
    readonly record struct LiveState(Brush? Theme, double Opacity, bool Moving);

    /// <summary>
    /// Живая кромка легендарных и секретных скинов: слой SkinLive плывёт целыми плитками (петля без шва) и дышит, пока панель видна и анимация включена.
    /// 12 кадров/с: панель — многослойное окно, каждый кадр перерисовывает её целиком, а сдвиг здесь — пара пикселей в секунду.
    /// </summary>
    void RefreshLiveEdge()
    {
        var theme = TryFindResource("SkinLive") as Brush;
        var motion = Skin.LiveOf(Skin.Kind);
        double opacity = 1 - BackgroundTransparencySlider.Value / 100;
        var state = new LiveState(theme, opacity, motion != null && theme is ImageBrush && IsVisible && Motion.Enabled);
        if (state == _live || theme == null) return;
        _live = state;
        var brush = theme.Clone();
        brush.Opacity = opacity;
        SkinLiveLayer.BeginAnimation(OpacityProperty, null);
        _liveShift?.BeginAnimation(TranslateTransform.XProperty, null);
        _liveShift?.BeginAnimation(TranslateTransform.YProperty, null);
        _liveShift = null;
        if (state.Moving)
        {
            static T Loop<T>(T animation) where T : Timeline { animation.RepeatBehavior = RepeatBehavior.Forever; Timeline.SetDesiredFrameRate(animation, 12); return animation; }
            var shift = _liveShift = new TranslateTransform();
            brush.Transform = shift;
            var lap = TimeSpan.FromSeconds(motion!.Seconds);
            if (motion.TilesX != 0) shift.BeginAnimation(TranslateTransform.XProperty, Loop(new DoubleAnimation(0, motion.TilesX * Skin.EdgeSize, lap)));
            if (motion.TilesY != 0) shift.BeginAnimation(TranslateTransform.YProperty, Loop(new DoubleAnimation(0, motion.TilesY * Skin.EdgeSize, lap)));
            if (motion.Breath > 0)
                SkinLiveLayer.BeginAnimation(OpacityProperty, Loop(new DoubleAnimation(1, 0.4, TimeSpan.FromSeconds(motion.Breath / 2))
                    { AutoReverse = true, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }));
        }
        Resources["PanelLive"] = brush;
    }

    /// <summary>Панель в миниатюре: поверхность скина, его материал (сколы Обсидиана, грани льда), две записи и акцент.</summary>
    static FrameworkElement SkinPreview(ResourceDictionary look)
    {
        Brush Get(string name) => (Brush)look[name];
        var corner = new CornerRadius(5);
        var preview = new Grid { Height = 64 };
        preview.Children.Add(new Border { CornerRadius = corner, Background = Get("WindowSurface") });
        if (look["SkinTexture"] is ImageBrush texture)
        {
            preview.Children.Add(new Border { CornerRadius = corner, Background = texture, OpacityMask = Get("SkinEdge") });
            preview.Children.Add(new Border { CornerRadius = corner, Background = Get("SkinSheen") });
        }
        preview.Children.Add(new Border { CornerRadius = corner, BorderBrush = Get("WindowStroke"), BorderThickness = new Thickness(1) });
        var list = new StackPanel { Margin = new Thickness(9, 10, 34, 0) }; // справа место под галочку выбранной плитки
        foreach (double line in new[] { 0.8, 0.5 })
            list.Children.Add(new Border
            {
                Height = 13, Margin = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(3),
                Background = Get("CardFill"), BorderBrush = Get("CardStroke"), BorderThickness = new Thickness(1),
                Child = new Border { Height = 3, Width = 64 * line, CornerRadius = new CornerRadius(1.5), Background = Get("TextPrimary"), Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 0, 0, 0) },
            });
        list.Children.Add(new Border { Height = 4, Width = 22, CornerRadius = new CornerRadius(2), Background = Get("Accent"), HorizontalAlignment = HorizontalAlignment.Left });
        preview.Children.Add(list);
        return preview;
    }
}
