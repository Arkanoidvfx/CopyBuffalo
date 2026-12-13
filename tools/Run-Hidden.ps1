# Runs a program on its own invisible desktop: its windows cannot take focus from the game on the user's desktop.
# -Station also gives it its own window station, so its clipboard writes never reach the user's clipboard.
param([Parameter(Mandatory)][string]$Exe, [string]$Arguments = '', [int]$TimeoutSec = 600, [switch]$Station)
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class HiddenDesk {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct STARTUPINFO { public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
  [StructLayout(LayoutKind.Sequential)] public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr sa);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CreateProcess(string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
  [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
  [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateWindowStation(string name, int flags, uint access, IntPtr sa);
  [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool GetUserObjectInformation(IntPtr h, int index, System.Text.StringBuilder info, int length, out int needed);
  [DllImport("user32.dll", SetLastError=true)] static extern bool SetProcessWindowStation(IntPtr h);
  [DllImport("user32.dll")] static extern bool CloseWindowStation(IntPtr h);
  public static int Run(string exe, string args, string dir, int timeoutMs, bool station) {
    string name = "cb-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
    IntPtr winsta = IntPtr.Zero, desk;
    if (station) {
      winsta = CreateWindowStation(null, 0, 0x10000000, IntPtr.Zero); // only administrators may name a station
      if (winsta == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
      var buffer = new System.Text.StringBuilder(260); int needed;
      if (!GetUserObjectInformation(winsta, 2 /*UOI_NAME*/, buffer, buffer.Capacity * 2, out needed)) throw new System.ComponentModel.Win32Exception();
      name = buffer.ToString();
      IntPtr mine = GetProcessWindowStation();
      if (!SetProcessWindowStation(winsta)) throw new System.ComponentModel.Win32Exception();
      desk = CreateDesktop("d", IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
      int error = Marshal.GetLastWin32Error();
      SetProcessWindowStation(mine);
      if (desk == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(error);
      name = name + @"\d";
    } else desk = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /*GENERIC_ALL*/, IntPtr.Zero);
    if (desk == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
    try {
      var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO)); si.lpDesktop = name;
      PROCESS_INFORMATION pi;
      var cmd = new System.Text.StringBuilder("\"" + exe + "\" " + args);
      if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00004000 /*BELOW_NORMAL_PRIORITY_CLASS*/, IntPtr.Zero, dir, ref si, out pi)) throw new System.ComponentModel.Win32Exception();
      try {
        if (WaitForSingleObject(pi.hProcess, (uint)timeoutMs) != 0) { TerminateProcess(pi.hProcess, 124); return 124; }
        int code; GetExitCodeProcess(pi.hProcess, out code); return code;
      } finally { CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
    } finally { CloseDesktop(desk); if (winsta != IntPtr.Zero) CloseWindowStation(winsta); }
  }
}
'@
$code = [HiddenDesk]::Run($Exe, $Arguments, (Split-Path $Exe), $TimeoutSec * 1000, [bool]$Station)
"EXIT=$code"
