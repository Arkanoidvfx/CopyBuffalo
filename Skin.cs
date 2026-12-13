using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

/// <summary>Число хранится в реестре (значение Skin): порядок не менять, новые — только в конец.</summary>
enum SkinKind { None, Obsidian, Glass, Ocean, Pixel, Plasma, Storm, Lava, Glitch, Aurora, Ritual, Ferro, SolarWind, Cryosphere, Galaxy, Soul, Prism, Quasar }

/// <summary>Цвета скина, 0xRRGGBB: поверхность сверху и снизу, пластина записи, «металл» кромок и рамок, акцент, текст.</summary>
sealed record SkinColors(uint Top, uint Bottom, uint Plate, uint Ink, uint Accent, uint Text);

/// <summary>
/// Эпический, легендарный или секретный (Secret: «Квазар», награда аркады плеера) скин таймлайна Moment Player.
/// Source — id в сохранении плеера (moment_skins.lua); у секретного Legendary тоже true — живая кромка, как у легендарных;
/// Name и Motif — русские исходники строк; Flame — пламя рамки Nether (тень, тело, сердцевина).
/// Картинку таймлайна плеера на интерфейс не клеим (дёшево выглядит): скин узнаётся по своему материалу, сделанному для этого окна: кромка из мотива скина (Skin.Edges, SkinEdges.cs).
/// </summary>
sealed record PlayerSkin(SkinKind Kind, string Source, string Name, string Motif, bool Legendary, SkinColors Colors, uint[] Flame, bool Secret = false);

/// <summary>
/// Скины меняют те же кисти-токены, что и тема (App.ApplyTheme), поэтому одевают все окна, меню и поля сразу. Все тёмные при любой теме Windows.
/// «Обсидиан» — вулканическое стекло под цвет пламени Nether, есть у всех. Скины из Moment Player — здесь, только если выпали там (MomentAccount.Unlocked).
/// </summary>
static partial class Skin
{
    internal static SkinKind Kind { get; set; }
    internal static bool On => Kind != SkinKind.None;

    /// <summary>
    /// Грани материала: Cells×Cells на плитку 512 px, Light — цвет света, Tilt — перепад света по грани, SeamLight/SeamDark — блик и тень на стыке,
    /// Bend — изгиб стыков (1 — раковистый скол обсидиана, около 0 — прямые осколки льда), SeamChance — доля светлых стыков, MaxAlpha — предел слоя.
    /// </summary>
    sealed record FacetCut(int Cells, int Seed, uint Light, double Tilt, double SeamLight, double SeamDark, double Bend, double SeamChance, byte MaxAlpha);

    static readonly FacetCut ObsidianCut = new(5, 41, 0xCCFFEB, 0.062, 0.055, 0.05, 1, 0.4, 40);

    static readonly Dictionary<FacetCut, BitmapSource> Cuts = [];
    static BitmapSource Facets(FacetCut cut) => Cuts.TryGetValue(cut, out var tile) ? tile : Cuts[cut] = CreateFacets(cut);

