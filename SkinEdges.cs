using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

/// <summary>
/// Кромки скинов плеера: мотив каждого скина, нарисованный заново для панели, а не картинка его таймлайна. Плитка 512 px без шва;
/// маска SkinEdge оставляет её во всю силу у краёв панели, к середине почти гасит (там её и так закрывают записи).
/// Считается при первом надевании скина, 50–200 мс.
/// </summary>
static partial class Skin
{
    internal const int EdgeSize = 512;

    /// <summary>Эллипс выше панели: бока и углы во всю силу, а сверху и снизу, где на фоне стоят вкладки и подсказки, кромка тише.</summary>
    static readonly Brush EdgeMask = Frozen(new RadialGradientBrush
    {
        RadiusX = 0.5, RadiusY = 0.72,
        GradientStops = { new(Color.FromArgb(0x26, 0, 0, 0), 0), new(Color.FromArgb(0x50, 0, 0, 0), 0.6), new(Colors.Black, 1) },
    });

    static readonly Dictionary<SkinKind, Func<PlayerSkin, BitmapSource>> Edges = new()
    {
        [SkinKind.Ocean] = OceanEdge, [SkinKind.Pixel] = PixelEdge, [SkinKind.Glass] = GlassEdge, [SkinKind.Plasma] = PlasmaEdge,
        [SkinKind.Storm] = StormEdge, [SkinKind.Lava] = LavaEdge, [SkinKind.Glitch] = GlitchEdge, [SkinKind.Aurora] = AuroraEdge,
        [SkinKind.Ritual] = RitualEdge, [SkinKind.Ferro] = FerroEdge, [SkinKind.SolarWind] = SolarWindEdge,
        [SkinKind.Cryosphere] = skin => new EdgeCanvas(skin).Load(CreateFacets(new(8, 23, 0xBFF2FF, 0.1, 0.14, 0.045, 0.22, 0.65, 72))).Bake(1), // мелкие прямые ледяные осколки
        [SkinKind.Galaxy] = GalaxyEdge, [SkinKind.Soul] = SoulEdge, [SkinKind.Prism] = PrismEdge,
        [SkinKind.Quasar] = QuasarEdge,
    };

    /// <summary>
    /// Живая кромка легендарных и секретных скинов: второй слой поверх кромки, он плывёт и дышит, пока панель на экране (PanelWindow.Live).
    /// Tiles — на сколько плиток слой уезжает за Seconds по X и Y (целые: петля без шва); Breath — период дыхания яркости, 0 — не дышит.
    /// </summary>
    internal sealed record LiveMotion(int TilesX, int TilesY, double Seconds, double Breath);

    static readonly Dictionary<SkinKind, (Func<PlayerSkin, BitmapSource, BitmapSource> Paint, LiveMotion Motion)> Lives = new()
    {
        [SkinKind.Ritual] = (RitualLive, new(1, 1, 150, 0)),          // шёлк переливается по диагонали
        [SkinKind.Ferro] = (FerroLive, new(-1, 1, 160, 0)),           // бензиновая плёнка ползёт
        [SkinKind.SolarWind] = (SolarWindLive, new(0, -2, 90, 0)),    // искры поднимаются
        [SkinKind.Cryosphere] = (CryosphereLive, new(0, 1, 200, 3.2)), // иней искрится и оседает
        [SkinKind.Galaxy] = (GalaxyLive, new(-1, 0, 180, 4.5)),       // звёзды дрейфуют и мерцают
        [SkinKind.Soul] = (SoulLive, new(0, -1, 60, 0)),              // бирюзовые волны идут вверх
        [SkinKind.Prism] = (PrismLive, new(2, 1, 70, 0)),             // радужный блик проходит по граням
        [SkinKind.Quasar] = (QuasarLive, new(1, -1, 240, 5)),         // звёзды затягивает в квазар, газ дышит
    };

    // Lazy в ConcurrentDictionary: превью «Вида» пекутся в фоне параллельно (Bake), каждая плитка — один раз, даже если её попросят из двух потоков.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<SkinKind, Lazy<BitmapSource>> LiveTiles = new();
    static BitmapSource LiveTile(SkinKind kind) => LiveTiles.GetOrAdd(kind, k => new(() => Lives[k].Paint(Of(k)!, Edge(k)))).Value;
    internal static LiveMotion? LiveOf(SkinKind kind) => Lives.TryGetValue(kind, out var live) ? live.Motion : null;

    static readonly System.Collections.Concurrent.ConcurrentDictionary<SkinKind, Lazy<BitmapSource>> EdgeTiles = new();
    static BitmapSource Edge(SkinKind kind) => EdgeTiles.GetOrAdd(kind, k => new(() => Edges[k](Of(k)!))).Value;

    /// <summary>Запечь кромку и живой слой скина заранее, с любого потока: картинки замороженные, потом Look их только берёт.</summary>
    internal static void Bake(SkinKind kind)
    {
        if (!Edges.ContainsKey(kind)) return;
        Edge(kind);
        if (Lives.ContainsKey(kind)) LiveTile(kind);
    }

    /// <summary>Слои света и тени поверх поверхности скина, premultiplied. Координаты заворачиваются: что ушло за край, выходит с другой стороны.</summary>
    sealed class EdgeCanvas
    {
        const int N = EdgeSize;
        readonly Color _surface;
        readonly double _limit;

