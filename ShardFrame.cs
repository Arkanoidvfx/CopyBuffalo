using System.Windows;
using System.Windows.Media;

namespace ArkCopyBuffer;

/// <summary>
/// Рамка скина: пластины вокруг панели (у скинов плеера — детали их мотива, иначе каменные осколки). Панель несут — задние отрываются и летят следом, в щелях виден свет, сыплются искры;
/// тянут край — его пластины встают дыбом, соседние расходятся. Остановились — защёлкиваются без качания, каждая в свой черёд.
/// Лежит в окне пламени, поверх него; в покое кадров не тратит. Стороны: 0 слева, 1 сверху, 2 справа, 3 снизу.
/// </summary>
sealed class ShardFrame : FrameworkElement
{
    const double Corner = 14, Pitch = 62, Reach = 24; // угол без обычных пластин, средняя длина пластины, дальше она не отлетает
    const int SparkCount = 8;

    sealed class Shard
    {
        public required int Side;
        public required bool Angle;                       // угловая: стоит на стыке Side и следующей по часовой
        public required double T, Length, Height, Mass, Chance;
        public Vector Offset, Speed;
        public double Turn, TurnSpeed;
        public readonly DrawingVisual Body = new(), Crack = new();
        public readonly MatrixTransform Place = new();
        public readonly ScaleTransform Grow = new(1, 1);
    }

    sealed class Spark
    {
        public Vector At, Speed;
        public double Life, Span, Turn;
        public readonly DrawingVisual Body = new();
        public readonly MatrixTransform Place = new();
    }

    readonly ContainerVisual _cracks = new(), _bodies = new(), _sparks = new();
    readonly List<Shard> _shards = [];
    readonly List<Spark> _pool = [];
    readonly Random _random = new(7);
    Color _surface, _glow, _deep, _hot;
    SkinKind _kind;
    Size _built;
    double _emit;
    bool _held; // панель тянут: число пластин не меняется, они расходятся