    /// <summary>
    /// В порядке плеера: сначала эпические, потом легендарные. Цвета — из кода каждого скина в moment_skins.lua; акцент и текст на тон светлее,
    /// чтобы ими можно было писать. Пламя — из тех же цветов: тень, основной, самый светлый.
    /// </summary>
    internal static readonly PlayerSkin[] Player =
    [
        new(SkinKind.Ocean, "ocean", "Океан", "слои волн, пена и блики на воде", false,
            new(0x0A2A44, 0x051522, 0x0B2236, 0x8FE0EC, 0x7FE3F0, 0xEAFBFF), [0x052E58, 0x1CB8CF, 0xE9FFFF]),
        new(SkinKind.Pixel, "pixel", "Пиксель", "синие пиксели с дизерингом и бегущие пакеты", false,
            new(0x0C2240, 0x06142A, 0x0E2446, 0x7FE3F7, 0x3FD3F2, 0xE8F6FF), [0x091D38, 0x0794E0, 0xBFF0FB]),
        new(SkinKind.Glass, "orbit", "Витраж", "тёмный свинец, цветное стекло и золото", false,
            new(0x161A26, 0x0A0C13, 0x191C28, 0xE0BE70, 0xF6BC48, 0xF7F1E4), [0x2A1600, 0xFFC028, 0xFFF4CC]),
        new(SkinKind.Plasma, "plasma", "Плазма", "потоки плазмы в фиолетовой мгле", false,
            new(0x1B1530, 0x0B0C18, 0x1A1530, 0xB894FF, 0xF59ADA, 0xF7EEFF), [0x2A0020, 0xD648AD, 0xFFE5FA]),
        new(SkinKind.Storm, "storm", "Шторм", "свинцовые тучи и молнии", false,
            new(0x1A2242, 0x0B1028, 0x182040, 0x8DA6E0, 0xAAC4FF, 0xEEF2FF), [0x0E1430, 0x6D8AE6, 0xE5EBFF]),
        new(SkinKind.Lava, "lava", "Лава", "корка застывшей лавы и раскалённые трещины", false,
            new(0x2A0E08, 0x140604, 0x2B1712, 0xFF8A1E, 0xFF9A3C, 0xFFF1E6), [0x3A0600, 0xFF4A12, 0xFFE2A0]),
        new(SkinKind.Glitch, "glitch", "Глитч", "сбитый сигнал, голубые и малиновые помехи", false,
            new(0x12131F, 0x08090F, 0x151624, 0x7FE8FF, 0x00E5FF, 0xF3FDFF), [0x24001E, 0xFF2BD6, 0xFFD6F0]),
        new(SkinKind.Aurora, "aurora", "Аврора", "занавес северного сияния над горами", false,
            new(0x0B1A2C, 0x040912, 0x0B1C2E, 0xC8FFE6, 0x4DF5B8, 0xEFFFF8), [0x00201A, 0x2DFFB0, 0xE6FFF5]),
        new(SkinKind.Ritual, "ritual", "Ритуал", "гранатовые пластины, печати и шёлковые складки", true,
            new(0x2A0612, 0x10050D, 0x24060F, 0xFF8EA5, 0xFF8EA5, 0xFFF2F3), [0x1E030D, 0xE21C53, 0xFF9EB7]),
        new(SkinKind.Ferro, "ferro", "Феррожидкость", "чёрные иглы феррожидкости и бензиновая плёнка", true,
            new(0x141C2B, 0x04060A, 0x0E141E, 0xD8F4F6, 0x3FE0D4, 0xF4FBFF), [0x0B1420, 0x10CFC4, 0xF4FBFF]),
        new(SkinKind.SolarWind, "solarwind", "Солнечный ветер", "протуберанцы и языки солнечного пламени", true,
            new(0x3A0E07, 0x1A0603, 0x300C06, 0xFFCF50, 0xFFC239, 0xFFF5E0), [0x390B05, 0xFF8014, 0xFFF5BA]),
        new(SkinKind.Cryosphere, "cryosphere", "Криосфера", "кобальтовые и голубые ледяные грани", true,
            new(0x0A2758, 0x061636, 0x09234F, 0xA0EFFF, 0x75E3FF, 0xF0FDFF), [0x061D58, 0x42B7EB, 0xF0FDFF]),
        new(SkinKind.Galaxy, "galaxy", "Галактика", "туманности, пылевые полосы и звёзды", true,
            new(0x1C1446, 0x09091C, 0x171236, 0xC9A6F2, 0xFF9AD5, 0xF6ECFF), [0x0B0820, 0x8A5FCF, 0xF6ECFF]),
        new(SkinKind.Soul, "soul", "Душа", "алмазная решётка и бирюзовые волны", true,
            new(0x0A1916, 0x06100E, 0x0C1F1B, 0x7FF0D6, 0x5FE0C4, 0xEFFFFB), [0x0B3A33, 0x2FC4A6, 0xD6FFF5]),
        new(SkinKind.Prism, "prism", "Призма", "низкополигональные грани и радужный блик", true,
            new(0x151A2C, 0x10131F, 0x1A2036, 0xD9E7FA, 0xBFA2FF, 0xF4F7FF), [0x10131F, 0xAA96FF, 0xFFFFFF]),
        // Секретный (tier X): таймлайн «Квазар» — награда за третью фазу Квазара в аркаде плеера. Цвета — его космос и тепловая шкала газа (SING_HEAT).
        new(SkinKind.Quasar, "trophy", "Квазар", "газ, закрученный в квазар, и линзированные звёзды", true,
            new(0x150A26, 0x04030A, 0x170D28, 0xFFCF8A, 0xFF7A34, 0xFFF6E6), [0x25206A, 0xC04AA8, 0xFFCF8A], Secret: true),
    ];

