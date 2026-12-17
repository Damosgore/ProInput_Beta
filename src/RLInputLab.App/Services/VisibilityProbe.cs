using System.Text;
namespace RLInputLab;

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
    sb.Append("]}"); return sb.ToString();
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
            var (code, o, e) = await Admin.RunAsync(ps, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"", 40000);
            if (code != 0) throw new InvalidOperationException($"probe exit {code}: {e.Trim()}");
            Log.Info("Visibility probe: " + o.Trim());
            return ProbeResult.Parse(o);
        }
        finally { try { File.Delete(file); } catch { } }
    }
}
