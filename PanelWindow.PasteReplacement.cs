using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ArkCopyBuffer;

/// <summary>
/// Вкладка «Автозамена»: профиль — поле «что заменить» и от него ветки «где вставляют → на что»: первая — все остальные
/// приложения, дальше свои замены отдельных программ. Карточки строятся кодом и пересобираются только при добавлении
/// и удалении; ввод меняет профиль на месте.
/// </summary>
partial class PanelWindow
{
    ReplacementProfile[] _profiles = [];
    internal readonly List<(TextBox From, TextBox To)> ReplacementBoxes = [];
    internal event Action<PasteReplacement>? PasteReplacementChanged;

    internal PasteReplacement PasteReplacementRule
    {
        get => new(_profiles);
        set
        {
            _profiles = PasteReplacement.Valid(value.Profiles) ? value.Profiles : [];
            RenderReplacementProfiles();
        }
    }

    // Массив копируется: снимок, отданный приложению, не меняется под ним.
    void UpdateProfile(int i, Func<ReplacementProfile, ReplacementProfile> change, bool render = false, (int Profile, int App)? focus = null)
    {
        var next = _profiles.ToArray();
        next[i] = change(next[i]);
        SetProfiles(next, render, focus);
    }

    void SetProfiles(ReplacementProfile[] profiles, bool render, (int Profile, int App)? focus = null)
    {
        _profiles = profiles;
        if (render) RenderReplacementProfiles(focus);
        PasteReplacementChanged?.Invoke(PasteReplacementRule);
    }

    void AddReplacementProfile_Click(object sender, RoutedEventArgs e) =>
        SetProfiles([.. _profiles, new ReplacementProfile()], true, (_profiles.Length, -1));

    /// <param name="focus">App: -1 — поле «что заменить», -2 — кнопка «добавить приложение», иначе поле приложения.</param>
    void RenderReplacementProfiles((int Profile, int App)? focus = null)
    {
        ReplacementProfiles.Children.Clear();
        ReplacementBoxes.Clear();
        ReplacementEmpty.Visibility = _profiles.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddReplacementProfileButton.IsEnabled = _profiles.Length < PasteReplacement.MaxProfiles;
        UIElement? focused = null;
        for (int i = 0; i < _profiles.Length; i++)
            ReplacementProfiles.Children.Add(ProfileCard(i, focus is { } f && f.Profile == i ? f.App : null, ref focused));
        if (focus != null) Dispatcher.BeginInvoke(() => (focused ?? AddReplacementProfileButton).Focus());
    }

    Border ProfileCard(int i, int? focusApp, ref UIElement? focused)
    {
        var profile = _profiles[i];
        string title = UiText.F($"Профиль {i + 1}");

        var header = ProfileColumns();
        var toggle = new ToggleButton
        {
            Style = (Style)ReplacementProfiles.FindResource("SettingToggle"), IsChecked = profile.Enabled, Margin = new Thickness(0),
            Content = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold },
        };
        AutomationProperties.SetName(toggle, title);
        Place(header, toggle, 0, 0, 4);
        var delete = IconButton("", UiText.T("Удалить профиль"));
        delete.Click += (_, _) => SetProfiles([.. _profiles.Where((_, k) => k != i)], true, (i - 1, -2));
        Place(header, delete, 0, 4);

        var body = ProfileColumns();
        body.IsEnabled = profile.Enabled;
        body.Opacity = profile.Enabled ? 1 : 0.45; // как у выключенных настроек
        body.IsEnabledChanged += (_, _) => body.Opacity = body.IsEnabled ? 1 : 0.45;
        toggle.Click += (_, _) => { body.IsEnabled = toggle.IsChecked == true; UpdateProfile(i, p => p with { Enabled = body.IsEnabled }); };

        // Источник во всю ширину, от него вниз ветки.
        Place(body, Caption(UiText.T("Что заменить")), 0, 0, 4);
        var from = Field(profile.From, UiText.T("Что заменить"), text => UpdateProfile(i, p => p with { From = text }));
        Place(body, from, 1, 0, 4);
        if (focusApp == -1) focused = from;

        Place(body, Branch(BranchKind.Pass), 2, 0);
        Place(body, Caption(UiText.T("Приложение или окно"), top: 8), 2, 1);
        Place(body, Caption(UiText.T("На что заменить"), top: 8), 2, 3);

        var to = Field(profile.To, UiText.T("На что заменить"), text => UpdateProfile(i, p => p with { To = text }));
        Place(body, Branch(BranchKind.Middle), 3, 0);
        Place(body, Everywhere(), 3, 1);
        Place(body, Arrow(), 3, 2);
        Place(body, to, 3, 3);
        ReplacementBoxes.Add((from, to));