    /// <summary>Тема пишет каждую кисть заново, поэтому «скин заменил кисть» проверяется по цветам, а не по ссылке.</summary>
    static bool SameBrush(object? a, object? b) => (a, b) switch
    {
        (SolidColorBrush x, SolidColorBrush y) => x.Color == y.Color && x.Opacity == y.Opacity,
        (GradientBrush x, GradientBrush y) => x.GetType() == y.GetType() && x.GradientStops.Select(g => (g.Color, g.Offset)).SequenceEqual(y.GradientStops.Select(g => (g.Color, g.Offset))),
        _ => ReferenceEquals(a, b),
    };

    internal static PlayerSkin? Of(SkinKind kind) => Array.Find(Player, skin => skin.Kind == kind);

    /// <summary>Основной цвет кисти: у градиента — верхний.</summary>
    internal static Color ColorOf(object? brush) => brush switch
    {
        SolidColorBrush solid => solid.Color,
        GradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[0].Color,
        _ => Colors.Gray,
    };

    static Color Argb(uint v) => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    static uint A(uint alpha, uint rgb) => alpha << 24 | rgb & 0xFFFFFF;
    static Brush Flat(uint v) => Frozen(new SolidColorBrush(Argb(v)));
    static Brush Frozen(Brush brush) { brush.Freeze(); return brush; }

