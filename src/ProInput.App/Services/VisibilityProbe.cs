using System.Text;
namespace ProInput;

/// <summary>Looks at the system from a process that is NOT on the HidHide allow-list (Windows PowerShell), i.e. like a game would.
/// Reports the XInput slots and the legacy joystick list (joy.cpl). Used to prove that only one controller is visible.</summary>
internal static class VisibilityProbe
{
    const string Script = """
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class RlProbe {
  [StructLayout(LayoutKind.Sequential)] public struct XG { public ushort B; public byte LT, RT; public short LX, LY, RX, RY; }
  [StructLayout(LayoutKind.Sequential)] public struct XS { public uint Packet; public XG G; }
  [DllImport("xinput1_4.dll", EntryPoint="XInputGetState")] static extern uint XGet(uint i, out XS s);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct JC {
    public ushort Mid, Pid; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string Name;
    public uint XMin,XMax,YMin,YMax,ZMin,ZMax,NumButtons,PMin,PMax,RMin,RMax,UMin,UMax,VMin,VMax,Caps,MaxAxes,NumAxes,MaxButtons;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string RegKey; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string Oem; }
  [StructLayout(LayoutKind.Sequential)] public struct JI { public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, R1, R2; }
  [DllImport("winmm.dll", CharSet=CharSet.Unicode)] static extern uint joyGetDevCapsW(UIntPtr id, ref JC caps, uint size);
  [DllImport("winmm.dll")] static extern uint joyGetPosEx(uint id, ref JI info);
  [StructLayout(LayoutKind.Sequential)] public struct RL { public IntPtr H; public uint Type; }
  [StructLayout(LayoutKind.Sequential)] public struct RR { public ushort Page, Usage; public uint Flags; public IntPtr Window; }
  [StructLayout(LayoutKind.Sequential)] public struct RH { public uint Type, Size; public IntPtr Device, W; }
  [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr Window; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; public uint More; }
  [DllImport("user32.dll")] static extern uint GetRawInputDeviceList([Out] RL[] list, ref uint count, uint size);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint GetRawInputDeviceInfoW(IntPtr h, uint what, StringBuilder name, ref uint size);
  [DllImport("user32.dll")] static extern uint GetRawInputDeviceInfoW(IntPtr h, uint what, [Out] uint[] info, ref uint size);
  [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RR[] d, uint n, uint size);
  [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint what, out RH data, ref uint size, uint header);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
  [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr w, uint a, uint b, uint remove);
  [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr w, uint m, IntPtr wp, IntPtr lp);
  // game controllers as another program gets them through Raw Input, which HidHide does not filter: their names, and how many messages came in half a second
  static string Raw() {
    uint n = 0, size = (uint)Marshal.SizeOf(typeof(RL)); GetRawInputDeviceList(null, ref n, size); var list = new RL[n + 8]; n = (uint)list.Length; uint got = GetRawInputDeviceList(list, ref n, size); if (got == uint.MaxValue) return "";
    var names = new System.Collections.Generic.Dictionary<IntPtr, string>(); var counts = new System.Collections.Generic.Dictionary<IntPtr, int>();
    for (int i = 0; i < got; i++) {
      if (list[i].Type != 2) continue; var info = new uint[8]; info[0] = 32; uint s = 32; if (GetRawInputDeviceInfoW(list[i].H, 0x2000000b, info, ref s) == uint.MaxValue) continue;
      uint page = info[5] & 0xFFFF, usage = info[5] >> 16; if (page != 1 || (usage != 4 && usage != 5)) continue;
      var name = new StringBuilder(400); s = 400; GetRawInputDeviceInfoW(list[i].H, 0x20000007, name, ref s); names[list[i].H] = name.ToString(); counts[list[i].H] = 0;
    }
    IntPtr w = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); if (w == IntPtr.Zero) return "";
    var ask = new RR[2]; ask[0].Page = ask[1].Page = 1; ask[0].Usage = 4; ask[1].Usage = 5; ask[0].Flags = ask[1].Flags = 0x100; ask[0].Window = ask[1].Window = w; if (!RegisterRawInputDevices(ask, 2, (uint)Marshal.SizeOf(typeof(RR)))) return "";
    int start = Environment.TickCount; MSG m; uint head = (uint)Marshal.SizeOf(typeof(RH));
    while (unchecked(Environment.TickCount - start) < 500) {
      if (!PeekMessageW(out m, w, 0, 0, 1)) { System.Threading.Thread.Sleep(1); continue; }
      if (m.Id == 0xFF) { RH h; uint s = head; if (GetRawInputData(m.L, 0x10000005, out h, ref s, head) != uint.MaxValue && counts.ContainsKey(h.Device)) counts[h.Device]++; }
      DefWindowProcW(m.Window, m.Id, m.W, m.L);
    }
    var sb = new StringBuilder(",\"raw\":["); bool first = true; foreach (var k in names) { if (!first) sb.Append(','); first = false; sb.Append("{\"name\":\"" + Esc(k.Value) + "\",\"count\":" + counts[k.Key] + "}"); } return sb.Append("]").ToString();
  }
  static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\""); }
  public static string Run() {
    var sb = new StringBuilder("{\"xinput\":[");
    bool first = true;
    for (uint i = 0; i < 4; i++) { XS s; if (XGet(i, out s) == 0) { if (!first) sb.Append(','); first = false; sb.Append("{\"slot\":" + i + ",\"packet\":" + s.Packet + "}"); } }
    sb.Append("],\"joysticks\":["); first = true;
    for (uint j = 0; j < 16; j++) {
      var info = new JI(); info.Size = (uint)Marshal.SizeOf(typeof(JI)); info.Flags = 0xFF;
      if (joyGetPosEx(j, ref info) != 0) continue;
      var caps = new JC(); if (joyGetDevCapsW((UIntPtr)j, ref caps, (uint)Marshal.SizeOf(typeof(JC))) != 0) continue;
      if (!first) sb.Append(','); first = false;
      sb.Append("{\"id\":" + j + ",\"name\":\"" + Esc(caps.Name) + "\",\"vid\":" + caps.Mid + ",\"pid\":" + caps.Pid + "}");
    }
    sb.Append("]"); try { sb.Append(Raw()); } catch (Exception) { } return sb.Append("}").ToString();
  }
}
'@
[RlProbe]::Run()
""";

    public static async Task<ProbeResult> RunAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), "rlil-probe-" + Guid.NewGuid().ToString("N")[..8] + ".ps1");
        File.WriteAllText(file, Script, new UTF8Encoding(true));
        try
        {
            var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            // from the folder of PowerShell: Windows compiles the script with the files it finds where it was started, and the folder of ProInput holds a newer System.dll
            var (code, o, e) = await Admin.RunAsync(ps, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"", 40000, dir: Path.GetDirectoryName(ps));
            if (code != 0) throw new InvalidOperationException($"probe exit {code}: {e.Trim()}");
            Log.Info("Visibility probe: " + o.Trim());
            return ProbeResult.Parse(o);
        }
        finally { try { File.Delete(file); } catch { } }
    }
}