        int row = 4;
        var appBoxes = new List<TextBox>();
        for (int j = 0; j < profile.Apps.Length; j++)
        {
            int app = j;
            var name = Field(profile.Apps[j].App, UiText.T("Приложение или окно"),
                text => UpdateProfile(i, p => p with { Apps = p.Apps.Select((a, k) => k == app ? a with { App = text } : a).ToArray() }));
            var replacement = Field(profile.Apps[j].To, UiText.T("Замена"),
                text => UpdateProfile(i, p => p with { Apps = p.Apps.Select((a, k) => k == app ? a with { To = text } : a).ToArray() }));
            var remove = IconButton("", UiText.T("Убрать приложение"));
            remove.Click += (_, _) => UpdateProfile(i, p => p with { Apps = p.Apps.Where((_, k) => k != app).ToArray() }, true, (i, -2));
            Place(body, Branch(BranchKind.Middle), row, 0);
            Place(body, AppPicker(name), row, 1);
            Place(body, Arrow(), row, 2);
            Place(body, replacement, row, 3);
            Place(body, remove, row++, 4);
            appBoxes.Add(name);
            if (focusApp == j) focused = name;
        }

        string addText = UiText.T("Добавить приложение");
        var add = new Button
        {
            Style = (Style)ReplacementProfiles.FindResource("SubtleIconButton"), Focusable = true, Width = double.NaN, Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2), IsEnabled = profile.Apps.Length < PasteReplacement.MaxApps,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 12, 0),
                Children = { Glyph("", 12, new Thickness(0, 0, 8, 0)), new TextBlock { Text = addText, FontFamily = (FontFamily)ReplacementProfiles.FindResource("TextFont"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center } },
            },
        };
        AutomationProperties.SetName(add, addText);
        add.Click += (_, _) =>
        {
            // Пустая строка уже есть — ведём в неё, а не плодим новые.
            int blank = Array.FindIndex(_profiles[i].Apps, a => a.App.Trim().Length == 0);
            if (blank >= 0) { appBoxes[blank].Focus(); Motion.Pop(appBoxes[blank], 1.02, 0.98); return; }
            UpdateProfile(i, p => p with { Apps = [.. p.Apps, new AppReplacement()] }, true, (i, profile.Apps.Length));
        };
        Place(body, Branch(BranchKind.Last), row, 0);
        Place(body, add, row, 1, 3);
        if (focusApp == -2) focused = add;

        var card = new Border
        {
            Child = new StackPanel { Children = { header, body } }, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7), Padding = new Thickness(16, 6, 12, 10), Margin = new Thickness(0, 0, 0, 12),
        };
        // Ссылки на ресурсы, а не сами кисти: тема и скин меняют их на ходу.
        card.SetResourceReference(Border.BackgroundProperty, "WindowSurface");
        card.SetResourceReference(Border.BorderBrushProperty, "WindowStroke");
        return card;
    }

    // Общая сетка шапки и тела: ветка, поле, стрелка, замена, кнопка. Стрелки и замены всех строк стоят друг под другом.
    static Grid ProfileColumns() => new()
    {
        ColumnDefinitions =
        {
            // Приложению места больше: в нём значок и стрелка списка, а замены обычно короткие.
            new ColumnDefinition { Width = new GridLength(24) }, new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(32) },
            new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(32) },
        },
    };

    static void Place(Grid grid, UIElement element, int row, int column, int span = 1)
    {
        while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, span);
        grid.Children.Add(element);
    }

    TextBox Field(string text, string name, Action<string> changed)
    {
        var box = new TextBox { Style = (Style)ReplacementProfiles.FindResource("FieldBox"), Text = text, MaxLength = PasteReplacement.MaxRuleLength, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetName(box, name);
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    // Первая ветка: общая замена. Не поле — рамка без заливки, чтобы не путать с тем, что вписывают.
    Border Everywhere()
    {
        var text = new TextBlock { Text = UiText.T("Остальные приложения"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var label = new Border
        {
            Height = 32, Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 11, 0),
            Child = new DockPanel { Children = { Glyph("", 14, new Thickness(0, 0, 10, 0)), text } },
        };
        label.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
        return label;
    }

    // Поле остаётся свободным (часть заголовка окна — тоже цель): слева значок программы, справа стрелка со списком запущенных.
    Grid AppPicker(TextBox box)
    {
        var pick = IconButton("", UiText.T("Выбрать из запущенных"));
        pick.Margin = new Thickness(0, 0, 2, 0);
        pick.VerticalAlignment = VerticalAlignment.Center;

        var icon = new Image { Width = 16, Height = 16, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        var fallback = Glyph("", 14, new Thickness(0));
        var mark = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0), IsHitTestVisible = false, Children = { fallback, icon } };
        // Значок ищется по имени процесса; при вводе не ищем — каждая буква дала бы свой фоновый поиск.
        string Name() { var name = box.Text.Trim(); return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name; }
        void ShowIcon()
        {
            icon.Source = Name() is { Length: > 0 } name ? AppIcons.Get(name) : null;
            fallback.Visibility = icon.Source == null ? Visibility.Visible : Visibility.Hidden;
        }
        void Arrived(string found)
        {
            if (string.Equals(found, Name(), StringComparison.OrdinalIgnoreCase)) Dispatcher.BeginInvoke(ShowIcon);
        }
        // Шаблон сразу: снимок вкладки и первый кадр рисуются до Loaded, и текст лёг бы под значок.
        box.ApplyTemplate();
        if (box.Template.FindName("PART_ContentHost", box) is FrameworkElement host) host.Margin = new Thickness(36, 0, 34, 0);
        ShowIcon();
        box.Loaded += (_, _) => { AppIcons.Found += Arrived; ShowIcon(); };
        box.Unloaded += (_, _) => AppIcons.Found -= Arrived;
        box.LostKeyboardFocus += (_, _) => ShowIcon();

        pick.Click += (_, _) =>
        {
            if (_listClosedByPress == pick) return;
            var menu = DropDown(pick);
            var apps = PasteTarget.Running();
            if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = UiText.T("Нет открытых окон"), IsEnabled = false });
            foreach (var (process, title) in apps)
            {
                var image = new Image { Stretch = Stretch.Uniform, Source = AppIcons.Get(process) };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                var option = Entry(AppIcons.Title(process), image.Source == null ? "" : "", () => { box.Text = process; ShowIcon(); },
                    title.Length > 40 ? title[..39] + "…" : title);
                option.Icon = image;
                option.IsChecked = string.Equals(Name(), process, StringComparison.OrdinalIgnoreCase);
                void Found(string name)
                {
                    if (string.Equals(name, process, StringComparison.OrdinalIgnoreCase))
                        Dispatcher.BeginInvoke(() => { image.Source = AppIcons.Get(process); option.Tag = ""; });
                }
                AppIcons.Found += Found;
                menu.Closed += (_, _) => AppIcons.Found -= Found;
                menu.Items.Add(option);
            }
            menu.Closed += (_, _) => box.Focus();
            OpenMenu(menu, dropDown: true);
        };
        return new Grid { Children = { box, mark, new Border { Child = pick, HorizontalAlignment = HorizontalAlignment.Right } } };
    }

    static TextBlock Caption(string text, double top = 6)
    {
        var caption = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, top, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        return caption;
    }

    TextBlock Glyph(string glyph, double size, Thickness margin)
    {
        var text = new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)ReplacementProfiles.FindResource("IconFont"), FontSize = size, Margin = margin,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        return text;
    }

    TextBlock Arrow()
    {
        var arrow = Glyph("", 12, new Thickness(0));
        arrow.HorizontalAlignment = HorizontalAlignment.Center;
        return arrow;
    }

    Button IconButton(string glyph, string name)
    {
        var button = new Button { Style = (Style)ReplacementProfiles.FindResource("SubtleIconButton"), Content = glyph, Focusable = true, ToolTip = name, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(button, name);
        return button;
    }

    enum BranchKind { Pass, Middle, Last }

    // Ветка дерева от поля «что заменить»: вертикаль через строку (сквозная тянется вверх к полю, у последней — до середины)
    // и отвод к полю строки.
    static Grid Branch(BranchKind kind)
    {
        var branch = new Grid { IsHitTestVisible = false };
        branch.Children.Add(new Rectangle
        {
            Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, kind == BranchKind.Pass ? -4 : 0, 0, 0),
            VerticalAlignment = kind == BranchKind.Last ? VerticalAlignment.Top : VerticalAlignment.Stretch, Height = kind == BranchKind.Last ? 18 : double.NaN,
        });
        if (kind != BranchKind.Pass) branch.Children.Add(new Rectangle { Height = 1, Width = 12, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0) });
        foreach (Rectangle line in branch.Children) line.SetResourceReference(Shape.FillProperty, "ControlStrongStroke");
        return branch;
    }
}
