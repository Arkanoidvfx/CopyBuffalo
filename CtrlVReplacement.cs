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
    internal static void Remember(string original, string written) =>
        _last = new(Native.GetClipboardSequenceNumber(), original, written);

    /// <summary>Поток хука: только дешёвые проверки, без чтения буфера.</summary>
    internal static bool Wanted(PasteReplacement rules, IntPtr foreground)
    {
        if (foreground == IntPtr.Zero || !rules.Active || Native.GetClipboardSequenceNumber() == _untouched) return false;
        Native.GetWindowThreadProcessId(foreground, out var pid);
        return pid != Environment.ProcessId && !Native.IsInputBlocked(foreground); // свои поля настроек не меняем
    }

    /// <summary>UI-поток, до того как V дойдёт до окна.</summary>
    internal static void Prepare(PasteReplacement rules, IntPtr foreground)
    {
        uint sequence = Native.GetClipboardSequenceNumber();
        string original, current;
        var last = _last;
        if (last != null && last.Sequence == sequence) (original, current) = (last.Original, last.Text);
        else
        {
            var data = Clipboard.GetDataObject();
            var text = data?.GetData(DataFormats.UnicodeText) as string;
            // Номер буфера растёт и без нового копирования: служба истории Windows дорисовывает форматы. Свою запись узнаём
            // по метке и тексту. Иначе метка «Clipboard Viewer Ignore» выглядит как секрет, и все следующие Ctrl+V шли бы
            // с вариантом прошлого приложения.
            if (last != null && text != null && data!.GetDataPresent(Paster.OwnFormat)
                && Paster.TrimTrailingWhitespace(text) == Paster.TrimTrailingWhitespace(last.Text))
            {
                (original, current) = (last.Original, text);
                _last = last with { Sequence = sequence };
            }
            else if (data == null || ClipboardWatcher.Sensitive(data) || data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.Bitmap)
                || text == null || !rules.Touches(text))
            {
                _untouched = sequence;
                return;
            }
            else original = current = text;
        }
        string wanted = rules.Into(foreground).For(new ClipItem { Text = original }) ?? original;
        if (wanted == current) return;
        Paster.CopyText(wanted, excludeFromHistory: true);
        Remember(original, wanted);
    }
}