        /// <summary>
        /// Предел яркости кромки — из цветов скина: подсказки внизу стоят прямо на ней, в углах, где она во всю силу.
        /// По WCAG AA, как в Skin.SelfTest: текст 4,5:1, значки акцента 3:1; запас на округление и на то, что второстепенный текст полупрозрачен.
        /// </summary>
        /// Живой слой (under — кромка под ним) ходит по кромке, поэтому его предел считается от её самого светлого места.
        public EdgeCanvas(PlayerSkin skin, BitmapSource? under = null)
        {
            var c = skin.Colors;
            static double L(uint rgb) => Luma(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            _surface = Color.FromRgb((byte)(c.Top >> 16), (byte)(c.Top >> 8), (byte)c.Top);
            if (under != null) _surface = Brightest(under, _surface);
            _limit = Math.Min((L(c.Text) + 0.05) / 4.8, Math.Min((L(Mix(c.Text, c.Bottom, 0.2)) + 0.05) / 4.8, (L(c.Accent) + 0.05) / 3.2)) - 0.05;
            // Под живой слой кромка оставляет треть запаса яркости: слой ездит и ложится и на её светлейшее место.
            if (under == null && Lives.ContainsKey(skin.Kind)) _limit = L(c.Top) + 0.65 * (_limit - L(c.Top));
        }

        double LitLuma(double r, double g, double b) => Luma(Color.FromRgb((byte)Math.Min(255, _surface.R + r * 255), (byte)Math.Min(255, _surface.G + g * 255), (byte)Math.Min(255, _surface.B + b * 255)));
        readonly float[] _r = new float[N * N], _g = new float[N * N], _b = new float[N * N], _a = new float[N * N];
        readonly float[] _cover = new float[N * N];

        /// <summary>Слой поверх уже нарисованного: свет в цвете rgb или тень (rgb = 0).</summary>
        public void Put(int x, int y, uint rgb, double alpha)
        {
            if (alpha <= 0) return;
            alpha = Math.Min(alpha, 1);
            int i = (y % N + N) % N * N + (x % N + N) % N;
            float keep = (float)(1 - alpha);
            _r[i] = _r[i] * keep + (float)((rgb >> 16 & 255) / 255.0 * alpha);
            _g[i] = _g[i] * keep + (float)((rgb >> 8 & 255) / 255.0 * alpha);
            _b[i] = _b[i] * keep + (float)((rgb & 255) / 255.0 * alpha);
            _a[i] = _a[i] * keep + (float)alpha;
        }

        /// <summary>Готовая плитка (грани Криосферы) как нижний слой: её тоже гасит предел яркости, с запасом под живой слой.</summary>
        public EdgeCanvas Load(BitmapSource tile)
        {
            var pixels = new byte[N * N * 4];
            tile.CopyPixels(pixels, N * 4, 0);
            for (int i = 0; i < N * N; i++) (_b[i], _g[i], _r[i], _a[i]) = (pixels[i * 4] / 255f, pixels[i * 4 + 1] / 255f, pixels[i * 4 + 2] / 255f, pixels[i * 4 + 3] / 255f);
            return this;
        }

        public void ForEach(Action<int, int> paint)
        {
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) paint(x, y);
        }

        public void Rect(int x, int y, int width, int height, uint rgb, double alpha)
        {
            for (int py = y; py < y + height; py++) for (int px = x; px < x + width; px++) Put(px, py, rgb, alpha);
        }

