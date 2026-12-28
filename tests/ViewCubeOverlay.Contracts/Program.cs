extern alias release;
global using ViewCubeControl = release::ViewCubeOverlay.ViewCubeControl;
using System.IO;
using static ViewCubeOverlay.OverlayPlacement;

namespace ViewCubeOverlay;

internal static class Program
{
  private static int assertions;
  private static void Check(bool ok, string description)
  {
    if (!ok) throw new InvalidOperationException(description);
    assertions++;
  }

  [STAThread]
  private static int Main()
  {
    try
    {
      PlacementContracts();
      Console.WriteLine($"PASS: {assertions} placement checks, simulated monitor rectangles and DPI");
      ReplayDesktop();
      assertions = 0;
      PersistenceContracts();
      Console.WriteLine($"PASS: {assertions} settings checks, isolated real disk I/O");
      Console.WriteLine($"PASS: {CameraContracts.Run()} camera paths at 33 samples each");
      return 0;
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine(ex);
      return 1;
    }
  }

  private static void PlacementContracts()
  {
    var owner = new Anchor(1280, 720);
    var primary = new Area(0, 0, 1280, 680);
    var secondary = new Area(-1920, -600, 0, 520);
    double[] scales = [1, 1.25, 1.5, 2];
    foreach (var ownerDpi in scales)
    {
      var baseline = Resolve(owner, ownerDpi, null, primary, 196, 220);
      Check(baseline == (1280 - 196 - (int)(16 * ownerDpi), 460), "Default dock and taskbar");
      var negativeOwner = new Anchor(-200, -100);
      Check(Preferred(negativeOwner, ownerDpi, 0, 0) ==
            new Anchor(-200 - (int)(16 * ownerDpi), -100 - (int)(16 * ownerDpi)), "Origin rescaled");
      foreach (var targetDpi in scales)
      {
        int w = (int)Math.Round(196 * targetDpi), h = (int)Math.Round(220 * targetDpi);
        var saved = new Anchor(-600, -50);
        var offsets = Capture(owner, saved, ownerDpi);
        var pin = Preferred(owner, ownerDpi, offsets.X, offsets.Y);
        Check(pin == saved, "Anchor round-trip");
        var position = Resolve(owner, ownerDpi, pin, secondary, w, h);
        Check(position == (saved.Right - w, saved.Bottom - h), "Negative desktop");
        var fallback = Resolve(owner, ownerDpi, null, primary, w, h);
        Check(fallback.Left >= 0 && fallback.Top >= 0 && fallback.Left + w <= primary.Right &&
              fallback.Top + h <= primary.Bottom, "Missing secondary");
        Check(Resolve(owner, ownerDpi, Preferred(owner, ownerDpi, offsets.X, offsets.Y), secondary, w, h)
              == position, "Reconnection");
        Check(Resolve(owner, ownerDpi, new Anchor(-1919, -599), secondary, w, h) ==
              (secondary.Left, secondary.Top), "Partial visibility");
        var fit = FitScale(primary, 196 * 1.8, 220 * 1.8, targetDpi, targetDpi);
        Check(fit > 0 && fit <= 1 && 396 * fit * targetDpi <= 680.001, "Oversized window");
        Check(FitScale(secondary, 196 * 1.8, 220 * 1.8, targetDpi, targetDpi) == 1, "Restore scale");
      }
    }
    foreach (double invalid in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity,
                                       double.MaxValue, double.MinValue })
      Check(Preferred(owner, 1.5, invalid, 0) == null && Preferred(owner, 1.5, 0, invalid) == null,
            "Malformed dock");
    Check(Resolve(owner, 1, new Anchor(int.MinValue + 1, int.MinValue + 1), primary, 196, 220)
           == (0, 0), "No integer wraparound");
    Check(Resolve(owner, 1, null, new Area(40, 30, 140, 130), 196, 220)
           == (40, 30), "Reachable title during resize");
  }

  // Replay of measured desktop geometry. The monitor selection in this test
  // emulates Win32's largest-intersection rule. No windows or displays change.
  private sealed record Display(string Name, Area Bounds, Area Work, double Dpi);

  private static void ReplayDesktop()
  {
    Display[] displays =
    [
      new("primary", new(0, 0, 3440, 1440), new(0, 0, 3440, 1392), 1),
      new("right", new(3440, 0, 6000, 1440), new(3440, 0, 6000, 1368), 1.5),
      new("left", new(-1080, 0, 0, 1920), new(-1080, 0, 0, 1872), 1)
    ];
    int total = 0, disconnected = 0;
    foreach (var owner in displays)
    foreach (var target in displays)
    foreach (double zoom in new[] { 0.7, 1, 1.2, 1.8 })
    {
      var origin = new Anchor(owner.Work.Right, owner.Work.Bottom);
      var desired = new Anchor(target.Work.Right - 80, target.Work.Bottom - 100);
      var persisted = Capture(origin, desired, owner.Dpi);
      (int Left, int Top) Place(bool connected)
      {
        var pin = Preferred(origin, owner.Dpi, persisted.X, persisted.Y)
          ?? throw new InvalidOperationException("Missing saved anchor");
        var probe = Probe(pin, ViewCubeSettings.BaseWindowWidth * zoom,
          ViewCubeSettings.BaseWindowHeight * zoom, owner.Dpi);
        int Overlap(Area r) =>
          Math.Max(0, Math.Min(r.Right, probe.Right) - Math.Max(r.Left, probe.Left)) *
          Math.Max(0, Math.Min(r.Bottom, probe.Bottom) - Math.Max(r.Top, probe.Top));
        var found = displays.Where(d => (connected || d != target) && Overlap(d.Bounds) > 0)
          .MaxBy(d => Overlap(d.Bounds));
        var monitor = found ?? owner;
        var work = monitor.Work;
        int w = (int)Math.Round(ViewCubeSettings.BaseWindowWidth * zoom * monitor.Dpi);
        int h = (int)Math.Round(ViewCubeSettings.BaseWindowHeight * zoom * monitor.Dpi);
        var point = Resolve(origin, owner.Dpi, found == null ? null : pin, work, w, h);
        Check(point.Left >= work.Left && point.Top >= work.Top &&
              point.Left + w <= work.Right && point.Top + h <= work.Bottom, "Outside work area");
        int gap = (int)(16 * owner.Dpi);
        var expected = connected ? desired : new Anchor(origin.Right - gap, origin.Bottom - gap);
        Check(point == (expected.Right - w, expected.Bottom - h), "Wrong DPI, monitor or anchor");
        return point;
      }

      var original = Place(true);
      total++;
      if (target == owner) continue;
      var fallback = Place(false);
      Check(Place(true) == original, "Dock did not return after reconnect");
      disconnected++;
      if (zoom == 1 && owner == displays[0])
        Console.WriteLine($"Replay {owner.Name} -> {target.Name}: {original} -> unplug {fallback} -> reconnect {original}");
    }
    Console.WriteLine($"PASS: {total} three-display placements, including {disconnected} disconnect/reconnect cycles (simulated)");
  }

  private static void PersistenceContracts()
  {
    string dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"))).FullName;
    string path = Path.Combine(dir, "settings.txt");
    string legacy = Path.Combine(dir, "settings.json");
    try
    {
      File.WriteAllText(legacy, "{\"userMovedWindow\":true,\"dockOffsetX\":-1600,\"dockOffsetY\":-320.5}");
      var config = ViewCubeSettings.LoadFrom(dir);
      Check(config.UserMovedWindow && config.DockOffsetX == -1600 && config.DockOffsetY == -320.5 &&
            File.Exists(path), $"Legacy migration: moved {config.UserMovedWindow}, X {config.DockOffsetX}, Y {config.DockOffsetY}, saved {File.Exists(path)}");
      config.UserWantsWindow = true;
      config.CubeScale = 1.8;
      config.ApplyPreset(ViewCubeSettings.PresetRenga);
      Check(config.SaveTo(dir), "Unable to persist settings");
      var disk = ViewCubeSettings.LoadFrom(dir);
      var owner = new Anchor(1280, 720);
      var wanted = Preferred(owner, 1, disk.DockOffsetX, disk.DockOffsetY);
      Check(wanted == new Anchor(-336, 384), "Saved left monitor");
      Check(Resolve(owner, 1, null, new Area(0, 0, 1280, 720), 353, 396) == (911, 308), "Disconnected dock");
      disk.CompactChrome = true;
      Check(disk.SaveTo(dir), "Unable to persist appearance");
      var restored = ViewCubeSettings.LoadFrom(dir);
      Check(restored.UserMovedWindow && restored.UserWantsWindow && restored.CompactChrome &&
            restored.IsChamferedShape() && restored.CubeScale == 1.8 &&
            Preferred(owner, 1, restored.DockOffsetX, restored.DockOffsetY) == wanted,
            "Appearance save clobbered saved placement");
      var before = File.ReadAllBytes(path);
      using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
      {
        restored.CubeScale = 0.7;
        Check(!restored.SaveTo(dir), "Locked file should fail cleanly");
      }
      Check(File.ReadAllBytes(path).SequenceEqual(before), "Failed save overwrote previous preferences");
      Check(!Directory.EnumerateFiles(dir, "*.tmp").Any(), "Orphaned temporary file");
      File.WriteAllText(path, "DockOffsetX=NaN\nDockOffsetY=Infinity\nCubeScale=-Infinity\nShowLabels=false");
      var damaged = ViewCubeSettings.LoadFrom(dir);
      Check(damaged.DockOffsetX == 0 && damaged.DockOffsetY == 0 &&
            damaged.CubeScale == 1 && !damaged.ShowLabels, "Invalid values affected unrelated settings");
    }
    finally
    {
      File.Delete(path);
      File.Delete(legacy);
      Directory.Delete(dir);
    }
  }
}