    public ShardFrame()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        AddVisualChild(_cracks);
        AddVisualChild(_bodies);
        AddVisualChild(_sparks);
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _cracks, 1 => _bodies, _ => _sparks };

    internal int Count => _shards.Count;
    internal IEnumerable<(int Side, bool Angle, Vector Offset, double Turn)> State => _shards.Select(s => (s.Side, s.Angle, s.Offset, s.Turn));
    internal int FlyingSparks => _pool.Count(s => s.Life < s.Span);
    public bool Resting => _shards.All(s => s.Offset.Length < 0.15 && s.Speed.Length < 2 && Math.Abs(s.Turn) < 0.3 && Math.Abs(s.TurnSpeed) < 4) && FlyingSparks == 0;

    /// <summary>У скинов плеера свои детали рамки (волны, иглы, руны…) в цветах их пламени; у темы Windows и Обсидиана — осколки.</summary>
    public void Paint(Color surface, Color glow, SkinKind kind = SkinKind.None)
    {
        if (surface == _surface && glow == _glow && kind == _kind) return;
        (_surface, _glow, _kind) = (surface, glow, kind);
        var flame = Skin.Of(kind)?.Flame;
        (_deep, _hot) = flame == null ? (glow, glow) : (Rgb(flame[0]), Rgb(flame[2]));
        foreach (var shard in _shards) Draw(shard);
        foreach (var spark in _pool) Draw(spark);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (!_held) Build(size);
        PlaceAll(size);
        return size;
    }

    static double Along(int side, Size size) => Math.Max(0, (side is 1 or 3 ? size.Width : size.Height) - 2 * Corner);

    /// <summary>Пластины одной стороны при том же числе остаются теми же; новые вырастают на месте.</summary>
    void Build(Size size)
    {
        if (size == _built || size.Width < 60 || size.Height < 60) return;
        bool first = _built == default;
        _built = size;
        for (int side = 0; side < 4; side++)
        {
            int want = Math.Max(1, (int)Math.Round(Along(side, size) / Pitch));
            var now = _shards.Where(s => s.Side == side && !s.Angle).ToList();
            if (now.Count == want) continue;
            foreach (var old in now) Discard(old);
            var dice = new Random(31 * (side + 1));
            var cuts = new double[want + 1]; // неровные куски: длинные рядом с короткими
            for (int i = 0; i < want; i++) cuts[i + 1] = cuts[i] + 0.45 + 1.1 * dice.NextDouble();
            double whole = cuts[want];
            for (int i = 0; i <= want; i++) cuts[i] /= whole;
            for (int i = 0; i < want; i++)
            {
                double share = cuts[i + 1] - cuts[i], t = (cuts[i] + cuts[i + 1]) / 2, near = Math.Pow(Math.Abs(t - 0.5) * 2, 3); // к углам пластины выше
                var shard = new Shard { Side = side, Angle = false, T = t, Length = Math.Max(6, share * Along(side, size) - 1.6), Height = 1.5 + 1.3 * near + 0.8 * dice.NextDouble(), Mass = 0.7 + 0.9 * dice.NextDouble(), Chance = dice.NextDouble() };
                Keep(shard);
                if (!first && i >= now.Count) Appear(shard);
            }
        }
        if (first)
            for (int side = 0; side < 4; side++)
                Keep(new Shard { Side = side, Angle = true, T = 0, Length = 24, Height = 6.5, Mass = 1.5, Chance = 0.5 });
    }

    static void Appear(Shard shard)
    {
        Motion.To(shard.Grow, ScaleTransform.ScaleXProperty, 1, Motion.Slow / 2, from: 0);
        Motion.To(shard.Grow, ScaleTransform.ScaleYProperty, 1, Motion.Slow / 2, from: 0);
    }

    void Keep(Shard shard)
    {
        shard.Body.Transform = new TransformGroup { Children = { shard.Grow, shard.Place } };
        shard.Crack.Opacity = 0;
        Draw(shard);
        _shards.Add(shard);
        _bodies.Children.Add(shard.Body);
        _cracks.Children.Add(shard.Crack);
    }

    void Discard(Shard shard)
    {
        _shards.Remove(shard);
        _bodies.Children.Remove(shard.Body);
        _cracks.Children.Remove(shard.Crack);
    }

    static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    static SolidColorBrush Solid(Color color, double alpha = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(255 * alpha), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    static StreamGeometry Shape(bool closed, params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], closed, closed);
            path.PolyLineTo(points[1..], true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Ось X вдоль стороны по часовой, наружу — вверх. Угловые пластины у всех скинов — осколки: держат углы.</summary>
    void Draw(Shard shard)
    {
        if (_glow == default) return;
        using (var dc = shard.Body.RenderOpen())
            if (shard.Angle || Skin.Of(_kind) == null) DrawShard(dc, shard);
            else DrawPiece(dc, shard);
        using (var dc = shard.Crack.RenderOpen())
        {
            if (shard.Angle) return;
            double w = shard.Length / 2;
            dc.DrawRectangle(Fade(0.07), null, new Rect(-w - 6, -4, 2 * w + 12, 6));
            dc.DrawRectangle(Fade(0.4), null, new Rect(-w - 3, -0.7, 2 * w + 6, 1.2));
        }

        LinearGradientBrush Fade(double alpha) // свет в щели мягко гаснет к краям пластины, а не рубится полосками
        {
            Color on = Color.FromArgb((byte)(255 * alpha), _glow.R, _glow.G, _glow.B), off = Color.FromArgb(0, _glow.R, _glow.G, _glow.B);
            var brush = new LinearGradientBrush([new(off, 0), new(on, 0.3), new(on, 0.7), new(off, 1)], 0);
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>Скошенная каменная плита: две грани разной яркости и светлая кромка.</summary>
    void DrawShard(DrawingContext dc, Shard shard)
    {
        double w = shard.Length / 2, h = shard.Height, cut = Math.Min(w * 0.7, 3 + 7 * shard.Chance), other = Math.Min(w * 0.6, 3 + 6 * (1 - shard.Chance)), peak = -w + cut + (2 * w - cut - other) * (0.2 + 0.6 * shard.Chance);
        // Скошенная плита: тёмная передняя грань и светлая фаска сверху с изломом.
        Point[] rim = [new(-w, 1.5), new(-w + cut, -h * 0.8), new(peak, -h), new(w - other, -h * 0.62), new(w, 1.5)];
        Point[] step = [new(-w + cut * 0.75, -h * 0.28), new(peak, -h * 0.5), new(w - other * 0.75, -h * 0.2)];
        if (shard.Angle)
        {
            rim = [new(-w, 10.5), new(-w * 0.5, -1.5), new(0, -h), new(w * 0.5, -1.5), new(w, 10.5), new(w * 0.55, 6.5), new(0, 2.5), new(-w * 0.55, 6.5)]; // изнутри вырезан по скруглению панели
            step = [new(-w * 0.42, 1.5), new(0, -h * 0.3), new(w * 0.42, 1.5)];
        }
        bool dark = _surface.R + _surface.G + _surface.B < 384;
        Color front = Mix(Mix(_surface, dark ? Colors.Black : Colors.White, 0.38), _glow, 0.05), bevel = Mix(_surface, _glow, dark ? 0.09 : 0.14), far = Mix(_surface, _glow, dark ? 0.04 : 0.2);
        var edge = new Pen(Solid(_glow, dark ? 0.16 : 0.28), 0.6) { LineJoin = PenLineJoin.Round };
        var light = new Pen(Solid(Colors.White, dark ? 0.09 : 0.5), 0.6);
        edge.Freeze();
        light.Freeze();
        dc.DrawGeometry(Solid(front), null, Shape(true, rim));
        if (shard.Angle) // клинок из двух граней до внутреннего угла
        {
            dc.DrawGeometry(Solid(bevel), null, Shape(true, rim[0], rim[1], rim[2], step[1]));
            dc.DrawGeometry(Solid(far), null, Shape(true, step[1], rim[2], rim[3], rim[4]));
        }
        else
        {
            dc.DrawGeometry(Solid(bevel), null, Shape(true, rim[1], rim[2], step[1], step[0]));
            dc.DrawGeometry(Solid(far), null, Shape(true, rim[2], rim[3], step[2], step[1]));
        }
        dc.DrawGeometry(null, edge, Shape(false, rim[..5]));
        dc.DrawLine(light, rim[1], rim[2]);
    }

    static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static Pen Line(Color color, double alpha, double width)
    {
        var pen = new Pen(Solid(color, alpha), width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
    /// <summary>От основания (у панели) к кончику (наружу) или, если along, вдоль стороны.</summary>
    static LinearGradientBrush Ramp(Color from, double fromAlpha, Color to, double toAlpha, bool along = false)
    {
        var brush = new LinearGradientBrush(Color.FromArgb((byte)(255 * fromAlpha), from.R, from.G, from.B), Color.FromArgb((byte)(255 * toAlpha), to.R, to.G, to.B),
            new Point(along ? 0 : 0.5, along ? 0.5 : 1), new Point(along ? 1 : 0.5, along ? 0.5 : 0));
        brush.Freeze();
        return brush;
    }
    /// <summary>Контур от основания слева по профилю top(x) до основания справа.</summary>
    static Point[] Profile(double w, Func<double, double> top, int samples)
    {
        var points = new Point[samples + 2];
        points[0] = new(-w, 1.5);
        for (int i = 0; i < samples; i++) { double x = -w + 2 * w * i / (samples - 1); points[i + 1] = new(x, top(x)); }
        points[^1] = new(w, 1.5);
        return points;
    }
    /// <summary>Сколько элементов (волн, игл, рун) уместить на пластине и где центр каждого.</summary>
    static IEnumerable<double> Spread(double w, double pitch, Random dice, double jitter = 0.25)
    {
        int n = Math.Max(1, (int)Math.Round(2 * w / pitch));
        double step = 2 * w / n;
        for (int i = 0; i < n; i++) yield return -w + step * (i + 0.5 + jitter * (dice.NextDouble() - 0.5));
    }

    /// <summary>
    /// Детали рамки скина плеера: каждый скин по своему мотиву. Основание лежит на краю панели (y = 1.5), кончики — наружу (y &lt; 0).
    /// Цвета — из пламени скина: deep — глубина, glow — основной, hot — блик. Случайность от Chance: пластина та же — рисунок тот же.
    /// </summary>
    void DrawPiece(DrawingContext dc, Shard shard)
    {
        double w = shard.Length / 2, h = shard.Height * 1.6, c = shard.Chance; // детали крупнее осколков: мотив должен читаться
        var dice = new Random((int)(c * 1_000_003) ^ shard.Side);
        Color s = _surface, g = _glow, d = _deep, hot = _hot, dark = Mix(s, Colors.Black, 0.45), white = Mix(hot, Colors.White, 0.5);
        double Taper(double x) => Math.Clamp((w - Math.Abs(x)) / 5, 0, 1); // к стыкам пластины сходят на нет
        switch (_kind)
        {
            case SkinKind.Glass: // витраж: цветные стёкла в тёмном свинце, золотая кромка
            {
                double top = -h * 1.6, cut = -w + (0.35 + 0.3 * c) * 2 * w, lean = 3 + 4 * dice.NextDouble();
                Point[][] panes = [[new(-w, 1.5), new(-w + 2, top), new(cut + lean, top), new(cut - lean, 1.5)], [new(cut - lean, 1.5), new(cut + lean, top), new(w - 2, top * 0.8), new(w, 1.5)]];
                Color[] glass = [g, Mix(d, g, 0.5), hot];
                for (int i = 0; i < panes.Length; i++)
                    dc.DrawGeometry(Ramp(glass[(i + (int)(c * 3)) % 3], 0.85, Mix(glass[(i + (int)(c * 3)) % 3], Colors.White, 0.3), 0.7), Line(dark, 1, 1.1), Shape(true, panes[i]));
                dc.DrawLine(Line(hot, 0.85, 0.6), new(-w + 2, top), new(w - 2, top * 0.8));
                break;
            }
            case SkinKind.Ocean: // гребни волн с пеной
            {
                int crests = Math.Max(1, (int)Math.Round(2 * w / 20));
                double Top(double x)
                {
                    double u = (x + w) / (2 * w) * crests, f = u - Math.Floor(u);
                    return 1.5 - Taper(x) * h * (0.6 + 1.6 * Math.Pow(f, 1.8) * (1 - Math.Pow(f, 10)));
                }
                var wave = Profile(w, Top, 14 * crests);
                dc.DrawGeometry(Ramp(Mix(d, g, 0.3), 1, g, 1), null, Shape(true, wave));
                dc.DrawGeometry(null, Line(white, 0.85, 0.8), Shape(false, wave[1..^1]));
                break;
            }
            case SkinKind.Pixel: // столбики пикселей: внизу тёмные, выше ярче
            {
                const double cell = 3.5;
                int columns = (int)(2 * w / cell);
                Color[] rows = [Mix(d, g, 0.6), g, white];
                for (int i = 0; i < columns; i++)
                {
                    int high = 1 + (dice.NextDouble() < 0.55 ? 1 : 0) + (dice.NextDouble() < 0.2 ? 1 : 0);
                    for (int j = 0; j < high; j++)
                        dc.DrawRectangle(Solid(rows[j], 0.95), null, new Rect(-w + i * cell + 0.25, 1.5 - (j + 1) * cell + 0.25, cell - 0.5, cell - 0.5));
                }
                break;
            }
            case SkinKind.Plasma: // светящиеся капли на тонкой жиле
            {
                dc.DrawRectangle(Ramp(d, 0.9, g, 0.6), null, new Rect(-w, 0, 2 * w, 1.5));
                foreach (double x in Spread(w, 13, dice, 0.5))
                {
                    double r = h * (0.7 + 0.7 * dice.NextDouble()) * Taper(x);
                    if (r < 0.8) continue;
                    var blob = new RadialGradientBrush(white, Color.FromArgb(0xE6, g.R, g.G, g.B)) { GradientOrigin = new(0.35, 0.3) };
                    blob.Freeze();
                    dc.DrawEllipse(blob, Line(d, 0.5, 0.5), new(x, 1 - r), r, r * 1.1);
                }
                break;
            }
            case SkinKind.Storm: // свинцовая кромка, по ней бьёт молния
            {
                dc.DrawGeometry(Ramp(dark, 0.95, Mix(s, g, 0.25), 0.9), null, Shape(true, new(-w, 1.5), new(-w + 3, -h * 0.5), new(w - 3, -h * 0.5), new(w, 1.5)));
                var bolt = new List<Point> { new(-w + 4, -h * 0.5) };
                for (double x = -w + 9; x < w - 4; x += 5 + 3 * dice.NextDouble()) bolt.Add(new(x, -h * (bolt.Count % 2 == 1 ? 2.2 + 0.6 * dice.NextDouble() : 0.9)));
                bolt.Add(new(w - 4, -h * 0.5));
                var path = Shape(false, [.. bolt]);
                dc.DrawGeometry(null, Line(g, 0.3, 2.6), path);
                dc.DrawGeometry(null, Line(white, 0.95, 0.7), path);
                break;
            }
            case SkinKind.Lava: // глыбы застывшей корки, между ними и под ними — раскалённое
            {
                dc.DrawLine(Line(hot, 0.95, 1.6), new(-w + 1, 1), new(w - 1, 1));
                double from = -w;
                while (from < w - 4)
                {
                    double to = Math.Min(w, from + 9 + 12 * dice.NextDouble()), mid = (from + to) / 2, top = h * (1.1 + 0.7 * dice.NextDouble());
                    var chunk = Profile((to - from) / 2 - 0.8, x => 1.5 - top * Math.Sqrt(Math.Max(0, 1 - x * x / ((to - from) * (to - from) / 4))), 9);
                    dc.PushTransform(new TranslateTransform(mid, 0));
                    dc.DrawGeometry(Ramp(Mix(s, Colors.Black, 0.25), 1, Mix(s, g, 0.3), 1), Line(hot, 0.75, 0.6), Shape(true, chunk));
                    dc.DrawLine(Line(hot, 0.9, 0.6), new(-1, 0.5), new(0.8, -top * 0.6));
                    dc.Pop();
                    from = to + 1.6;
                }
                break;
            }
            case SkinKind.Glitch: // сбитые полосы сигнала с голубым и малиновым сдвигом
            {
                double from = -w;
                while (from < w - 3)
                {
                    double to = Math.Min(w, from + 5 + 16 * dice.NextDouble()), top = h * (0.6 + 1.4 * dice.NextDouble()), shift = 1 + dice.NextDouble();
                    var bar = new Rect(from, 1.5 - top, to - from, top);
                    dc.DrawRectangle(Solid(Rgb(0x00E5FF), 0.85), null, Rect.Offset(bar, -shift, -0.4));
                    dc.DrawRectangle(Solid(g, 0.85), null, Rect.Offset(bar, shift, 0.3));
                    dc.DrawRectangle(Solid(Mix(s, Colors.White, 0.22)), null, bar);
                    from = to + (dice.NextDouble() < 0.4 ? 2 + 3 * dice.NextDouble() : 0.6);
                }
                break;
            }
            case SkinKind.Aurora: // лента сияния, колышется вдоль края
            {
                double Up(double x) => 1.5 - Taper(x) * h * (1.6 + 0.9 * Math.Sin(x / 7 + c * 6));
                double Down(double x) => Math.Min(1.5, Up(x) + h * (1 + 0.4 * Math.Sin(x / 5 + c * 3)));
                var upper = Enumerable.Range(0, 24).Select(i => -w + 2 * w * i / 23).Select(x => new Point(x, Up(x))).ToArray();
                var lower = Enumerable.Reverse(upper).Select(p => new Point(p.X, Down(p.X))).ToArray();
                var ribbon = new LinearGradientBrush([new(Color.FromArgb(0xCC, g.R, g.G, g.B), 0), new(Color.FromArgb(0xE6, hot.R, hot.G, hot.B), 0.5), new(Color.FromArgb(0xB3, d.R, d.G, d.B), 1)], 0);
                ribbon.Freeze();
                dc.DrawGeometry(ribbon, null, Shape(true, [.. upper, .. lower]));
                dc.DrawGeometry(null, Line(white, 0.55, 0.6), Shape(false, upper));
                dc.DrawRectangle(Solid(g, 0.5), null, new Rect(-w, 0.5, 2 * w, 1));
                break;
            }
            case SkinKind.Ritual: // гранатовые таблички с печатями
            {
                double top = -h * 2.1;
                dc.DrawGeometry(Ramp(Mix(s, Colors.Black, 0.2), 1, Mix(s, g, 0.2), 1), Line(g, 0.45, 0.6), Shape(true, new(-w, 1.5), new(-w + 2, top), new(w - 2, top), new(w, 1.5)));
                foreach (double x in Spread(w, 15, dice, 0))
                {
                    var at = new Point(x, (top + 1.5) / 2);
                    double r = Math.Min(3.2, (1.5 - top) / 2 - 0.8);
                    dc.DrawEllipse(null, Line(g, 0.25, 2), at, r, r);
                    dc.DrawEllipse(null, Line(hot, 0.95, 0.6), at, r, r);
                    double turn = dice.NextDouble() * Math.PI;
                    var tip = new Vector(Math.Cos(turn), Math.Sin(turn)) * r * 0.7;
                    dc.DrawLine(Line(hot, 0.95, 0.6), at - tip, at + tip);
                }
                break;
            }
            case SkinKind.Ferro: // иглы феррожидкости: выше к середине пластины, блик по одной стороне
            {
                dc.DrawRectangle(Solid(dark), null, new Rect(-w, -0.5, 2 * w, 2));
                foreach (double x in Spread(w, 7, dice))
                {
                    double tall = h * (1.2 + 1.8 * (1 - Math.Abs(x) / w * 0.6) * (0.5 + 0.5 * dice.NextDouble())) * Taper(x), half = 2.6 + 1.2 * dice.NextDouble();
                    if (tall < 1) continue;
                    dc.DrawGeometry(Ramp(dark, 1, Mix(s, g, 0.4), 1), Line(g, 0.65, 0.5), Shape(true, new(x - half, 1.5), new(x - half * 0.3, 1.5 - tall * 0.55), new(x, 1.5 - tall), new(x + half * 0.3, 1.5 - tall * 0.55), new(x + half, 1.5)));
                    dc.DrawLine(Line(white, 0.75, 0.5), new(x - half * 0.45, 0.6), new(x - 0.3, 1.5 - tall * 0.9));
                }
                break;
            }
            case SkinKind.SolarWind: // протуберанцы петлями над раскалённой кромкой
            {
                dc.DrawGeometry(Ramp(d, 1, g, 0.95), null, Shape(true, new(-w, 1.5), new(-w + 2, -h * 0.6), new(w - 2, -h * 0.6), new(w, 1.5)));
                foreach (double x in Spread(w, 26, dice, 0.6))
                {
                    double half = 2.5 + 3 * dice.NextDouble(), tall = h * (1.1 + 0.9 * dice.NextDouble()) * Taper(x);
                    var loop = new StreamGeometry();
                    using (var path = loop.Open())
                    {
                        path.BeginFigure(new(x - half, -h * 0.4), false, false);
                        path.BezierTo(new(x - half * 0.4, -tall * 1.3), new(x + half * 1.8, -tall * 1.1), new(x + half, -h * 0.4), true, true); // протуберанец клонится, а не круглый пузырь
                    }
                    loop.Freeze();
                    dc.DrawGeometry(null, Line(g, 0.35, 2.4), loop);
                    dc.DrawGeometry(null, Line(white, 0.9, 0.8), loop);
                }
                break;
            }
            case SkinKind.Cryosphere: // ледяные кристаллы, наклонены по-разному, с гранью посередине
            {
                dc.DrawRectangle(Solid(Mix(g, Colors.White, 0.3), 0.6), null, new Rect(-w, 0, 2 * w, 1.5));
                foreach (double x in Spread(w, 8, dice, 0.6))
                {
                    double tall = h * (1.1 + 1.9 * dice.NextDouble()) * Taper(x), half = 1.6 + 1.4 * dice.NextDouble(), lean = (dice.NextDouble() - 0.5) * tall * 0.5;
                    if (tall < 1) continue;
                    var tip = new Point(x + lean, 1.5 - tall);
                    dc.DrawGeometry(Ramp(Mix(d, g, 0.5), 0.9, Mix(g, Colors.White, 0.6), 0.95), Line(Colors.White, 0.55, 0.45), Shape(true, new(x - half, 1.5), tip, new(x + half, 1.5)));
                    dc.DrawLine(Line(Colors.White, 0.4, 0.4), tip, new(x + half * 0.2, 1.5));
                }
                break;
            }
            case SkinKind.Galaxy: // пылевая полоса и звёзды над ней
            {
                var dust = Profile(w, x => 1.5 - Taper(x) * h * (0.9 + 0.4 * Math.Sin(x / 6 + c * 5)), 16);
                dc.DrawGeometry(Ramp(Mix(d, g, 0.4), 1, g, 0.8), null, Shape(true, dust));
                foreach (double x in Spread(w, 18, dice, 0.8))
                {
                    var at = new Point(x, -h * (1.3 + 1.4 * dice.NextDouble()));
                    double r = 1.8 + 1.6 * dice.NextDouble(), k = r * 0.28;
                    dc.DrawGeometry(Solid(white), null, Shape(true, new(at.X, at.Y - r), new(at.X + k, at.Y - k), new(at.X + r, at.Y), new(at.X + k, at.Y + k), new(at.X, at.Y + r), new(at.X - k, at.Y + k), new(at.X - r, at.Y), new(at.X - k, at.Y - k)));
                    dc.DrawEllipse(Solid(hot, 0.7), null, new(x + 5 * (dice.NextDouble() - 0.5), -h * (0.8 + dice.NextDouble())), 0.6, 0.6);
                }
                break;
            }
            case SkinKind.Soul: // алмазная решётка: цепь ромбов, через один залитых
            {
                double top = -h * 1.8, mid = (1.5 + top) / 2;
                int i = 0;
                foreach (double x in Spread(w, 7, dice, 0))
                {
                    double half = Math.Min(3.4, (1.5 - top) / 2) * Taper(x);
                    if (half < 0.6) continue;
                    var diamond = Shape(true, new(x, top), new(x + half, mid), new(x, 1.5), new(x - half, mid));
                    dc.DrawGeometry(i++ % 2 == 0 ? Ramp(d, 0.95, g, 0.95) : Solid(dark, 0.9), Line(hot, 0.75, 0.5), diamond);
                }
                dc.DrawLine(Line(g, 0.6, 0.5), new(-w + 1, mid), new(w - 1, mid));
                break;
            }
            case SkinKind.Prism: // трёхгранные призмы: тёмная, основная и радужная грань
            {
                foreach (double x in Spread(w, 11, dice))
                {
                    double tall = h * (1.4 + 1.2 * dice.NextDouble()) * Taper(x), half = 3.6 + 1.4 * dice.NextDouble(), ridge = x + (dice.NextDouble() - 0.5) * half;
                    if (tall < 1) continue;
                    var apex = new Point(ridge, 1.5 - tall);
                    dc.DrawGeometry(Ramp(d, 1, Mix(d, g, 0.5), 1), null, Shape(true, new(x - half, 1.5), apex, new(ridge, 1.5)));
                    dc.DrawGeometry(Ramp(g, 1, Rgb(0x7FE8FF), 1, along: true), null, Shape(true, new(ridge, 1.5), apex, new(x + half, 1.5)));
                    dc.DrawGeometry(null, Line(Colors.White, 0.55, 0.45), Shape(true, new(x - half, 1.5), apex, new(x + half, 1.5)));
                }
                break;
            }
            case SkinKind.Quasar: // серпы аккреционного газа: тёмный край, раскалённое ядро, и пара звёзд
            {
                dc.DrawRectangle(Ramp(d, 0.95, d, 0.4), null, new Rect(-w, -h * 0.4, 2 * w, h * 0.4 + 1.5));
                foreach (double x in Spread(w, 30, dice, 0.4))
                {
                    double half = Math.Min(w - 2, 10 + 6 * dice.NextDouble()), tall = h * (1.6 + 0.8 * dice.NextDouble());
                    double Up(double u) => 1.5 - tall * Math.Sqrt(Math.Max(0, 1 - u * u / (half * half)));
                    double Down(double u) => Math.Min(1.5, 1.5 - tall * 0.45 * Math.Sqrt(Math.Max(0, 1 - u * u / (half * half * 0.7))));
                    var upper = Enumerable.Range(0, 16).Select(i => -half + 2 * half * i / 15).Select(u => new Point(x + u, Up(u))).ToArray();
                    var lower = Enumerable.Reverse(upper).Select(p => new Point(p.X, Down(p.X - x))).ToArray();
                    var gas = new LinearGradientBrush([new(Color.FromArgb(0xE6, d.R, d.G, d.B), 0), new(Color.FromArgb(0xF2, g.R, g.G, g.B), 0.45), new(Color.FromArgb(0xFF, hot.R, hot.G, hot.B), 0.8), new(Color.FromArgb(0xFF, 0xFF, 0xF6, 0xE6), 1)], 0);
                    gas.Freeze();
                    dc.DrawGeometry(gas, null, Shape(true, [.. upper, .. lower]));
                    dc.DrawEllipse(Solid(Rgb(0xEEF2FF), 0.9), null, new(x + half * (dice.NextDouble() - 0.5) * 1.6, -tall - 2 - 2 * dice.NextDouble()), 0.7, 0.7);
                }
                break;
            }
        }
    }

    void Draw(Spark spark)
    {
        using var dc = spark.Body.RenderOpen();
        dc.DrawGeometry(Solid(Mix(_glow, Colors.White, 0.35)), null, Shape(true, new(-2.2, 1.2), new(0, -2.2), new(2, 1.4)));
    }

    static double Turned(Shard shard) => (shard.Side switch { 0 => 270, 1 => 0, 2 => 90, _ => 180 }) + (shard.Angle ? 45 : 0);
    static Vector Normal(Shard shard)
    {
        double angle = (Turned(shard) - 90) * Math.PI / 180;
        return new Vector(Math.Cos(angle), Math.Sin(angle));
    }

    static Point Anchor(Shard shard, Size size)
    {
        double run = Corner + shard.T * Along(shard.Side, size);
        if (shard.Angle) return shard.Side switch { 0 => new(2.4, 2.4), 1 => new(size.Width - 2.4, 2.4), 2 => new(size.Width - 2.4, size.Height - 2.4), _ => new(2.4, size.Height - 2.4) };
        return shard.Side switch { 0 => new(0, size.Height - run), 1 => new(run, 0), 2 => new(size.Width, run), _ => new(size.Width - run, size.Height) };
    }

    void PlaceAll(Size size)
    {
        foreach (var shard in _shards)
        {
            var at = Anchor(shard, size);
            var matrix = Matrix.Identity;
            matrix.Rotate(Turned(shard));
            matrix.Translate(at.X, at.Y);
            shard.Crack.Transform = new MatrixTransform(matrix);
            PlaceOne(shard, at);
        }
    }

    static void PlaceOne(Shard shard, Point at)
    {
        var matrix = Matrix.Identity;
        matrix.Rotate(Turned(shard) + shard.Turn);
        matrix.Translate(at.X + shard.Offset.X, at.Y + shard.Offset.Y);
        shard.Place.Matrix = matrix;
        shard.Crack.Opacity = Math.Min(1, shard.Offset.Length / 11 + Math.Abs(shard.Turn) / 50);
    }

    /// <summary>speed — скорости сторон панели (слева, сверху, справа, снизу), DIP/с; grab — где её держат, 0…1.</summary>
    public void Step(double dt, PlateMode mode, int hit, Point grab, double[] speed)
    {
        _held = mode == PlateMode.Resize;
        dt = Math.Min(dt, 0.05);
        if (dt <= 0) return;
        var size = RenderSize;
        var motion = mode == PlateMode.Move ? new Vector(speed[0], speed[1]) : default;
        double s = Math.Tanh(motion.Length / 420);
        var dir = motion.Length > 1 ? motion / motion.Length : default;
        foreach (var shard in _shards)
        {
            var normal = Normal(shard);
            var target = default(Vector);
            double turn = 0;
            if (mode == PlateMode.Move && s > 0.02)
            {
                double ahead = Vector.Multiply(normal, dir), trail = Math.Max(0, -ahead), flank = 1 - Math.Abs(ahead);
                target = dir * (-s * (trail * (2.5 + 6 * shard.Chance) + flank * (1 + 2.5 * shard.Chance))) + normal * (s * (trail * 2 * shard.Chance + flank)) - normal * (Math.Max(0, ahead) * s);
                turn = s * (trail * 12 * (shard.Chance - 0.5) + flank * 5 * Math.Sign(normal.X * dir.Y - normal.Y * dir.X));
            }
            else if (mode == PlateMode.Resize) (target, turn) = Opened(shard, normal, hit, grab, speed);
            double omega = (target == default && turn == 0 ? 44 : 30) / Math.Sqrt(shard.Mass); // защёлкивается быстрее, чем отрывается; лёгкие раньше тяжёлых
            (shard.Offset, shard.Speed) = PlateMotion.Follow(shard.Offset, shard.Speed, target, dt, omega);
            if (shard.Offset.Length > Reach) shard.Offset *= Reach / shard.Offset.Length;
            var (angle, rate) = PlateMotion.Follow(new Vector(shard.Turn, 0), new Vector(shard.TurnSpeed, 0), new Vector(turn, 0), dt, omega);
            (shard.Turn, shard.TurnSpeed) = (angle.X, rate.X);
            PlaceOne(shard, Anchor(shard, size));
        }
        Sparks(dt, s, dir, size);
    }

    /// <summary>Растягивание: пластины ведомой стороны встают дыбом от места захвата, соседние клонятся за ней.</summary>
    static (Vector, double) Opened(Shard shard, Vector normal, int hit, Point grab, double[] speed)
    {
        var target = default(Vector);
        double turn = 0;
        for (int side = 0; side < 4; side++)
        {
            if (!PlateMotion.Holds(hit, side)) continue;
            double outward = Math.Tanh((side < 2 ? -speed[side] : speed[side]) / 420), power = Math.Abs(outward);
            if (shard.Side == side && !shard.Angle)
            {
                double held = side switch { 0 => 1 - grab.Y, 1 => grab.X, 2 => grab.Y, _ => 1 - grab.X }, away = shard.T - held;
                target += normal * (power * (1.5 + 3.5 * shard.Chance) * (outward > 0 ? 1 : 0.35));
                turn += Math.Sign(away) * power * (3 + 7 * Math.Min(1, Math.Abs(away) * 1.6)) * (outward > 0 ? 1 : -0.6);
            }
            else if (!shard.Angle && shard.Side % 2 != side % 2)
            {
                double near = (side, shard.Side) switch { (0, 1) or (2, 3) or (1, 2) or (3, 0) => 1 - shard.T, _ => shard.T };
                var pull = side switch { 0 => new Vector(-1, 0), 1 => new Vector(0, -1), 2 => new Vector(1, 0), _ => new Vector(0, 1) };
                turn += Math.Sign(normal.X * pull.Y - normal.Y * pull.X) * -outward * 5 * near * near;
                target += normal * (power * 1.5 * near * near * shard.Chance);
            }
        }
        return (target, turn);
    }

    void Sparks(double dt, double s, Vector dir, Size size)
    {
        _emit = s > 0.6 ? _emit + dt * 12 * s : 0;
        while (_emit >= 1)
        {
            _emit--;
            var spark = _pool.FirstOrDefault(p => p.Life >= p.Span) ?? NewSpark();
            if (spark == null) break;
            var from = _shards.Where(p => !p.Angle && Vector.Multiply(Normal(p), dir) < -0.3).ToList();
            if (from.Count == 0) break;
            var source = from[_random.Next(from.Count)];
            spark.At = (Vector)Anchor(source, size) + source.Offset;
            spark.Speed = dir * -(40 + 140 * _random.NextDouble()) + new Vector(_random.NextDouble() - 0.5, _random.NextDouble() - 0.5) * 70;
            (spark.Life, spark.Span, spark.Turn) = (0, 0.15 + 0.18 * _random.NextDouble(), 360 * _random.NextDouble());
        }
        foreach (var spark in _pool)
        {
            if (spark.Life >= spark.Span) continue;
            spark.Life += dt;
            spark.At += spark.Speed * dt;
            spark.Speed *= Math.Exp(-2.2 * dt);
            double left = Math.Max(0, 1 - spark.Life / spark.Span);
            spark.Body.Opacity = 0.6 * left * left;
            var matrix = Matrix.Identity;
            matrix.Scale(0.3 + 0.4 * left, 0.3 + 0.4 * left);
            matrix.Rotate(spark.Turn + 260 * spark.Life);
            matrix.Translate(spark.At.X, spark.At.Y);
            spark.Place.Matrix = matrix;
        }
    }

    Spark? NewSpark()
    {
        if (_pool.Count >= SparkCount) return null;
        var spark = new Spark();
        spark.Body.Transform = spark.Place;
        Draw(spark);
        _pool.Add(spark);
        _sparks.Children.Add(spark.Body);
        return spark;
    }

    /// <summary>Всё на место сразу: панель скрыли, переставили или движение кончилось.</summary>
    public void Rest()
    {
        _held = false;
        foreach (var spark in _pool) { spark.Life = spark.Span; spark.Body.Opacity = 0; }
        foreach (var shard in _shards) { shard.Offset = shard.Speed = default; shard.Turn = shard.TurnSpeed = 0; }
        InvalidateArrange();
    }

    internal static void SelfTest(Action<bool, string> check)
    {
        var frame = new ShardFrame();
        frame.Paint(Color.FromRgb(32, 32, 32), Color.FromRgb(13, 255, 230));
        void Arrange(double w, double h) { frame.Measure(new Size(w, h)); frame.Arrange(new Rect(0, 0, w, h)); }
        frame.Visibility = Visibility.Visible;
        Arrange(360, 460);
        int count = frame.Count;
        check(count > 20 && frame.Resting, $"осколки: рамка собрана, {count} пластин, в покое");
        void Run(PlateMode mode, int hit, double[] speed, int frames) { for (int i = 0; i < frames; i++) frame.Step(1 / 74.0, mode, hit, new Point(0.5, 0), speed); }
        Run(PlateMode.Move, 0, [700, 0, 700, 0], 40);
        double Mean(int side) => frame.State.Where(s => s.Side == side && !s.Angle).Average(s => s.Offset.X);
        check(Mean(0) < -3 && Mean(2) > -2 && frame.FlyingSparks > 0 && frame.State.All(s => s.Offset.Length <= Reach + 0.01),
            $"осколки: панель несут вправо, левые отрываются ({Mean(0):0.0}), правые прижаты ({Mean(2):0.0}), летят искры");
        int frames = 0;
        for (; frames < 200 && !frame.Resting; frames++) Run(PlateMode.Idle, 0, [0, 0, 0, 0], 1);
        check(frame.Resting && frames < 55, $"осколки: остановились и защёлкнулись за {frames} кадров");
        Run(PlateMode.Resize, 11, [0, 0, 500, 0], 40);
        double Open(int side) => frame.State.Where(s => s.Side == side && !s.Angle).Average(s => Math.Abs(s.Turn));
        check(Open(2) > 3 && Open(0) < 0.1 && Open(1) > 0.3, "осколки: тянут правый край, его пластины встают, левые на месте");
        Arrange(520, 460);
        check(frame.Count == count, "осколки: пока тянут, пластины расходятся и число их прежнее");
        frame.Rest();
        Arrange(520, 460);
        check(frame.Count > count && frame.Resting, "осколки: отпустили, в щелях выросли новые");
        Run(PlateMode.Move, 0, [90000, -90000, 90000, -90000], 60);
        check(frame.State.All(s => s.Offset.Length <= Reach + 0.01), "осколки: рывок не уносит их за окно");

        // Рамка каждого скина: своя (картинки попарно разные), целиком снаружи панели и не дальше 20 DIP от края. Лист — skin-frames.png.
        const int pad = 40, width = 300, height = 200;
        var kinds = new[] { SkinKind.Obsidian }.Concat(Skin.Player.Select(p => p.Kind)).ToArray();
        var sheet = new System.Windows.Media.Imaging.RenderTargetBitmap(4 * (width + 2 * pad), (kinds.Length + 3) / 4 * (height + 2 * pad), 96, 96, PixelFormats.Pbgra32);
        var shots = new List<byte[]>();
        bool inside = true;
        for (int i = 0; i < kinds.Length; i++)
        {
            var skin = Skin.Of(kinds[i]);
            Color surface = skin == null ? Color.FromRgb(0x14, 0x16, 0x1C) : Rgb(skin.Colors.Top), glow = skin == null ? Color.FromRgb(13, 255, 230) : Rgb(skin.Flame[1]);
            var piece = new ShardFrame { Visibility = Visibility.Visible, Margin = new Thickness(pad) };
            piece.Paint(surface, glow, kinds[i]);
            var card = new System.Windows.Controls.Grid { Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2D, 0x33)), Children = { new System.Windows.Controls.Border { Margin = new Thickness(pad), CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(surface) }, piece } };
            card.Measure(new Size(width + 2 * pad, height + 2 * pad));
            card.Arrange(new Rect(i % 4 * (width + 2 * pad), i / 4 * (height + 2 * pad), width + 2 * pad, height + 2 * pad));
            sheet.Render(card);
            var alone = new System.Windows.Media.Imaging.RenderTargetBitmap(width + 2 * pad, height + 2 * pad, 96, 96, PixelFormats.Pbgra32);
            card.Background = null;
            ((System.Windows.Controls.Border)card.Children[0]).Background = null;
            card.Arrange(new Rect(0, 0, width + 2 * pad, height + 2 * pad));
            alone.Render(card);
            var pixels = new byte[(width + 2 * pad) * (height + 2 * pad) * 4];
            alone.CopyPixels(pixels, (width + 2 * pad) * 4, 0);
            shots.Add(pixels);
            for (int y = 0; y < height + 2 * pad; y++)
                for (int x = 0; x < width + 2 * pad; x++)
                {
                    static bool Within(int v, int from, int size, int margin) => v >= from + margin && v < from + size - margin;
                    bool panel = Within(x, pad, width, 3) && Within(y, pad, height, 12) || Within(x, pad, width, 12) && Within(y, pad, height, 3), far = x < pad - 20 || x >= pad + width + 20 || y < pad - 20 || y >= pad + height + 20;
                    if ((panel || far) && pixels[(y * (width + 2 * pad) + x) * 4 + 3] > 8) inside = false;
                }
        }
        bool distinct = true;
        for (int i = 0; i < shots.Count; i++)
            for (int j = i + 1; j < shots.Count; j++)
                distinct &= shots[i].Zip(shots[j]).Count(p => p.First != p.Second) > 4000;
        check(distinct && inside, $"рамки скинов: у {kinds.Length} скинов своя рамка, вся снаружи панели и не дальше 20 DIP от края");
        sheet.Freeze();
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(sheet));
        using var file = System.IO.File.Create(System.IO.Path.Combine(AppContext.BaseDirectory, "skin-frames.png"));
        encoder.Save(file);
    }
}
