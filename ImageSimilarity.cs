using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

/// <summary>
/// Похожие картинки: миниатюра 16×16 в цвете плюс пропорции. Ловит серии одинаковых по раскладке скриншотов
/// (окно игры с новой картой, один и тот же диалог), где меняется только середина.
/// </summary>
internal static class ImageSimilarity
{
    const int Side = 16;
    /// <summary>По реальной истории (319 картинок, 2026-12-09): скриншоты одного окна дают до 0,10–0,12, чужие от 0,13.</summary>
    internal const double Threshold = 0.10;
    // shortcut: кэш не чистится; 768 байт на картинку, в истории их до тысячи. Чистить, если история вырастет на порядок.
    static readonly ConcurrentDictionary<string, byte[]?> Cache = new();

    internal static byte[]? Signature(string dir, string hash)
    {
        if (Cache.TryGetValue(hash, out var known)) return known;
        var signature = Compute(ImageFiles.LoadBitmap(Path.Combine(dir, hash + ".thumb.dat"), Side, Side));
        if (signature != null) Cache[hash] = signature; // неудачу не запоминаем: файл мог держать антивирус
        return signature;
    }

    internal static byte[]? Compute(BitmapSource? image)
    {
        if (image == null) return null;
        if (image.PixelWidth != Side || image.PixelHeight != Side)
            image = new TransformedBitmap(image, new ScaleTransform((double)Side / image.PixelWidth, (double)Side / image.PixelHeight));
        var pixels = new byte[Side * Side * 3];
        new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0).CopyPixels(pixels, Side * 3, 0);
        return pixels;
    }

    /// <summary>0 — одинаковые; цвет в долях от 0 до 1 плюс десятая часть разницы пропорций (логарифм, не больше 1).</summary>
    internal static double Distance(byte[] a, double aspectA, byte[] b, double aspectB)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        double aspect = aspectA > 0 && aspectB > 0 ? Math.Min(Math.Abs(Math.Log(aspectA / aspectB)), 1) : 1;
        return sum / (double)a.Length / 255 + 0.1 * aspect;
    }

    internal static double Aspect(ClipItem item) => item.ImageHeight > 0 ? (double)item.ImageWidth / item.ImageHeight : 0;

    /// <summary>Расстояние от образца до каждой картинки; без миниатюры — нет в словаре.</summary>
    internal static Dictionary<string, double> Rank(string dir, ClipItem sample, IEnumerable<ClipItem> items)
    {
        var result = new Dictionary<string, double>();
        if (sample.ImageHash == null || Signature(dir, sample.ImageHash) is not { } reference) return result;
        foreach (var item in items)
            if (item.IsImage && !result.ContainsKey(item.ImageHash!) && Signature(dir, item.ImageHash!) is { } signature)
                result[item.ImageHash!] = Distance(reference, Aspect(sample), signature, Aspect(item));
        return result;
    }
}
