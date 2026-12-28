using System.Runtime.InteropServices;

internal static partial class Program
{
  // Read only monitor geometry and effective DPI. No HWNDs, device IDs,
  // display reconfiguration, screen captures or user input.
  [StructLayout(LayoutKind.Sequential)]
  private struct Bounds
  {
    public int Left, Top, Right, Bottom;
    public override string ToString() => $"[{Left},{Top}..{Right},{Bottom}]";
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct MonitorInfo
  {
    public int Size;
    public Bounds Screen, Work;
    public uint Flags;
  }

  private delegate bool MonitorCallback(nint monitor, nint hdc, nint bounds, nint data);

  [DllImport("user32.dll")]
  private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorCallback callback, nint data);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
  [DllImport("shcore.dll")]
  private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

  private static int ReportDisplays()
  {
    int count = 0;
    var ok = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
    {
      var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
      if (!GetMonitorInfo(monitor, ref info) || GetDpiForMonitor(monitor, 0, out var x, out var y) != 0)
        return false;
      Console.WriteLine($"Monitor {++count} primary={(info.Flags & 1) != 0} bounds={info.Screen} work={info.Work} dpi={x}x{y} scale={x * 100.0 / 96:0.##}%");
      return true;
    }, 0);
    return ok && count > 0 ? 0 : 1;
  }
}
