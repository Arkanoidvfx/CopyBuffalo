using System.Runtime.InteropServices;
using System.Windows;

namespace ArkCopyBuffer;

internal static class ClipboardTextCleanup
{
    const uint UnicodeText = 13;
    static readonly HashSet<uint> TextFormats = [
        1, 7, UnicodeText, 16, // CF_TEXT, CF_OEMTEXT, CF_UNICODETEXT, CF_LOCALE
        RegisterClipboardFormat(DataFormats.Rtf), RegisterClipboardFormat(DataFormats.Html),
        RegisterClipboardFormat("System.String"), RegisterClipboardFormat("Ole Private Data"),
        RegisterClipboardFormat("DataObject"), RegisterClipboardFormat("DataObjectAttributes"),
        RegisterClipboardFormat("DataObjectAttributesRequiringElevation")
    ];

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);

    // Returning false means another process has the clipboard open and this copy can be retried.
    internal static bool TryWrite(IntPtr listener, uint sequence, string text)
    {
        if (!OpenClipboard(listener)) return false;
        try
        {
            // Check while holding the clipboard lock so a newer copy can never be overwritten.
            if (Native.GetClipboardSequenceNumber() != sequence) return true;
            uint format = 0;
            while ((format = EnumClipboardFormats(format)) != 0)
                if (!TextFormats.Contains(format)) return true;
            if (Marshal.GetLastPInvokeError() != 0) return true;

            var memory = GlobalAlloc(0x42, ((nuint)text.Length + 1) * sizeof(char)); // movable, zero-terminated
            if (memory == IntPtr.Zero) return true;
            try
            {
                var chars = GlobalLock(memory);
                if (chars == IntPtr.Zero) return true;
                try { Marshal.Copy(text.ToCharArray(), 0, chars, text.Length); }
                finally { GlobalUnlock(memory); }
                if (!EmptyClipboard()) return true;
                if (SetClipboardData(UnicodeText, memory) == IntPtr.Zero)
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
                memory = IntPtr.Zero; // Windows owns the buffer.
            }
            finally { if (memory != IntPtr.Zero) GlobalFree(memory); }
            return true;
        }
        finally { CloseClipboard(); }
    }
}
