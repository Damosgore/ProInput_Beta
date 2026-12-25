using System.Diagnostics;
using System.Runtime.InteropServices;
namespace ProInput;

/// <summary>Which program is in front, and whether one is still running. Only the name of the file is read; nothing of the program itself is opened for reading.</summary>
internal static class Programs
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, [Out] char[] name, ref uint size);
    const uint LimitedInformation = 0x1000, StillActive = 259; const int InvalidParameter = 87;

    static readonly char[] buffer = new char[1024]; static uint seenPid; static string seenName = "";

    /// <summary>File name of the program in front ("" = unknown). The last answer is kept, so nothing is allocated while the same program stays in front.</summary>
    public static string Front(out uint pid)
    {
        pid = 0; var w = GetForegroundWindow(); if (w == IntPtr.Zero) return "";
        GetWindowThreadProcessId(w, out pid); if (pid == 0) return "";
        if (pid != seenPid) { seenName = Name(pid); seenPid = pid; }
        return seenName;
    }

    static string Name(uint pid)
    {
        var h = OpenProcess(LimitedInformation, false, pid); if (h == IntPtr.Zero) return "";
        try { uint n = (uint)buffer.Length; return QueryFullProcessImageNameW(h, 0, buffer, ref n) ? Path.GetFileName(new string(buffer, 0, (int)n)) : ""; } finally { CloseHandle(h); }
    }

    /// <summary>Is this process still running? A refusal means that it is there.</summary>
    public static bool Alive(uint pid)
    {
        var h = OpenProcess(LimitedInformation, false, pid); if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() != InvalidParameter;
        try { return !GetExitCodeProcess(h, out uint code) || code == StillActive; } finally { CloseHandle(h); }
    }

    /// <summary>A process of this program, 0 = none.</summary>
    public static uint Find(string exe)
    {
        var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)); try { return all.Length == 0 ? 0 : (uint)all[0].Id; } finally { foreach (var p in all) p.Dispose(); }
    }

    /// <summary>Programs with a window, by name, to choose a game from.</summary>
    public static List<string> Open()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase); string own = Path.GetFileName(Environment.ProcessPath ?? "");
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.MainWindowHandle != IntPtr.Zero && Name((uint)p.Id) is { Length: > 0 } n && !n.Equals(own, StringComparison.OrdinalIgnoreCase) && n is not ("ApplicationFrameHost.exe" or "TextInputHost.exe" or "explorer.exe")) names.Add(n); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return [.. names];
    }
}
