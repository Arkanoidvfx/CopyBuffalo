using System.Runtime.InteropServices;

namespace ArkCopyBuffer;

/// <summary>
/// Kana → the words a Japanese keyboard would offer (つくります → 作ります, 造ります), from Windows' own converter
/// (Windows.Data.Text.TextConversionGenerator). It answers on a PC with no Japanese keyboard installed, so no dictionary
/// is bundled. The app has no WinRT projection (it would add ~25 MB), hence the raw COM calls: slot numbers follow the
/// interface definitions in windows.data.text.idl and windows.foundation.idl.
/// </summary>
static class JapaneseConverter
{
    [DllImport("combase.dll")] static extern int RoInitialize(int type);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classId, in Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string source, int length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PointerIn(IntPtr self, IntPtr argument, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IntOut(IntPtr self, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PointerOut(IntPtr self, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ItemAt(IntPtr self, uint index, out IntPtr value);

    static readonly Guid Factory = new("fcaa3781-3083-49ab-be15-56dfbbb74d6f"); // ITextConversionGeneratorFactory
    static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046"); // IAsyncInfo
    // IInspectable takes slots 0–5; the interface's own methods start at 6.
    const int Create = 6, GetCandidatesAsync = 8, GetStatus = 7, GetResults = 8, GetAt = 6, GetSize = 7;
    const int Completed = 1, TimeoutMs = 500, MaxCached = 64;

    static readonly object Gate = new();
    static readonly Dictionary<string, string[]> Cache = [];
    static IntPtr _generator;
    static bool _unavailable;
    static int _failures;

    /// <summary>Why the last conversion gave nothing; for the trace and the self-check.</summary>
    internal static string? Failure { get; private set; }

    static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    static IntPtr HString(string text)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(text, text.Length, out var hstring));
        return hstring;
    }

    /// <summary>
    /// Conversion candidates for a kana reading, best first; empty when Windows has no Japanese converter or it failed.
    /// Blocks for a few tens of milliseconds: call it off the UI thread.
    /// </summary>
    internal static string[] Candidates(string kana)
    {
        lock (Gate)
        {
            if (_unavailable || kana.Length == 0) return [];
            if (Cache.TryGetValue(kana, out var cached)) return cached;
            string[] result;
            try { result = Convert(kana); }
            catch (Exception ex) when (ex is COMException or EntryPointNotFoundException or DllNotFoundException or InvalidCastException or TimeoutException or MarshalDirectiveException)
            {
                // No converter on this Windows, or it broke: the tab works without word candidates.
                // One bad call may be passing; three in a row and it is not asked again on every keystroke.
                _unavailable = ++_failures >= 3;
                Failure = $"{ex.GetType().Name} 0x{ex.HResult:X8}";
                App.Trace($"  japanese converter: {Failure}");
                return [];
            }
            _failures = 0;
            if (Cache.Count >= MaxCached) Cache.Clear();
            return Cache[kana] = result;
        }
    }

    static string[] Convert(string kana)
    {
        RoInitialize(1); // multithreaded; "already initialized" in any mode is fine
        IntPtr text = HString(kana), operation = IntPtr.Zero, info = IntPtr.Zero, vector = IntPtr.Zero;
        try
        {
            if (_generator == IntPtr.Zero) _generator = CreateGenerator();
            Marshal.ThrowExceptionForHR(Method<PointerIn>(_generator, GetCandidatesAsync)(_generator, text, out operation));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(operation, in AsyncInfo, out info));
            var getStatus = Method<IntOut>(info, GetStatus);
            long deadline = Environment.TickCount64 + TimeoutMs;
            int status;
            while (true)
            {
                Marshal.ThrowExceptionForHR(getStatus(info, out status));
                if (status != 0) break; // 0 = still running
                if (Environment.TickCount64 > deadline) throw new TimeoutException();
                Thread.Sleep(1);
            }
            if (status != Completed) throw new COMException("Conversion did not complete", unchecked((int)0x80004005));
            Marshal.ThrowExceptionForHR(Method<PointerOut>(operation, GetResults)(operation, out vector));
            Marshal.ThrowExceptionForHR(Method<IntOut>(vector, GetSize)(vector, out int count));
            var getAt = Method<ItemAt>(vector, GetAt);
            var candidates = new string[count];
            for (uint i = 0; i < count; i++)
            {
                Marshal.ThrowExceptionForHR(getAt(vector, i, out var item));
                try { candidates[i] = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(item, out uint length), (int)length); }
                finally { WindowsDeleteString(item); }
            }
            return candidates;
        }
        finally
        {
            foreach (var pointer in new[] { vector, info, operation }) if (pointer != IntPtr.Zero) Marshal.Release(pointer);
            WindowsDeleteString(text);
        }
    }

    static IntPtr CreateGenerator()
    {
        IntPtr className = HString("Windows.Data.Text.TextConversionGenerator"), language = HString("ja"), factory = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(className, in Factory, out factory));
            Marshal.ThrowExceptionForHR(Method<PointerIn>(factory, Create)(factory, language, out var generator));
            return generator;
        }
        finally
        {
            if (factory != IntPtr.Zero) Marshal.Release(factory);
            WindowsDeleteString(className);
            WindowsDeleteString(language);
        }
    }
}
