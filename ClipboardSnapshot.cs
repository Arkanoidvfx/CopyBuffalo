using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace ArkCopyBuffer;

static class ClipboardSnapshot
{
    [DllImport("ole32.dll")]
    static extern int OleGetClipboard(out System.Runtime.InteropServices.ComTypes.IDataObject data);
    [DllImport("user32.dll")] static extern int CountClipboardFormats();

    internal static (uint sequence, IntPtr owner, IDataObject data) Read(StorageSettings limits)
    {
        System.Windows.Forms.Application.OleRequired();
        // WPF GetDataObject retries with Thread.Sleep(100), blocking notifications for up to a second.
        // Retry asynchronously in the watcher instead; never hold OpenClipboard across OLE rendering.
        var sequence = Native.GetClipboardSequenceNumber();
        Marshal.ThrowExceptionForHR(OleGetClipboard(out var ole));
        var owner = Native.GetClipboardOwner();
        var source = new DataObject(ole);
        if (source.GetFormats().Length == 0 && CountClipboardFormats() > 0) throw new ExternalException("Clipboard formats are not ready");
        return (sequence, owner, Materialize(source, limits));
    }

    /// <summary>Одна попытка без повторов и ожидания; null — буфер сейчас держит другое приложение.</summary>
    internal static IDataObject? TryOpen()
    {
        System.Windows.Forms.Application.OleRequired();
        return OleGetClipboard(out var ole) >= 0 ? new DataObject(ole) : null;
    }

    internal static IDataObject Materialize(IDataObject source, StorageSettings limits)
    {
        var formats = new HashSet<string>(source.GetFormats());
        var data = new DataObject();
        foreach (var format in new[] { "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore", "org.nspasteboard.ConcealedType", "application/x-nspasteboard-concealed-type" })
            if (formats.Contains(format)) data.SetData(format, true);
        CopyStream("CanIncludeInClipboardHistory", 4, prefix: true);
        CopyStream("CanUploadToCloudClipboard", 4, prefix: true);
        CopyStream(Paster.OwnFormat, 16, prefix: true);
        if (data.GetData(Paster.OwnFormat) is MemoryStream { Length: >= 16 }) return data;
        foreach (var format in new[] { "x-kde-passwordManagerHint", "application/x-kde-passwordManagerHint" }) CopyStream(format, 32);
        bool sensitive = ClipboardWatcher.Sensitive(data);

        if (!sensitive && formats.Contains(DataFormats.FileDrop) && ReadData(DataFormats.FileDrop) is string[] paths
            && paths.Length <= limits.FileCount) data.SetData(DataFormats.FileDrop, paths.ToArray(), false);
        // Chrome сразу после копирования отдаёт пустую строку вместо текста (следующая попытка через 16 мс уже
        // не готова → пусто): формат заявлен, данных нет — это «ещё не готово», а не пустое копирование.
        string? text = null;
        if (formats.Contains(DataFormats.UnicodeText))
        {
            try
            {
                text = ReadData(DataFormats.UnicodeText) as string;
                if (string.IsNullOrEmpty(text)) throw new ExternalException("Clipboard text is empty while the format is advertised");
            }
            catch (ExternalException) when (HasUsableFileDrop()) { return data; }
        }
        if (text != null && text.Length <= limits.MaxChars && (sensitive || !string.IsNullOrWhiteSpace(text)))
        {
            data.SetData(DataFormats.UnicodeText, text, false);
            if (sensitive) return data;
            foreach (var format in new[] { DataFormats.Rtf, DataFormats.Html })
            {
                try
                {
                    if (formats.Contains(format) && ReadData(format) is string rich && rich.Length <= limits.MaxChars)
                        data.SetData(format, rich, false);
                }
                catch (ExternalException) { } // Optional formatting must not discard already captured text.
            }
            return data;
        }
        if (sensitive) return data;
        ExternalException? imageError = null;
        try { CopyStream("GIF", limits.MaxFileBytes); }
        catch (ExternalException ex) { imageError = ex; }
        if (data.GetData("GIF") is MemoryStream { Length: > 0 }) return data;
        foreach (var format in new[] { "PNG", "image/png", DataFormats.Dib })
        {
            if (!formats.Contains(format) || ReadImageData(format) is not MemoryStream stream) continue;
            if (format == DataFormats.Dib ? !ClipboardWatcher.FitsDib(stream, limits) : !ClipboardWatcher.FitsPng(stream, limits)) continue;
            data.SetData(format, new MemoryStream(stream.ToArray(), writable: false), false);
            return data;
        }
        // ShareX и другие WinForms-приложения отдают через OLE только CF_BITMAP: синтезированного CF_DIB там нет.
        if (formats.Contains(DataFormats.Bitmap) && ReadImageData(DataFormats.Bitmap) is System.Windows.Media.Imaging.BitmapSource bitmap
            && (long)bitmap.PixelWidth * bitmap.PixelHeight <= limits.MaxImagePixels)
        {
            var encoder = new System.Windows.Media.Imaging.BmpBitmapEncoder(); // альфа HBITMAP недостоверна — Bgr32
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                new System.Windows.Media.Imaging.FormatConvertedBitmap(bitmap, System.Windows.Media.PixelFormats.Bgr32, null, 0)));
            using var bmp = new MemoryStream();
            encoder.Save(bmp);
            data.SetData(DataFormats.Dib, new MemoryStream(bmp.GetBuffer(), 14, checked((int)bmp.Length - 14), writable: false), false);
            return data;
        }
        if (imageError != null && !HasUsableFileDrop()) throw imageError;
        if (App.TraceOn) App.Trace($"snapshot: no usable format among [{string.Join(",", formats)}], clipboard formats={CountClipboardFormats()}");
        return data;

        // A delayed secondary format must not discard a ready file. Unsupported paths still retry for text or images.
        bool HasUsableFileDrop() => data.GetDataPresent(DataFormats.FileDrop, false)
            && (ClipboardWatcher.ReadFolder(data) != null || ClipboardWatcher.ReadFile(data, limits) != null
                || ClipboardWatcher.ReadFiles(data, limits) != null);

        // Never replace temporarily unavailable Unicode with a lossy ANSI fallback.
        object ReadData(string format) => source.GetData(format, !source.GetDataPresent(format, false))
            ?? throw new ExternalException($"Clipboard data is not ready: {format}");

        object? ReadImageData(string format)
        {
            try { return ReadData(format); }
            catch (ExternalException ex) { imageError = ex; return null; }
        }

        void CopyStream(string format, long maxBytes, bool prefix = false)
        {
            if (!formats.Contains(format) || ReadData(format) is not MemoryStream stream || stream.Length == 0
                || (!prefix && stream.Length > maxBytes)) return;
            byte[] bytes;
            if (prefix && stream.Length > maxBytes)
            {
                bytes = new byte[checked((int)maxBytes)];
                if (!ClipboardWatcher.TryReadPrefix(stream, bytes)) throw new ExternalException($"Clipboard data is not ready: {format}");
            }
            else bytes = stream.ToArray();
            data.SetData(format, new MemoryStream(bytes, writable: false), false);
        }
    }
}
