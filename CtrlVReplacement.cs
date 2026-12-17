using System.Runtime.InteropServices;
using System.Windows;

namespace ArkCopyBuffer;

/// <summary>
/// Обычный Ctrl+V в чужом окне: хук придерживает V, сюда приходит окно вставки, в буфер кладётся вариант текста
/// для этого приложения, потом V отпускается дальше. Источник — всегда исходный текст: если в буфере лежит наша же
/// замена, берём запомненный оригинал, иначе вставка в другое приложение получила бы чужой вариант.
/// </summary>
static class CtrlVReplacement
{
    sealed record Written(uint Sequence, string Original, string Text);

    static volatile Written? _last;
    static volatile uint _untouched; // номер буфера, где заменять нечего: такой Ctrl+V хук не трогает

    /// <summary>В буфер положили замену: следующий Ctrl+V считает от оригинала.</summary>
    internal static void Remember(string original, string written, uint sequence) =>
        _last = sequence == 0 ? null : new(sequence, original, written);

    internal static void Forget() => _last = null;

    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    const uint CF_UNICODETEXT = 13;

    /// <summary>Правила сменились: буфер, где прежним было нечего заменять, новым может подойти.</summary>
    internal static void RulesChanged() => _untouched = 0;

    /// <summary>Поток хука: только дешёвые проверки, без чтения буфера.</summary>
    internal static bool Wanted(PasteReplacement rules, IntPtr foreground)
    {
        if (foreground == IntPtr.Zero || !rules.Active || Native.GetClipboardSequenceNumber() == _untouched) return false;
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return false; // картинка или файлы: V не придерживаем вовсе
        Native.GetWindowThreadProcessId(foreground, out var pid);
        return pid != Environment.ProcessId && !Native.IsInputBlocked(foreground); // свои поля настроек не меняем
    }

    /// <summary>UI-поток, до того как V дойдёт до окна.</summary>
    internal static uint Prepare(PasteReplacement rules, IntPtr foreground, uint? expected = null)
    {
        uint sequence = expected ?? Native.GetClipboardSequenceNumber();
        string original, current;
        var last = _last;
        if (last != null && last.Sequence == sequence) (original, current) = (last.Original, last.Text);
        else
        {
            // Не дольше 60 мс: Clipboard.GetDataObject при занятом буфере спит до секунды, а V всё это время придержана
            // (так и было 04.12.2026: CLIPBRD_E_CANT_OPEN). Короткие повторы переживают слушателей, читающих буфер сразу после
            // копирования; буфер занят дольше — вставляем как есть, следующий Ctrl+V попробует снова.
            IDataObject? data = null;
            for (int attempt = 0; attempt < 6 && (data = ClipboardSnapshot.TryOpen()) == null; attempt++) Thread.Sleep(10);
            if (data == null) return sequence;
            // Our replacement also carries Viewer Ignore. Every other sensitive marker takes precedence over the cache.
            if (ClipboardWatcher.Sensitive(data, includeViewerIgnore: false) || data.GetDataPresent(DataFormats.FileDrop)
                || data.GetDataPresent(DataFormats.Bitmap))
            {
                Forget();
                _untouched = sequence;
                return sequence;
            }
            var text = data.GetData(DataFormats.UnicodeText) as string;
            // Номер буфера растёт и без нового копирования: служба истории Windows дорисовывает форматы. Свою запись узнаём
            // по метке и тексту. Иначе метка «Clipboard Viewer Ignore» выглядит как секрет, и все следующие Ctrl+V шли бы
            // с вариантом прошлого приложения.
            if (last != null && text != null && data.GetDataPresent(Paster.OwnFormat)
                && Paster.TrimTrailingWhitespace(text) == Paster.TrimTrailingWhitespace(last.Text))
            {
                (original, current) = (last.Original, text);
                _last = last with { Sequence = sequence };
            }
            else if (data.GetDataPresent("Clipboard Viewer Ignore") || text == null || !rules.Touches(text))
            {
                Forget();
                _untouched = sequence;
                return sequence;
            }
            else
            {
                Forget();
                original = current = text;
            }
        }
        string wanted = rules.Into(foreground).For(new ClipItem { Text = original }) ?? original;
        if (wanted == current) return sequence;
        if (Native.GetClipboardSequenceNumber() != sequence || expected.HasValue && Native.GetForegroundWindow() != foreground) return 0;
        var written = Paster.CopyText(wanted, excludeFromHistory: true, expected: sequence);
        Remember(original, wanted, written);
        return written;
    }
}