        /// <summary>Мягкая точка: к краю гаснет квадратично.</summary>
        public void Dot(double cx, double cy, double radius, uint rgb, double alpha)
        {
            for (int y = (int)Math.Floor(cy - radius); y <= Math.Ceiling(cy + radius); y++)
                for (int x = (int)Math.Floor(cx - radius); x <= Math.Ceiling(cx + radius); x++)
                {
                    double d = Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy)) / radius;
                    if (d < 1) Put(x, y, rgb, alpha * (1 - d) * (1 - d));
                }
        }

        /// <summary>Ломаная одним слоем: на стыках отрезков не двоится. Край сглажен на 1 px.</summary>
        public void Stroke(IReadOnlyList<Point> points, double width, uint rgb, double alpha)
        {
            if (points.Count < 2) return;
            double half = width / 2 + 1;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var p in points)
            {
                minX = Math.Min(minX, (int)Math.Floor(p.X - half)); maxX = Math.Max(maxX, (int)Math.Ceiling(p.X + half));
                minY = Math.Min(minY, (int)Math.Floor(p.Y - half)); maxY = Math.Max(maxY, (int)Math.Ceiling(p.Y + half));
            }
            if (maxX - minX >= N || maxY - minY >= N) throw new ArgumentException("Stroke wider than the tile");
            for (int s = 1; s < points.Count; s++)
            {
                Point a = points[s - 1], b = points[s];
                double dx = b.X - a.X, dy = b.Y - a.Y, length2 = dx * dx + dy * dy;
                for (int y = (int)Math.Floor(Math.Min(a.Y, b.Y) - half); y <= Math.Ceiling(Math.Max(a.Y, b.Y) + half); y++)
                    for (int x = (int)Math.Floor(Math.Min(a.X, b.X) - half); x <= Math.Ceiling(Math.Max(a.X, b.X) + half); x++)
                    {
                        double px = x + 0.5, py = y + 0.5, t = length2 == 0 ? 0 : Math.Clamp(((px - a.X) * dx + (py - a.Y) * dy) / length2, 0, 1);
                        double d = Math.Sqrt((px - a.X - t * dx) * (px - a.X - t * dx) + (py - a.Y - t * dy) * (py - a.Y - t * dy));
                        float cover = (float)Math.Clamp(width / 2 + 0.5 - d, 0, 1);
                        int i = (y % N + N) % N * N + (x % N + N) % N;
                        if (cover > _cover[i]) _cover[i] = cover;
                    }
            }
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    int i = (y % N + N) % N * N + (x % N + N) % N;
                    if (_cover[i] == 0) continue;
                    Put(x, y, rgb, alpha * _cover[i]);
                    _cover[i] = 0;
                }
        }

        /// <summary>Игла: от основания width сужается к острию; тень телом, по светлому боку — кромка цвета rim.</summary>
        public void Spike(double cx, double cy, double angle, double length, double width, uint rim)
        {
            double ux = Math.Cos(angle), uy = Math.Sin(angle), reach = length + width;
            for (int y = (int)Math.Floor(cy - reach); y <= Math.Ceiling(cy + reach); y++)
                for (int x = (int)Math.Floor(cx - reach); x <= Math.Ceiling(cx + reach); x++)
                {
                    double px = x + 0.5 - cx, py = y + 0.5 - cy, along = px * ux + py * uy, across = -px * uy + py * ux;
                    if (along < 0 || along > length) continue;
                    double half = width / 2 * (1 - along / length), inside = half + 0.5 - Math.Abs(across);
                    if (inside <= 0) continue;
                    Put(x, y, 0, 0.72 * Math.Min(1, inside));
                    if (across > 0 && across > half - 1.3) Put(x, y, rim, 0.55 * Math.Min(1, inside));
                }
        }

        /// <summary>
        /// Плитка: слой не плотнее cap, иначе весь пиксель приглушается, оттенок сохраняется. Свет ярче предела яркости гасится до него
        /// (тень не трогаем): самые яркие блики становятся ровно такими, на которых текст ещё читается.
        /// </summary>
        public BitmapSource Bake(double cap)
        {
            var pixels = new byte[N * N * 4];
            for (int i = 0; i < N * N; i++)
            {
                double scale = _a[i] > cap ? cap / _a[i] : 1, r = _r[i] * scale, g = _g[i] * scale, b = _b[i] * scale;
                if (LitLuma(r, g, b) > _limit)
                {
                    double low = 0, high = 1;
                    for (int step = 0; step < 12; step++)
                    {
                        double mid = (low + high) / 2;
                        if (LitLuma(r * mid, g * mid, b * mid) > _limit) high = mid; else low = mid;
                    }
                    (r, g, b) = (r * low, g * low, b * low);
                }
                pixels[i * 4] = (byte)Math.Floor(Math.Clamp(b, 0, 1) * 255);
                pixels[i * 4 + 1] = (byte)Math.Floor(Math.Clamp(g, 0, 1) * 255);
                pixels[i * 4 + 2] = (byte)Math.Floor(Math.Clamp(r, 0, 1) * 255);
                pixels[i * 4 + 3] = (byte)Math.Round(Math.Clamp(_a[i] * scale, 0, 1) * 255);
            }
            var bitmap = BitmapSource.Create(N, N, 96, 96, PixelFormats.Pbgra32, null, pixels, N * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }

    /// <summary>Поверхность под самым светлым пикселем плитки (premultiplied: цвет и есть добавка света).</summary>
    internal static Color Brightest(BitmapSource tile, Color surface)
    {
        var pixels = new byte[tile.PixelWidth * tile.PixelHeight * 4];
        tile.CopyPixels(pixels, tile.PixelWidth * 4, 0);
        Color best = surface;
        for (int at = 0; at < pixels.Length; at += 4)
        {
            var lit = Color.FromRgb((byte)Math.Min(255, surface.R + pixels[at + 2]), (byte)Math.Min(255, surface.G + pixels[at + 1]), (byte)Math.Min(255, surface.B + pixels[at]));
            if (Luma(lit) > Luma(best)) best = lit;
        }
        return best;
    }

    static double Smooth(double from, double to, double x)
    {
        double t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    const double Tau = 2 * Math.PI;
    static double Wave(double cycles, double at) => Math.Sin(Tau * cycles * at / EdgeSize);

    /// <summary>Гладкий шум 0…1 с периодом плитки: cells узлов на сторону.</summary>
    static double Noise(double x, double y, int cells, int seed)
    {
        double fx = x / EdgeSize * cells, fy = y / EdgeSize * cells;
        int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
        double tx = fx - ix, ty = fy - iy;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        double H(int i, int j)
        {
            uint h = (uint)((i % cells + cells) % cells) * 374761393u + (uint)((j % cells + cells) % cells) * 668265263u + (uint)seed * 2246822519u;
            h = (h ^ h >> 13) * 1274126177u;
            return ((h ^ h >> 16) & 0xFFFFFF) / (double)0xFFFFFF;
        }
        double top = H(ix, iy) + (H(ix + 1, iy) - H(ix, iy)) * tx, bottom = H(ix, iy + 1) + (H(ix + 1, iy + 1) - H(ix, iy + 1)) * tx;
        return top + (bottom - top) * ty;
    }

    static double Fbm(double x, double y, int cells, int seed, int octaves = 4)
    {
        double sum = 0, amp = 0.5, norm = 0;
        for (int o = 0; o < octaves; o++) { sum += amp * Noise(x, y, cells << o, seed + o); norm += amp; amp *= 0.5; }
        return sum / norm;
    }

    /// <summary>По точке на клетку сетки cells×cells, со сдвигом внутри клетки.</summary>
    static Point[] Seeds(int cells, int seed)
    {
        var dice = new Random(seed);
        double step = (double)EdgeSize / cells;
        return [.. Enumerable.Range(0, cells * cells).Select(i => new Point((i % cells + 0.12 + 0.76 * dice.NextDouble()) * step, (i / cells + 0.12 + 0.76 * dice.NextDouble()) * step))];
    }

    /// <summary>Ближайшая точка с заворотом плитки: её номер, расстояния до первой и второй, смещение от неё.</summary>
    static (int Index, double First, double Second, double Dx, double Dy) Nearest(double x, double y, int cells, Point[] seeds)
    {
        double step = (double)EdgeSize / cells, first = double.MaxValue, second = double.MaxValue, nx = 0, ny = 0;
        int cx = (int)Math.Floor(x / step), cy = (int)Math.Floor(y / step), near = 0;
        for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int gx = cx + ox, gy = cy + oy, index = (gy % cells + cells) % cells * cells + (gx % cells + cells) % cells;
                double dx = x - (seeds[index].X + Math.Floor(gx / (double)cells) * EdgeSize), dy = y - (seeds[index].Y + Math.Floor(gy / (double)cells) * EdgeSize);
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < first) { second = first; first = d; (near, nx, ny) = (index, dx, dy); }
                else if (d < second) second = d;
            }
        return (near, first, second, nx, ny);
    }

    static uint Hue(double hue)
    {
        double h = (hue % 1 + 1) % 1 * 6, f = h - Math.Floor(h);
        (double r, double g, double b) = (int)h switch { 0 => (1.0, f, 0.0), 1 => (1 - f, 1.0, 0.0), 2 => (0.0, 1.0, f), 3 => (0.0, 1 - f, 1.0), 4 => (f, 0.0, 1.0), _ => (1.0, 0.0, 1 - f) };
        uint C(double v) => (uint)Math.Round((0.45 + 0.55 * v) * 255); // пастель: радужно, но не кислотно
        return C(r) << 16 | C(g) << 8 | C(b);
    }

    /// <summary>Океан: слои волн — гребень с бликом, под ним светлая толща, над ним тень, по гребням пена; редкие искры на воде.</summary>
    static BitmapSource OceanEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        var dice = new Random(3);
        for (int layer = 0; layer < 8; layer++)
        {
            double baseY = layer * EdgeSize / 8.0 + dice.NextDouble() * 18, amp = 5 + dice.NextDouble() * 8, ripple = 1.5 + dice.NextDouble() * 2.5;
            int swell = 2 + dice.Next(3), chop = 6 + dice.Next(5);
            double phase = dice.NextDouble() * Tau, phase2 = dice.NextDouble() * Tau;
            double Crest(double x) => baseY + amp * Math.Sin(Tau * swell * x / EdgeSize + phase) + ripple * Math.Sin(Tau * chop * x / EdgeSize + phase2);
            for (int x = 0; x < EdgeSize; x++)
            {
                double crest = Crest(x + 0.5);
                for (int dy = -3; dy < 30; dy++)
                {
                    int y = (int)Math.Floor(crest) + dy;
                    double d = y + 0.5 - crest;
                    if (d < 0) canvas.Put(x, y, 0, 0.22 * (1 + d / 3));
                    else canvas.Put(x, y, 0x7FE3F0, 0.15 * Math.Pow(1 - d / 30, 2.2));
                    if (d is >= 0 and < 1.4) canvas.Put(x, y, 0xC8F6FF, 0.5 * (1 - d / 1.4));
                }
            }
            for (int foam = 0; foam < 34; foam++)
            {
                double x = dice.NextDouble() * EdgeSize;
                canvas.Dot(x, Crest(x) + 1.5 + dice.NextDouble() * 3, 1.2 + dice.NextDouble() * 1.8, 0xE9FFFF, 0.4 + dice.NextDouble() * 0.3);
            }
        }
        for (int glint = 0; glint < 50; glint++) canvas.Dot(dice.NextDouble() * EdgeSize, dice.NextDouble() * EdgeSize, 1.4, 0xFFFFFF, 0.55);
        return canvas.Bake(0.34);
    }

    static readonly int[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    /// <summary>Пиксель: облака из клеток 8 px с дизерингом Байера и бегущие пакеты — строчка клеток, светлеющая к голове.</summary>
    static BitmapSource PixelEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        const int cell = 8, count = EdgeSize / cell;
        for (int cy = 0; cy < count; cy++)
            for (int cx = 0; cx < count; cx++)
            {
                double v = Fbm(cx * cell, cy * cell, 4, 11, 3), threshold = (Bayer[cy % 4 * 4 + cx % 4] + 0.5) / 16;
                if (v * 1.5 - 0.35 > threshold) canvas.Rect(cx * cell + 1, cy * cell + 1, cell - 2, cell - 2, 0x3FD3F2, v > 0.6 ? 0.26 : 0.12);
            }
        var dice = new Random(5);
        for (int packet = 0; packet < 16; packet++)
        {
            int row = dice.Next(count), start = dice.Next(count), length = 3 + dice.Next(5);
            for (int i = 0; i < length; i++)
                canvas.Rect((start + i) * cell + 1, row * cell + 1, cell - 2, cell - 2, i == length - 1 ? 0xFFFFFFu : 0xBFF0FBu, 0.15 + 0.55 * (i + 1) / length);
        }
        return canvas.Bake(0.4);
    }

    /// <summary>Витраж: стёкла разных цветов, свет падает на каждое по-своему; между ними толстый тёмный свинец с золотой жилкой.</summary>
    static BitmapSource GlassEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        const int cells = 7;
        var seeds = Seeds(cells, 17);
        var dice = new Random(17);
        uint[] panes = [0xD43A5C, 0x3A6CE8, 0xF6BC48, 0x2FB386, 0xFF8A3A, 0x8A5CE0];
        var colour = seeds.Select(_ => panes[dice.Next(panes.Length)]).ToArray();
        var tilt = seeds.Select(_ => (dice.NextDouble() * 2 - 1, dice.NextDouble() * 2 - 1)).ToArray();
        double step = (double)EdgeSize / cells;
        canvas.ForEach((x, y) =>
        {
            double wx = x + 7 * Wave(2, y + x), wy = y + 6 * Wave(2, x - y);
            var (i, first, second, dx, dy) = Nearest(wx, wy, cells, seeds);
            double seam = second - first;
            if (seam < 1.1) canvas.Put(x, y, 0xF5D27A, 0.42 * (1 - seam / 1.1));
            else if (seam < 5) canvas.Put(x, y, 0, 0.62 * Math.Min(1, 5 - seam));
            else canvas.Put(x, y, colour[i], Math.Clamp(0.13 + 0.1 * (dx * tilt[i].Item1 + dy * tilt[i].Item2) / step, 0.03, 0.24));
        });
        return canvas.Bake(0.62);
    }

    /// <summary>Плазма: фиолетовая мгла, сквозь неё изогнутые потоки — розовое тело и почти белая жила.</summary>
    static BitmapSource PlasmaEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) =>
        {
            canvas.Put(x, y, 0x8B5CF6, 0.18 * Smooth(0.42, 0.75, Fbm(x, y, 3, 21)));
            foreach (var (cycles, seed, body) in new[] { (4.0, 22, 0xD648ADu), (3.0, 23, 0xF59ADAu) })
            {
                double v = cycles * y / EdgeSize + 1.7 * Fbm(x, y, 2, seed, 3) + 0.2 * Wave(2, x), f = Math.Abs(v - Math.Round(v));
                canvas.Put(x, y, body, 0.32 * Math.Pow(Math.Max(0, 1 - f / 0.07), 2));
                canvas.Put(x, y, 0xFFE5FA, 0.6 * Math.Max(0, 1 - f / 0.012));
            }
        });
        return canvas.Bake(0.42);
    }

    /// <summary>Шторм: клубы туч со светлыми макушками и тёмным низом; молнии с ветками — ореол, тело и белая сердцевина.</summary>
    static BitmapSource StormEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) =>
        {
            double n = Fbm(x, y, 3, 31, 5), lit = Math.Clamp((Fbm(x, y + 5, 3, 31, 5) - n) * -22, -1, 1), cloud = Smooth(0.4, 0.58, n);
            canvas.Put(x, y, 0x5D74B0, 0.12 * cloud);
            if (lit > 0) canvas.Put(x, y, 0xAAC4FF, 0.26 * lit * cloud);
            else canvas.Put(x, y, 0, 0.36 * -lit * cloud);
        });
        var dice = new Random(32);
        void Bolt(double x, double y, double angle, int steps, double width)
        {
            var points = new List<Point> { new(x, y) };
            for (int s = 0; s < steps; s++)
            {
                angle += (dice.NextDouble() - 0.5) * 0.9;
                angle = Math.Clamp(angle, 0.5, Math.PI - 0.5);
                x += Math.Cos(angle) * (9 + dice.NextDouble() * 9); y += Math.Sin(angle) * (9 + dice.NextDouble() * 9);
                points.Add(new(x, y));
                if (steps > 6 && dice.NextDouble() < 0.18) Bolt(x, y, angle + (dice.NextDouble() < 0.5 ? -0.7 : 0.7), steps / 3, width * 0.6);
            }
            canvas.Stroke(points, 7 * width, 0x6D8AE6, 0.14);
            canvas.Stroke(points, 2.4 * width, 0xAAC4FF, 0.4);
            canvas.Stroke(points, 0.9 * width, 0xE5EBFF, 0.85);
        }
        // Левый край плитки — всегда левый край панели: две молнии там видны при любой ширине, остальные — где выпадут.
        for (int bolt = 0; bolt < 5; bolt++) Bolt(bolt < 2 ? 6 + dice.NextDouble() * 14 : dice.NextDouble() * EdgeSize, bolt < 2 ? bolt * 250 + dice.NextDouble() * 60 : dice.NextDouble() * EdgeSize, Math.PI / 2, 14, 1);
        return canvas.Bake(0.44);
    }

    /// <summary>Лава: тёмная корка плитами, между ними раскалённые трещины — жёлтая сердцевина, оранжевый жар и угли вокруг.</summary>
    static BitmapSource LavaEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        const int cells = 6;
        var seeds = Seeds(cells, 41);
        canvas.ForEach((x, y) =>
        {
            double wx = x + 10 * Wave(3, y), wy = y + 9 * Wave(2, x);
            var (_, first, second, _, _) = Nearest(wx, wy, cells, seeds);
            double seam = second - first;
            canvas.Put(x, y, 0, 0.3 * Fbm(x, y, 8, 42, 3));
            if (seam < 12) canvas.Put(x, y, 0xFF4A12, 0.24 * Math.Pow(1 - seam / 12, 2));
            if (seam < 3.4) canvas.Put(x, y, 0xFF8A1E, 0.5 * (1 - seam / 3.4));
            if (seam < 1.2) canvas.Put(x, y, 0xFFE2A0, 0.65 * (1 - seam / 1.2));
        });
        return canvas.Bake(0.46);
    }

    /// <summary>Глитч: строки развёртки, полосы сбитого сигнала голубым и малиновым со сдвигом, мелкие битые блоки.</summary>
    static BitmapSource GlitchEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        for (int y = 0; y < EdgeSize; y += 3) canvas.Rect(0, y, EdgeSize, 1, 0, 0.16);
        var dice = new Random(7);
        for (int band = 0; band < 30; band++)
        {
            int y = dice.Next(EdgeSize), height = 1 + dice.Next(9), x = dice.Next(EdgeSize), width = 40 + dice.Next(260), shift = 3 + dice.Next(6);
            canvas.Rect(x, y, width, height, 0x00E5FF, 0.19);
            canvas.Rect(x + shift, y + 1, width, height, 0xFF2BD6, 0.19);
            if (dice.NextDouble() < 0.4) canvas.Rect(x + shift / 2, y + height / 2, width / 2, 1, 0xF3FDFF, 0.5);
        }
        for (int block = 0; block < 40; block++)
        {
            int size = 3 + dice.Next(9);
            canvas.Rect(dice.Next(EdgeSize), dice.Next(EdgeSize), size, size, block % 2 == 0 ? 0x00E5FFu : 0xFF2BD6u, 0.3);
        }
        return canvas.Bake(0.4);
    }

    /// <summary>Аврора: волнистые складки занавеса с тонкими лучами, цвет плывёт от зелёного к голубому и лиловому; звёзды.</summary>
    static BitmapSource AuroraEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) =>
        {
            double fold = Math.Sin(Tau * (7.0 * x / EdgeSize + 1.4 * (Fbm(x, y, 2, 51, 2) - 0.5) + 0.25 * Wave(1, y) / Tau));
            double streak = Math.Pow(0.5 + 0.5 * fold, 6), rays = Math.Pow(0.5 + 0.5 * Wave(48, x + 9 * Wave(2, y)), 14);
            double bright = Smooth(0.3, 0.7, Noise(x * 4, y, 3, 52));
            double t = 0.5 + 0.5 * Wave(1, y);
            uint colour = t < 0.5 ? Mix(0x2DFFB0, 0x38BDF8, t * 2) : Mix(0x38BDF8, 0xA078FF, (t - 0.5) * 2);
            canvas.Put(x, y, colour, (0.34 * streak + 0.16 * rays) * bright);
        });
        var dice = new Random(53);
        for (int star = 0; star < 70; star++) canvas.Dot(dice.NextDouble() * EdgeSize, dice.NextDouble() * EdgeSize, 1.2, 0xFFFFFF, 0.6);
        return canvas.Bake(0.38);
    }

    /// <summary>Ритуал: гранатовые пластины доспеха с заклёпками, светлой верхней кромкой и тенью снизу; шёлковые складки; круглые печати.</summary>
    static BitmapSource RitualEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        const int wide = 64, tall = 32; // пластина вдвое шире высоты, ряды со сдвигом в полпластины — ламеллярный доспех, не кирпич
        canvas.ForEach((x, y) =>
        {
            int row = y / tall, lx = (x + row % 2 * wide / 2) % wide, ly = y % tall;
            canvas.Put(x, y, 0xFF8EA5, 0.06 * Math.Pow(0.5 + 0.5 * Wave(1, 3 * x + 2 * y), 3));
            double side = Math.Abs(lx - wide / 2.0) - (wide / 2.0 - 6), round = side > 0 ? 6 - Math.Sqrt(Math.Max(0, 36 - side * side)) : 0; // скруглённые нижние углы
            if (lx < 1 || ly > tall - 2 - round) { canvas.Put(x, y, 0, 0.32); return; }
            canvas.Put(x, y, 0xE21C53, 0.09 - 0.07 * ly / tall);
            if (ly is 1 or 2) canvas.Put(x, y, 0xFF9EB7, 0.26);
            if (ly >= tall - 7) canvas.Put(x, y, 0, 0.04 * (ly - tall + 8));
        });
        for (int row = 0; row < EdgeSize / tall; row++)
            for (int col = 0; col < EdgeSize / wide; col++)
                canvas.Dot(col * wide + wide / 2 - row % 2 * wide / 2, row * tall + 7, 1.6, 0xFFC2CF, 0.5);
        var dice = new Random(61);
        for (int seal = 0; seal < 5; seal++)
        {
            double cx = dice.NextDouble() * EdgeSize, cy = dice.NextDouble() * EdgeSize, turn = dice.NextDouble() * Tau;
            canvas.Dot(cx, cy, 30, 0, 0.6);
            Point[] Ring(double r) => [.. Enumerable.Range(0, 49).Select(i => new Point(cx + r * Math.Cos(Tau * i / 48), cy + r * Math.Sin(Tau * i / 48)))];
            canvas.Stroke(Ring(22), 1.6, 0xFF9EB7, 0.5);
            canvas.Stroke(Ring(16), 1, 0xFF8EA5, 0.35);
            canvas.Stroke([.. Enumerable.Range(0, 4).Select(i => new Point(cx + 13 * Math.Cos(turn + Tau * i / 3), cy + 13 * Math.Sin(turn + Tau * i / 3)))], 1.2, 0xFFC2CF, 0.45);
        }
        return canvas.Bake(0.62);
    }

    /// <summary>Феррожидкость: ежи чёрных игл из тёмной капли, по светлому боку игл — бензиновая плёнка; едва заметные радужные разводы.</summary>
    static BitmapSource FerroEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) => canvas.Put(x, y, Hue(Fbm(x, y, 2, 71, 3) * 1.6), 0.07 * Smooth(0.45, 0.7, Fbm(x, y, 3, 72, 3))));
        var dice = new Random(73);
        uint[] film = [0x3FE0D4, 0xB08CFF, 0xFFD27A, 0x6FB8FF];
        for (int cluster = 0; cluster < 9; cluster++)
        {
            double cx = dice.NextDouble() * EdgeSize, cy = dice.NextDouble() * EdgeSize;
            canvas.Dot(cx, cy, 16, 0, 0.75);
            int spikes = 14 + dice.Next(9);
            for (int s = 0; s < spikes; s++)
            {
                double angle = Tau * s / spikes + (dice.NextDouble() - 0.5) * 0.3;
                canvas.Spike(cx, cy, angle, 18 + dice.NextDouble() * 30, 5 + dice.NextDouble() * 2, film[(int)((angle / Tau + 1) * film.Length) % film.Length]);
            }
            canvas.Dot(cx - 3, cy - 3, 4, 0xF4FBFF, 0.35);
        }
        return canvas.Bake(0.75);
    }

    /// <summary>Солнечный ветер: петли протуберанцев — оранжевый ореол, золотое тело, светлая жила; искры по петлям; тёплая дымка.</summary>
    static BitmapSource SolarWindEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) => canvas.Put(x, y, 0xFF8014, 0.09 * Smooth(0.45, 0.75, Fbm(x, y, 3, 81))));
        var dice = new Random(82);
        for (int arc = 0; arc < 16; arc++)
        {
            double bx = dice.NextDouble() * EdgeSize, by = dice.NextDouble() * EdgeSize, width = 40 + dice.NextDouble() * 110, height = 25 + dice.NextDouble() * 70;
            double wobble = dice.NextDouble() * Tau;
            var points = Enumerable.Range(0, 41).Select(i => i * Math.PI / 40)
                .Select(t => new Point(bx + width / 2 * (1 - Math.Cos(t)) + 3 * Math.Sin(3 * t + wobble), by - height * Math.Sin(t))).ToList();
            canvas.Stroke(points, 9, 0xFF8014, 0.16);
            canvas.Stroke(points, 3.2, 0xFFC239, 0.42);
            canvas.Stroke(points, 1, 0xFFF5BA, 0.6);
            for (int spark = 0; spark < 6; spark++)
            {
                var p = points[dice.Next(points.Count)];
                canvas.Dot(p.X + (dice.NextDouble() - 0.5) * 14, p.Y + (dice.NextDouble() - 0.5) * 14, 1.6, 0xFFF5BA, 0.6);
            }
        }
        return canvas.Bake(0.46);
    }

    /// <summary>Галактика: туманности лиловым и розовым, тёмные пылевые полосы, россыпь звёзд и несколько ярких с лучами.</summary>
    static BitmapSource GalaxyEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) =>
        {
            canvas.Put(x, y, 0x8A5FCF, 0.34 * Smooth(0.4, 0.75, Fbm(x, y, 3, 61, 5)));
            canvas.Put(x, y, 0xFF9AD5, 0.26 * Smooth(0.5, 0.8, Fbm(x, y, 4, 62, 5)));
            double lane = Math.Abs(Fbm(x, y, 2, 63, 4) - 0.5);
            if (lane < 0.03) canvas.Put(x, y, 0, 0.42 * (1 - lane / 0.03));
        });
        var dice = new Random(64);
        for (int star = 0; star < 320; star++) canvas.Dot(dice.NextDouble() * EdgeSize, dice.NextDouble() * EdgeSize, 1.1 + dice.NextDouble() * 0.9, 0xFFFFFF, 0.45 + dice.NextDouble() * 0.5);
        for (int star = 0; star < 12; star++)
        {
            double x = dice.NextDouble() * EdgeSize, y = dice.NextDouble() * EdgeSize;
            canvas.Dot(x, y, 3, 0xF6ECFF, 0.85);
            canvas.Stroke([new(x - 8, y), new(x + 8, y)], 0.8, 0xF6ECFF, 0.5);
            canvas.Stroke([new(x, y - 8), new(x, y + 8)], 0.8, 0xF6ECFF, 0.5);
        }
        return canvas.Bake(0.44);
    }

    /// <summary>Душа: алмазная решётка по диагоналям — светлые узлы, грани ромбов наклонены к свету; по решётке бегут бирюзовые волны.</summary>
    static BitmapSource SoulEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        const int cell = 32;
        var dice = new Random(91);
        var shade = Enumerable.Range(0, 32 * 32).Select(_ => dice.NextDouble() * 2 - 1).ToArray();
        canvas.ForEach((x, y) =>
        {
            int u = ((x + y) % cell + cell) % cell, v = ((x - y) % cell + cell) % cell;
            double du = Math.Min(u, cell - u) / Math.Sqrt(2), dv = Math.Min(v, cell - v) / Math.Sqrt(2);
            double wave = 0.5 + 0.5 * Math.Sin(Tau * (2.0 * y / EdgeSize + 0.3 * Wave(1, x)));
            int facet = ((x + y) / cell & 31) * 32 + ((x - y + EdgeSize) / cell & 31);
            double tilt = shade[facet];
            canvas.Put(x, y, tilt > 0 ? 0x7FF0D6u : 0u, 0.07 * Math.Abs(tilt));
            canvas.Put(x, y, 0x2FC4A6, 0.1 * Math.Pow(wave, 4));
            double line = Math.Max(0, 1 - Math.Min(du, dv) / 1.1);
            canvas.Put(x, y, 0x5FE0C4, 0.32 * line * (0.35 + 0.65 * wave));
            double node = Math.Max(du, dv);
            if (node < 2.6) canvas.Put(x, y, 0xD6FFF5, 0.6 * (1 - node / 2.6));
        });
        return canvas.Bake(0.42);
    }

    /// <summary>Призма: низкополигональные грани — каждая своим наклоном к свету, тонкие светлые рёбра; по диагонали идёт радужный блик.</summary>
    static BitmapSource PrismEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        const int cells = 8;
        double step = (double)EdgeSize / cells;
        var dice = new Random(101);
        var jitter = Enumerable.Range(0, cells * cells).Select(_ => new Vector((dice.NextDouble() - 0.5) * step * 0.45, (dice.NextDouble() - 0.5) * step * 0.45)).ToArray();
        var tilt = Enumerable.Range(0, cells * cells * 2).Select(_ => dice.NextDouble() * 2 - 1).ToArray();
        Point Vertex(int i, int j) => new Point(i * step, j * step) + jitter[(j % cells + cells) % cells * cells + (i % cells + cells) % cells];
        static double Side(Point a, Point b, Point p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
        static double EdgeDistance(Point a, Point b, Point p) => Math.Abs(Side(a, b, p)) / (b - a).Length;
        canvas.ForEach((x, y) =>
        {
            var p = new Point(x + 0.5, y + 0.5);
            int ci = (int)Math.Floor(p.X / step), cj = (int)Math.Floor(p.Y / step);
            for (int oj = -1; oj <= 1; oj++)
                for (int oi = -1; oi <= 1; oi++)
                {
                    int i = ci + oi, j = cj + oj;
                    Point a = Vertex(i, j), b = Vertex(i + 1, j), c = Vertex(i, j + 1), d = Vertex(i + 1, j + 1);
                    foreach (var (k, t0, t1, t2) in new[] { (0, a, b, d), (1, a, d, c) })
                    {
                        double s0 = Side(t0, t1, p), s1 = Side(t1, t2, p), s2 = Side(t2, t0, p);
                        if (s0 < 0 || s1 < 0 || s2 < 0) continue;
                        double lean = tilt[((j % cells + cells) % cells * cells + (i % cells + cells) % cells) * 2 + k];
                        canvas.Put(x, y, lean > 0 ? 0xD9E7FAu : 0u, (lean > 0 ? 0.17 : 0.24) * Math.Abs(lean));
                        double band = ((x + 2 * y) % EdgeSize - EdgeSize / 2.0) / 120;
                        if (Math.Abs(band) < 1) canvas.Put(x, y, Hue((band + 1) / 2 * 0.8), 0.36 * (1 - band * band) * (lean > 0 ? 1 : 0.45));
                        double edge = Math.Min(EdgeDistance(t0, t1, p), Math.Min(EdgeDistance(t1, t2, p), EdgeDistance(t2, t0, p)));
                        if (edge < 1) canvas.Put(x, y, 0xFFFFFF, 0.24 * (1 - edge));
                        return;
                    }
                }
        });
        return canvas.Bake(0.4);
    }

    /// <summary>Квазар: глубокий космос, по нему спиралью закручиваются струи газа, нагретые от индиго через пурпур к оранжевому; линзированные звёзды-дуги.</summary>
    static BitmapSource QuasarEdge(PlayerSkin skin)
    {
        var canvas = new EdgeCanvas(skin);
        canvas.ForEach((x, y) =>
        {
            canvas.Put(x, y, 0x5B3FD0, 0.12 * Smooth(0.5, 0.8, Fbm(x, y, 3, 131, 4)));
            // Струи: дуги окружностей с центрами за краями плитки, толщина дрожит шумом; цвет — по тепловой шкале газа плеера
            foreach (var (cx, cy, r, seed, heat) in new[] { (-60.0, 560.0, 420.0, 132, 0x5B3FD0u), (600.0, -40.0, 360.0, 133, 0xC04AA8u), (256.0, 900.0, 520.0, 134, 0xFF7A34u) })
            {
                double dx = x - cx, dy = y - cy, d = Math.Abs(Math.Sqrt(dx * dx + dy * dy) - r) / (6 + 10 * Fbm(x, y, 3, seed, 3));
                canvas.Put(x, y, heat, 0.32 * Math.Exp(-d * d * 0.5));
                canvas.Put(x, y, 0xFFCF8A, 0.5 * Math.Max(0, 1 - d * 2.5));
            }
        });
        var dice = new Random(135);
        for (int star = 0; star < 160; star++) canvas.Dot(dice.NextDouble() * EdgeSize, dice.NextDouble() * EdgeSize, 0.9 + dice.NextDouble() * 0.8, 0xC9D4FF, 0.3 + dice.NextDouble() * 0.5);
        for (int lens = 0; lens < 14; lens++)
        {
            double x = dice.NextDouble() * EdgeSize, y = dice.NextDouble() * EdgeSize, angle = dice.NextDouble() * Math.PI;
            canvas.Stroke([new(x - 7 * Math.Cos(angle), y - 7 * Math.Sin(angle)), new(x + 7 * Math.Cos(angle), y + 7 * Math.Sin(angle))], 1.4, 0xEEF2FF, 0.45);
        }
        return canvas.Bake(0.46);
    }

    // Живые слои: только то, что движется поверх кромки. Плитка без шва, как у кромки; предел яркости — от светлейшего места кромки.

    static BitmapSource RitualLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        canvas.ForEach((x, y) => canvas.Put(x, y, 0xFFB3C4, 0.16 * Math.Pow(Math.Max(0, Wave(2, x + y)), 12)));
        return canvas.Bake(0.2);
    }

    static BitmapSource FerroLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        canvas.ForEach((x, y) => canvas.Put(x, y, Hue(Fbm(x, y, 2, 141, 3) * 2), 0.14 * Smooth(0.55, 0.75, Fbm(x, y, 3, 142, 3))));
        return canvas.Bake(0.16);
    }

    static BitmapSource SolarWindLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        var dice = new Random(151);
        for (int spark = 0; spark < 70; spark++)
        {
            double x = dice.NextDouble() * EdgeSize, y = dice.NextDouble() * EdgeSize;
            canvas.Stroke([new(x, y), new(x - 1, y + 6 + dice.NextDouble() * 8)], 1.4, 0xFF8014, 0.3); // хвост вниз: искра летит вверх
            canvas.Dot(x, y, 1.8, 0xFFF5BA, 0.75);
        }
        return canvas.Bake(0.6);
    }

    static BitmapSource CryosphereLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        var dice = new Random(161);
        for (int glint = 0; glint < 40; glint++)
        {
            double x = dice.NextDouble() * EdgeSize, y = dice.NextDouble() * EdgeSize, size = 3 + dice.NextDouble() * 4;
            canvas.Dot(x, y, 2, 0xF0FDFF, 0.8);
            canvas.Stroke([new(x - size, y), new(x + size, y)], 0.8, 0xA0EFFF, 0.6);
            canvas.Stroke([new(x, y - size), new(x, y + size)], 0.8, 0xA0EFFF, 0.6);
        }
        return canvas.Bake(0.7);
    }

    static BitmapSource GalaxyLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        var dice = new Random(171);
        for (int star = 0; star < 140; star++) canvas.Dot(dice.NextDouble() * EdgeSize, dice.NextDouble() * EdgeSize, 1 + dice.NextDouble() * 1.2, dice.NextDouble() < 0.3 ? 0xFFC8EAu : 0xF6ECFFu, 0.5 + dice.NextDouble() * 0.4);
        return canvas.Bake(0.8);
    }

    static BitmapSource SoulLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        canvas.ForEach((x, y) => canvas.Put(x, y, 0x5FE0C4, 0.2 * Math.Pow(Math.Max(0, Math.Sin(Tau * (3.0 * y / EdgeSize + 0.25 * Wave(2, x) / Tau))), 16)));
        return canvas.Bake(0.22);
    }

    static BitmapSource PrismLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        canvas.ForEach((x, y) =>
        {
            double band = ((x + 2 * y) % EdgeSize - EdgeSize / 2.0) / 60;
            if (Math.Abs(band) < 1) canvas.Put(x, y, Hue((band + 1) / 2 * 0.85), 0.3 * (1 - band * band));
        });
        return canvas.Bake(0.32);
    }

    static BitmapSource QuasarLive(PlayerSkin skin, BitmapSource under)
    {
        var canvas = new EdgeCanvas(skin, under);
        var dice = new Random(201);
        for (int star = 0; star < 90; star++)
        {
            double x = dice.NextDouble() * EdgeSize, y = dice.NextDouble() * EdgeSize;
            canvas.Stroke([new(x, y), new(x - 6, y + 6)], 1, 0xFF7A34, 0.3); // звезду растягивает в квазар
            canvas.Dot(x, y, 1.4, 0xEEF2FF, 0.8);
        }
        return canvas.Bake(0.7);
    }
}