    /// <summary>Сверху вниз: так падает свет на все детали скина.</summary>
    static Brush Lit(params (uint Color, double At)[] stops) => Line(new Point(0, 0), new Point(0, 1), stops);
    static Brush Line(Point from, Point to, params (uint Color, double At)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (color, at) in stops) brush.GradientStops.Add(new GradientStop(Argb(color), at));
        return Frozen(brush);
    }

    static Brush Radial(Point center, double radiusX, double radiusY, uint inner, uint outer)
    {
        var brush = new RadialGradientBrush { Center = center, GradientOrigin = center, RadiusX = radiusX, RadiusY = radiusY };
        brush.GradientStops.Add(new GradientStop(Argb(inner), 0));
        brush.GradientStops.Add(new GradientStop(Argb(outer), 1));
        return Frozen(brush);
    }

    /// <summary>Без скина поверхность панели гладкая.</summary>
    internal static void Plain(ResourceDictionary resources)
    {
        foreach (var name in new[] { "SkinTexture", "SkinLive", "SkinSheen", "SkinInner", "SkinEdge" }) resources[name] = Brushes.Transparent;
    }

    internal static void Apply(ResourceDictionary resources) => Paint(resources, Kind, false);

    static void Paint(ResourceDictionary resources, SkinKind kind, bool preview)
    {
        if (kind == SkinKind.Obsidian) Obsidian(resources, preview);
        else if (Of(kind) is { } skin) Painted(resources, skin, preview);
        else Plain(resources);
    }

    /// <summary>Кисти скина, не надевая его: превью в настройках. Без скина — тема Windows, как она есть сейчас.</summary>
    internal static ResourceDictionary Look(SkinKind kind)
    {
        var look = new ResourceDictionary();
        App.WriteTheme(look, kind != SkinKind.None || App.WindowsDark());
        Paint(look, kind, true);
        return look;
    }

    static Brush Tile(BitmapSource image, bool preview)
    {
        double size = preview ? 256 : 512; // в превью плитка вдвое мельче: видно несколько сколов, а не кусок одного
        return Frozen(new ImageBrush(image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, size, size), Stretch = Stretch.Fill });
    }

    static uint Mix(uint a, uint b, double t)
    {
        uint C(int shift) => (uint)Math.Round((a >> shift & 255) * (1 - t) + (b >> shift & 255) * t);
        return C(16) << 16 | C(8) << 8 | C(0);
    }

    static double Hue(uint rgb)
    {
        double r = (rgb >> 16 & 255) / 255.0, g = (rgb >> 8 & 255) / 255.0, b = (rgb & 255) / 255.0, max = Math.Max(r, Math.Max(g, b)), span = max - Math.Min(r, Math.Min(g, b));
        if (span == 0) return 0;
        double hue = max == r ? (g - b) / span : max == g ? 2 + (b - r) / span : 4 + (r - g) / span;
        return (hue * 60 + 360) % 360;
    }

    /// <summary>
    /// Все токены темы из шести цветов скина. Кромка скина (Edges) — материал между записями, сильнее всего у краёв панели (SkinEdge), со своим отсветом; записи — непрозрачные пластины, кромки «металлом» скина: свет на верхней, тень под нижней;
    /// поля утоплены, кнопки выпуклые.
    /// </summary>
    static void Painted(ResourceDictionary resources, PlayerSkin skin, bool preview)
    {
        var c = skin.Colors;
        uint shine = Mix(c.Ink, 0xFFFFFF, 0.35), dim = Mix(c.Ink, 0x808080, 0.45), deep = Mix(c.Ink, c.Bottom, 0.6);
        uint lift = Mix(c.Plate, c.Ink, 0.08), sunk = Mix(c.Plate, 0, 0.2), well = Mix(c.Bottom, 0, 0.5);
        // Жёлтое предупреждение спорило бы с золотым акцентом: тогда оно оранжевое, как уголь витража.
        bool goldAccent = Hue(c.Accent) is >= 35 and <= 65;
        foreach (var (name, brush) in new (string, Brush)[]
        {
            ("WindowSurface", Line(new Point(0, 0), new Point(0.35, 1), (A(0xFF, c.Top), 0), (A(0xFF, Mix(c.Top, c.Bottom, 0.55)), 0.45), (A(0xFF, c.Bottom), 1))),
            ("SkinTexture", Tile(Edge(skin.Kind), preview)), ("SkinEdge", EdgeMask),
            ("SkinLive", Lives.ContainsKey(skin.Kind) ? Tile(LiveTile(skin.Kind), preview) : Brushes.Transparent),
            ("SkinSheen", Radial(new Point(0.28, -0.12), 0.95, 0.62, A(0x1C, c.Accent), A(0, c.Accent))),
            ("SkinInner", Lit((A(0x4C, shine), 0), (A(0x12, c.Ink), 0.16), (0, 0.6), (0x40000000, 1))),
            ("WindowStroke", Line(new Point(0, 0), new Point(1, 1), (A(0x70, c.Ink), 0), (A(0x30, deep), 0.4), (A(0x22, deep), 1))),
            ("CardFill", Lit((A(0xFF, lift), 0), (A(0xFF, c.Plate), 0.55), (A(0xFF, sunk), 1))),
            ("CardHover", Lit((A(0xFF, Mix(lift, c.Ink, 0.12)), 0), (A(0xFF, Mix(lift, c.Ink, 0.05)), 0.55), (A(0xFF, lift), 1))),
            ("CardStroke", Lit((A(0x52, shine), 0), (A(0x1C, dim), 0.3), (0x48000000, 1))),
            ("SubtleHover", Flat(A(0x1A, shine))), ("SubtlePressed", Flat(A(0x11, shine))),
            ("ControlFill", Lit((A(0x22, shine), 0), (A(0x0F, dim), 1))), ("ControlFillHover", Lit((A(0x36, shine), 0), (A(0x1B, dim), 1))),
            ("FieldFill", Lit((A(0x73, well), 0), (A(0x3D, c.Bottom), 0.5), (A(0x1F, dim), 1))), ("FieldFillHover", Lit((A(0x73, well), 0), (A(0x3D, c.Plate), 0.5), (A(0x3A, dim), 1))),
            ("ControlFillFocused", Lit((A(0xD6, well), 0), (A(0xC2, c.Bottom), 1))),
            ("ControlStroke", Lit((A(0x38, shine), 0), (A(0x16, dim), 0.5), (0x3C000000, 1))), ("ControlStrongStroke", Flat(A(0x8C, dim))),
            ("ScrollThumb", Lit((A(0x94, Mix(c.Ink, c.Bottom, 0.35)), 0), (A(0x70, Mix(c.Ink, c.Bottom, 0.55)), 1))),
            ("MenuSurface", Lit((A(0xFF, lift), 0), (A(0xFF, Mix(c.Plate, c.Bottom, 0.5)), 1))), ("MenuStroke", Lit((A(0x66, c.Ink), 0), (A(0x33, deep), 1))),
            ("DialogSurface", Lit((A(0xFF, c.Top), 0), (A(0xFF, Mix(c.Top, c.Bottom, 0.6)), 1))), ("SliderThumbFill", Flat(A(0xFF, Mix(lift, c.Ink, 0.15)))),
            ("TextPrimary", Flat(A(0xFF, c.Text))), ("TextSecondary", Flat(A(0xEC, Mix(c.Text, c.Bottom, 0.14)))), ("TextDisabled", Flat(A(0x66, c.Text))),
            ("TextOnAccent", Flat(A(0xFF, Mix(c.Accent, 0, 0.86)))),
            ("Accent", Flat(A(0xFF, c.Accent))), ("AccentRing", Line(new Point(0, 0), new Point(1, 1), (A(0xD0, c.Accent), 0), (A(0x70, c.Accent), 1))),
            ("CautionFill", Flat(goldAccent ? 0xFF3A2414 : 0xFF38301A)), ("CautionIcon", Flat(goldAccent ? 0xFFFF9A52 : 0xFFF2CF63)),
            ("SuccessFill", Flat(0xFF173428)), ("SuccessIcon", Flat(0xFF63D8A1)), ("DropValueText", Flat(0xFF6DEBC0)), ("DropValueFill", Flat(0xFF15352F)),
            ("CriticalFill", Flat(0xFF3A2325)), ("CriticalIcon", Flat(0xFFFF9AA2)), ("CriticalText", Flat(0xFFFF9AA2)), ("InfoGlyph", Flat(A(0xFF, well))),
            ("PinGlow", Flat(A(0xFF, skin.Flame[1]))), ("PinSpark", Flat(A(0xFF, skin.Flame[2]))), // кромка и осколки — в цвете пламени скина
        }) resources[name] = brush;
    }

    internal static void Obsidian(ResourceDictionary resources, bool preview = false)
    {
        var tile = Tile(Facets(ObsidianCut), preview);
        foreach (var (name, brush) in new (string, Brush)[]
        {
            // Стекло: сверху светлее, к низу уходит в глубину; поверх — сколы и отсвет пламени.
            ("WindowSurface", Line(new Point(0, 0), new Point(0.35, 1), (0xFF192325, 0), (0xFF12191B, 0.45), (0xFF0D1315, 1))),
            ("SkinTexture", tile), ("SkinEdge", Brushes.Black), ("SkinLive", Brushes.Transparent),
            ("SkinSheen", Radial(new Point(0.28, -0.12), 0.95, 0.62, 0x1C36D6C4, 0x0036D6C4)),
            ("SkinInner", Lit((0x4C9CF2E6, 0), (0x128FD8CE, 0.16), (0x00000000, 0.6), (0x40000000, 1))),
            ("WindowStroke", Line(new Point(0, 0), new Point(1, 1), (0x6651C9BB, 0), (0x30567E79, 0.4), (0x22465E5B, 1))),
            // Карточки — непрозрачные плиты того же стекла, сколы только между ними; свет на верхней кромке, тень под нижней.
            ("CardFill", Lit((0xFF223032, 0), (0xFF1A2527, 0.55), (0xFF151E20, 1))),
            ("CardHover", Lit((0xFF2A3C3E, 0), (0xFF213032, 0.55), (0xFF1B2729, 1))),
            ("CardStroke", Lit((0x3D9AE6DA, 0), (0x14749E98, 0.3), (0x48000000, 1))),
            ("SubtleHover", Flat(0x1A8FE5D9)), ("SubtlePressed", Flat(0x118FE5D9)),
            ("ControlFill", Lit((0x22A0DCD4, 0), (0x0F5F8680, 1))), ("ControlFillHover", Lit((0x36A0EBE0, 0), (0x1B639A92, 1))),
            ("FieldFill", Lit((0x73060B0C, 0), (0x3D0C1415, 0.5), (0x1F6A9690, 1))), ("FieldFillHover", Lit((0x73060B0C, 0), (0x3D142021, 0.5), (0x3A7CB3AB, 1))), // поля утоплены, кнопки выпуклые
            ("ControlFillFocused", Lit((0xD60A1011, 0), (0xC2101719, 1))),
            ("ControlStroke", Lit((0x3892DDD2, 0), (0x16648984, 0.5), (0x3C000000, 1))), ("ControlStrongStroke", Flat(0x8C79AFA8)),
            ("ScrollThumb", Lit((0x9462B9AE, 0), (0x70448A82, 1))),
            ("MenuSurface", Lit((0xFF1A2426, 0), (0xFF131B1D, 1))), ("MenuStroke", Lit((0x6660CBBD, 0), (0x33426C67, 1))),
            ("DialogSurface", Lit((0xFF192325, 0), (0xFF11181A, 1))), ("SliderThumbFill", Flat(0xFF24363A)),
            ("TextPrimary", Flat(0xFFE9F5F2)), ("TextSecondary", Flat(0xF4D2E4E0)), // на светлой карточке под мышью над бликом скола держит 4,5:1
            ("TextDisabled", Flat(0x66B6CFCB)), ("TextOnAccent", Flat(0xFF04201C)),
            ("PinGlow", Flat(0xFF0DFFE6)), ("PinSpark", Flat(0xFF9EFFF5)), // пламя Nether, как в тёмной теме: светлая тема Windows не должна его менять
            ("Accent", Flat(0xFF3DDCC8)), ("AccentRing", Line(new Point(0, 0), new Point(1, 1), (0xD03DDCC8, 0), (0x703DDCC8, 1))),
            ("CautionFill", Flat(0xFF38301A)), ("CautionIcon", Flat(0xFFF2CF63)), ("SuccessFill", Flat(0xFF173428)), ("SuccessIcon", Flat(0xFF63D8A1)),
            ("DropValueText", Flat(0xFF6DEBC0)), ("DropValueFill", Flat(0xFF15352F)),
            ("CriticalFill", Flat(0xFF3A2325)), ("CriticalIcon", Flat(0xFFFF9AA2)), ("CriticalText", Flat(0xFFFF9AA2)), ("InfoGlyph", Flat(0xFF07100F)),
        }) resources[name] = brush;
    }

    /// <summary>
    /// Раковистый скол обсидиана: плитка изогнутых граней, каждая наклонена к свету по-своему, по редким стыкам идёт тонкий блик.
    /// Полупрозрачный слой поверх градиента; мелкое зерно прячет полосы градиента. Считается один раз, около 60 мс.
    /// </summary>
    static BitmapSource CreateFacets(FacetCut cut)
    {
        const int size = 512;
        int cells = cut.Cells;
        double step = (double)size / cells;
        var dice = new Random(cut.Seed);
        var points = new (double X, double Y, double TiltX, double TiltY, bool Seam)[cells * cells];
        for (int i = 0; i < points.Length; i++)
            points[i] = ((i % cells + 0.12 + 0.76 * dice.NextDouble()) * step, (i / cells + 0.12 + 0.76 * dice.NextDouble()) * step,
                dice.NextDouble() * 2 - 1, dice.NextDouble() * 2 - 1, dice.NextDouble() > 1 - cut.SeamChance);
        var pixels = new byte[size * size * 4];
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                // Волна с периодом плитки гнёт прямые стыки в дуги, и шва между плитками нет.
                double x = px + 17 * cut.Bend * Math.Sin(2 * Math.PI * (py / (double)size * 2 + px / (double)size)), y = py + 14 * cut.Bend * Math.Sin(2 * Math.PI * (px / (double)size * 2 - py / (double)size));
                int cx = (int)Math.Floor(x / step), cy = (int)Math.Floor(y / step);
                double first = double.MaxValue, second = double.MaxValue, nearX = 0, nearY = 0;
                int near = 0;
                for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int gx = cx + ox, gy = cy + oy, index = ((gy % cells + cells) % cells) * cells + (gx % cells + cells) % cells;
                        double dx = x - (points[index].X + Math.Floor(gx / (double)cells) * size), dy = y - (points[index].Y + Math.Floor(gy / (double)cells) * size), d = Math.Sqrt(dx * dx + dy * dy);
                        if (d < first) { second = first; first = d; (near, nearX, nearY) = (index, dx, dy); }
                        else if (d < second) second = d;
                    }
                var cell = points[near];
                double shade = (nearX * cell.TiltX + nearY * cell.TiltY) / step * cut.Tilt; // грань светлеет к одному краю
                double seam = second - first;
                if (seam < 2.6) shade += cell.Seam ? cut.SeamLight * (1 - seam / 2.6) : -cut.SeamDark * (1 - seam / 2.6);
                shade += (dice.NextDouble() - 0.5) * 0.016;
                byte alpha = (byte)Math.Clamp(Math.Abs(shade) * 255, 0, cut.MaxAlpha);
                int at = (py * size + px) * 4;
                if (shade > 0) (pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)(alpha * (cut.Light & 255) / 255), (byte)(alpha * (cut.Light >> 8 & 255) / 255), (byte)(alpha * (cut.Light >> 16 & 255) / 255)); // свет в цвете материала, premultiplied
                pixels[at + 3] = alpha;
            }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Относительная яркость WCAG.</summary>
    static double Luma(Color c)
    {
        static double F(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
    }

    internal static void SelfTest(Action<bool, string> check)
    {
        var app = (App)Application.Current;
        var was = Kind;
        var unreadable = new List<string>(); // все провалы контраста сразу, а не первый: кромки подбираются по всем скинам за один прогон
        void Contrasted(bool ok, string what) { if (ok) check(true, what); else unreadable.Add(what); }
        try
        {
            Kind = SkinKind.None; app.ApplyTheme(true);
            var keys = app.Resources.Keys.Cast<object>().OfType<string>().Where(k => app.Resources[k] is Brush).ToHashSet();
            var plain = keys.ToDictionary(k => k, k => app.Resources[k]);
            Color Over(Color top, Color below) { double a = top.A / 255.0; byte M(byte t, byte b) => (byte)(t * a + b * (1 - a)); return Color.FromRgb(M(top.R, below.R), M(top.G, below.G), M(top.B, below.B)); }
            double Contrast(Color a, Color b) { double x = Luma(a), y = Luma(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
            check(Player.Select(s => s.Kind).Distinct().Count() == Player.Length && Player.Select(s => s.Source).Distinct().Count() == Player.Length
                && Enum.GetValues<SkinKind>().All(k => k is SkinKind.None or SkinKind.Obsidian || Of(k) != null) && Player.All(s => s.Flame.Length == 3),
                "скины: у каждого скина плеера своё значение в реестре, свой id в сохранении и пламя из трёх цветов");
            foreach (var kind in Enum.GetValues<SkinKind>().Where(k => k != SkinKind.None))
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                Kind = kind; app.ApplyTheme(false);
                long baked = started.ElapsedMilliseconds;
                // Слой, который скин оставляет пустым (рисунок под текстом у скинов плеера, полоса у Обсидиана), прозрачен и без скина.
                var kept = keys.Where(k => SameBrush(plain[k], app.Resources[k]) && !ReferenceEquals(plain[k], Brushes.Transparent) && !(kind == SkinKind.Obsidian && k is "PinGlow" or "PinSpark")).ToList(); // у Обсидиана пламя Nether — то же, что у тёмной темы
                check(App.IsDarkTheme && kept.Count == 0 && keys.All(k => app.Resources[k] is Brush { IsFrozen: true }),
                    $"скин {kind}: заменяет все кисти темы, светлая тема Windows его не меняет{(kept.Count == 0 ? "" : " (как в теме: " + string.Join(", ", kept) + ")")}");
                check(baked < 1500, $"скин {kind}: надевается быстро ({baked} мс)");
                var surface = ColorOf(app.Resources["WindowSurface"]);
                Color bare = surface, card = Over(ColorOf(app.Resources["CardFill"]), surface), hover = Over(ColorOf(app.Resources["CardHover"]), surface);
                check(card.A == 255 && ColorOf(app.Resources["CardFill"]).A == 255 && ColorOf(app.Resources["CardHover"]).A == 255, $"скин {kind}: записи — непрозрачные пластины, не стекло");
                // Самое светлое место плитки, где текст стоит прямо на ней: он обязан читаться и там. Фон под буквой — пятно 4×4 px, не одна точка:
                // волосяная жилка (золото витража, сердцевина молнии) букву не перекрывает. Маску кромки не учитываем — с запасом.
                // Живой слой ездит по кромке: его светлейшее пятно может лечь на её светлейшее — складываем оба.
                foreach (var layer in new[] { "SkinTexture", "SkinLive" })
                    if (app.Resources[layer] is ImageBrush { ImageSource: BitmapSource tile })
                    {
                        var pixels = new byte[tile.PixelWidth * tile.PixelHeight * 4];
                        tile.CopyPixels(pixels, tile.PixelWidth * 4, 0);
                        int brightest = 0, width = tile.PixelWidth, block = 4;
                        Color under = bare;
                        for (int at = 0; at < pixels.Length; at += 4) brightest = Math.Max(brightest, Math.Max(pixels[at + 2], Math.Max(pixels[at + 1], pixels[at])));
                        for (int by = 0; by + block <= tile.PixelHeight; by += block)
                            for (int bx = 0; bx + block <= width; bx += block)
                            {
                                double r = 0, g = 0, b = 0;
                                for (int y = by; y < by + block; y++)
                                    for (int x = bx; x < bx + block; x++) { int at = (y * width + x) * 4; r += pixels[at + 2]; g += pixels[at + 1]; b += pixels[at]; }
                                int n = block * block;
                                // premultiplied: цвет уже умножен на прозрачность, то есть это и есть добавка света к тёмному фону
                                var lit = Color.FromRgb((byte)Math.Min(255, under.R + r / n), (byte)Math.Min(255, under.G + g / n), (byte)Math.Min(255, under.B + b / n));
                                if (Luma(lit) > Luma(bare)) bare = lit;
                            }
                        check(brightest > 12, $"скин {kind}: рисунок слоя {layer} виден ({brightest})");
                    }
                // Картинка — только материал между записями: ни полосы плеера, ни рисунка в ползунке или под текстом.
                check(keys.All(k => k is "SkinTexture" or "SkinLive" || app.Resources[k] is not ImageBrush)
                    && (Of(kind) is not { } worn || (app.Resources["SkinTexture"] is ImageBrush && Edges.ContainsKey(worn.Kind)
                        && (app.Resources["SkinLive"] is ImageBrush) == worn.Legendary && (LiveOf(kind) != null) == worn.Legendary)),
                    $"скин {kind}: рисунок плеера не наклеен на интерфейс, своя кромка у каждого скина, живая — у легендарных и секретных");
                // Основной текст — с запасом (7:1) на карточке; под мышью карточка светлее, там хватает AA (4,5:1).
                // Фон — это кромка скина в самом ярком месте: там WCAG AA (решение 2026-12-13, чтобы кромки не гасли) — текст 4,5:1, значки акцента 3:1.
                // Акцентом рисуются значки и кольца, не строки: под мышью на карточке ему хватает 3:1, как любому элементу управления.
                foreach (var (name, least, hovered, onEdge) in new[] { ("TextPrimary", 7.0, 4.5, 4.5), ("TextSecondary", 4.5, 4.5, 4.5), ("Accent", 4.5, 3.0, 3.0) })
                    foreach (var (under, where, need) in new[] { (card, "на карточке", least), (hover, "на карточке под мышью", hovered), (bare, "на фоне", onEdge) })
                    {
                        var text = Over(ColorOf(app.Resources[name]), under);
                        Contrasted(Contrast(text, under) >= need, $"скин {kind}: {name} читается {where}, контраст {Contrast(text, under):0.0}");
                    }
                check(Contrast(ColorOf(app.Resources["TextOnAccent"]), ColorOf(app.Resources["Accent"])) >= 4.5, $"скин {kind}: текст на кнопке акцента читается");
                // Меню, подсказки и диалоги стоят без рисунка, на своих сплошных поверхностях.
                foreach (var surfaceName in new[] { "MenuSurface", "DialogSurface" })
                {
                    var solid = ColorOf(app.Resources[surfaceName]);
                    double text = Contrast(Over(ColorOf(app.Resources["TextPrimary"]), solid), solid), note = Contrast(Over(ColorOf(app.Resources["TextSecondary"]), solid), solid);
                    check(solid.A == 255 && text >= 7 && note >= 4.5, $"скин {kind}: текст на {surfaceName} читается ({text:0.0} / {note:0.0})");
                }
                check(Contrast(ColorOf(app.Resources["CautionIcon"]), ColorOf(app.Resources["CautionFill"])) >= 3
                    && Contrast(ColorOf(app.Resources["CriticalText"]), ColorOf(app.Resources["CriticalFill"])) >= 4.5, $"скин {kind}: значки предупреждения и ошибки видны на своих плашках");
                if (Of(kind) is not { } skin) continue;
                check(UiText.T(skin.Name).Length > 0 && UiText.T(skin.Motif).Length > 0,
                    $"скин {kind}: имя и описание переведены");
                var flame = new byte[] { 0, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 64 };
                NetherBorder.Tint(flame, skin.Flame);
                var core = skin.Flame[2];
                check(flame[..8].SequenceEqual(new byte[] { (byte)core, (byte)(core >> 8), (byte)(core >> 16), 255, 0, 0, 0, 0 }) && flame[8..11].All(v => v <= 64),
                    $"скин {kind}: пламя в палитре скина — плотное светлеет до сердцевины, прозрачное не трогается, цвет не ярче прозрачности");
            }
            check(unreadable.Count == 0, "скины: текст читается везде" + (unreadable.Count == 0 ? "" : " — нет: " + string.Join("; ", unreadable)));
            Kind = SkinKind.None; app.ApplyTheme(false);
            check(!App.IsDarkTheme && ReferenceEquals(app.Resources["SkinTexture"], Brushes.Transparent), "скин: выключен, тема Windows вернулась");
        }
        finally { Kind = was; app.ApplyTheme(); }
    }
}
