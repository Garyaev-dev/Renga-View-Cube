using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Media3D;
using ViewCubeOverlay;
using Cube = ViewCubeOverlay.ViewCubeControl;
using Face = ViewCubeOverlay.ViewCubeControl.CubeFace;
using Corner = ViewCubeOverlay.ViewCubeControl.CubeCorner;

internal static partial class Program
{
  private static FieldInfo Member<T>(object instance, string name)
  {
    var type = instance.GetType();
    var field = type.GetField(name, Private);
    if (field != null && field.FieldType == typeof(T)) return field;
    string mapped = MappedName(name, true, type);
    return type.GetFields(Private | BindingFlags.DeclaredOnly)
      .Single(f => f.Name == mapped && f.FieldType == typeof(T));
  }

  private sealed class Scene
  {
    public readonly ITestView View;
    public readonly Renga.FloatPoint3D Anchor;
    public Renga.FloatPoint3D LastFocus, Position;
    public Renga.FloatVector3D Up = new() { Z = 1 };
    public readonly double Radius;
    public bool NoCamera;
    public Renga.ICamera3D Camera;
    public int Writes;
    public Action? OnUpRead;

    public Scene(int id, int x, int y, int z, int dx, int dy)
    {
      Anchor = new() { X = x, Y = y, Z = z };
      LastFocus = Anchor;
      Position = new() { X = x + dx, Y = y + dy, Z = z };
      Radius = Math.Sqrt(dx * dx + dy * dy);
      Camera = SdkDouble.For<Renga.ICamera3D>((name, args) =>
      {
        switch (name)
        {
          case "get_Position": return Position;
          case "get_FocusPoint": return LastFocus;
          case "get_UpVector":
            var change = OnUpRead;
            OnUpRead = null;
            change?.Invoke();
            return Up;
          case "LookAt":
            Writes++;
            LastFocus = (Renga.FloatPoint3D)args[0]!;
            Position = (Renga.FloatPoint3D)args[1]!;
            Up = (Renga.FloatVector3D)args[2]!;
            return null;
          default: throw new MissingMemberException(name);
        }
      });
      View = SdkDouble.For<ITestView>((name, _) => name switch
      {
        "get_Type" => Renga.ViewType.ViewType_View3D,
        "get_Id" => id,
        "get_Camera" => NoCamera ? null : Camera,
        _ => throw new MissingMemberException(name)
      });
    }

    public void ExpectCamera(object target)
    {
      var radial = new Vector3D(Position.X - Anchor.X, Position.Y - Anchor.Y, Position.Z - Anchor.Z);
      var vertical = new Vector3D(Up.X, Up.Y, Up.Z);
      Check(LastFocus.Equals(Anchor) && (radial - Radius * Direction(target)).Length < 0.001 &&
            Math.Abs(vertical.Length - 1) < 1e-5 && Math.Abs(Vector3D.DotProduct(radial, vertical)) < 0.001,
        $"{target}: wrong center, radius, direction or up vector.");
    }
  }

  private sealed class Host : IDisposable
  {
    public readonly Scene A = new(7, 120, -40, 20, 0, -250);
    public readonly Scene B;
    public int Writes => A.Writes + B.Writes;
    public readonly Renga.IProject First = NewProject();
    public Renga.IProject? Project;
    public Renga.IView? Active;
    public readonly ViewCubeWindow Overlay;
    public readonly Cube Cube;
    public readonly Action Sync;
    private readonly Func<Key, ModifierKeys, bool, bool> key;
    private readonly FieldInfo start;
    private readonly Action<int> changed;
    private readonly ViewCubeOverlayPlugin plugin = new();

    public Host(int secondId = 12)
    {
      B = new(secondId, -470, 30, 75, 110, 0);
      Project = First;
      Active = A.View;
      var app = SdkDouble.For<Renga.IApplication>((name, _) => name switch
      {
        "get_Project" => Project,
        "get_ActiveView" => Active,
        _ => throw new MissingMemberException(name)
      });
      Overlay = new ViewCubeWindow(app, new ViewCubeSettings());
      Cube = Named<Cube>(Overlay, "CubeControl");
      Sync = Bind<Action>(Overlay, "SyncFromRengaCamera");
      key = Bind<Func<Key, ModifierKeys, bool, bool>>(Cube, "HandleNavigationKey");
      start = Member<DateTime>(Overlay, "_animStart");

      // Exercise only StopSync in the active-view callback. No Initialize, ShowWindow,
      // PersistSettings or Stop. The plugin's action and settings stay null.
      Member<Renga.IApplication>(plugin, "m_app").SetValue(plugin, app);
      Member<ViewCubeWindow>(plugin, "m_window").SetValue(plugin, Overlay);
      Member<bool>(plugin, "m_initialized").SetValue(plugin, true);
      Check(Member<bool>(plugin, "m_userWantsWindow").GetValue(plugin) is false &&
            Member<ViewCubeSettings>(plugin, "m_settings").GetValue(plugin) == null,
        "Unsafe plugin fixture configuration.");
      changed = Bind<Action<int>>(plugin, "OnActiveViewChanged");
      Sync();
    }

    public static Renga.IProject NewProject(string? id = null)
    {
      id ??= Guid.NewGuid().ToString();
      var info = SdkDouble.For<Renga.IProjectInfo>((name, _) =>
        name == "get_UniqueIdS" ? id : throw new MissingMemberException(name));
      return SdkDouble.For<Renga.IProject>((name, _) =>
        name == "get_ProjectInfo" ? info : throw new MissingMemberException(name));
    }

    public void KeyDown(Key k) => Check(key(k, ModifierKeys.None, false), $"Unrecognized key {k}.");
    public void NotifyViewChanged() => changed(Active?.Id ?? -1);
    public void Finish()
    {
      // Advance the animation clock without sleeping or pumping native WPF messages.
      start.SetValue(Overlay, DateTime.Now.AddSeconds(-1));
      Sync();
    }

    public void ExpectCube(object target)
    {
      var viewport = Named<Viewport3D>(Cube, "Viewport");
      var look = ((PerspectiveCamera)viewport.Camera).LookDirection;
      var menu = Bind<Func<ContextMenu>>(Cube, "CreateViewsMenu")();
      var selection = menu.Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>())
        .Where(m => m.IsChecked).Select(m => m.Tag).ToArray();
      Check((look + Direction(target)).Length < 1e-5 && selection.Length == 1 && Equals(selection[0], target),
        $"Stale cube camera or checked menu entry for {target}.");
    }

    public void Dispose()
    {
      Overlay.StopSync();
      Check(!Overlay.IsActive && !Overlay.IsVisible && !Overlay.IsKeyboardFocusWithin &&
            PresentationSource.FromVisual(Cube) == null, "Overlay acquired an input or window source.");
      Overlay.Close();
    }
  }

  private static void CheckActiveViews()
  {
    // Two independent hidden windows. The test harness supplies the active owner
    // and calls StopSync on dismissal. It never sets Win32 foreground or focus.
    using (var left = new Host())
    using (var right = new Host())
    {
      right.Active = right.B.View;
      right.Sync();
      left.KeyDown(Key.D1);
      left.Overlay.StopSync();
      right.KeyDown(Key.NumPad4);
      left.Finish();
      right.Finish();
      Check(left.Writes == 0 && right.B.Writes == 1, "The dismissed overlay applied a pending command.");
      left.ExpectCube(Face.Front);
      right.ExpectCube(Face.Back);
      right.B.ExpectCamera(Face.Back);
      right.Overlay.StopSync();
      left.KeyDown(Key.D5);
      left.Finish();
      right.Finish();
      Check(left.A.Writes == 1 && right.Writes == 1, "Restoring one overlay changed the other.");
      left.A.ExpectCamera(Face.Right);
      right.ExpectCube(Face.Back);
    }
    Console.WriteLine("PASS: two hidden overlay instances, simulated A -> B -> A by explicit StopSync.");

    using (var host = new Host())
    {
      host.ExpectCube(Face.Front);
      host.KeyDown(Key.D1);
      host.Active = host.B.View;
      host.Finish();
      host.Sync();
      host.ExpectCube(Face.Right);
      Check(host.Writes == 0, "Previous command reached another active view.");

      host.KeyDown(Key.D4);
      host.KeyDown(Key.Home);
      host.KeyDown(Key.NumPad2);
      host.Finish();
      host.Sync();
      Check(host.B.Writes == 1 && host.A.Writes == 0, "Superseded keys produced extra camera writes.");
      host.B.ExpectCamera(Face.Bottom);
      host.ExpectCube(Face.Bottom);

      host.Active = host.A.View;
      host.Sync();
      host.ExpectCube(Face.Front);
      host.KeyDown(Key.Home);
      host.Finish();
      host.A.ExpectCamera(Corner.TopFrontRight);
      host.ExpectCube(Corner.TopFrontRight);
      Check(host.Writes == 2 && host.A.Writes == 1, "Return to the first view changed the second camera.");
    }
    Console.WriteLine("PASS: A -> B -> A, superseded shortcuts, active menu, distinct focus points and radii 250/110.");

    using (var host = new Host())
    {
      var otherType = Enum.GetValues<Renga.ViewType>().First(t => t != Renga.ViewType.ViewType_View3D);
      Renga.IView Stub(Renga.ViewType type) => SdkDouble.For<Renga.IView>((name, _) => name switch
      {
        "get_Id" => 7,
        "get_Type" => type,
        _ => throw new MissingMemberException(name)
      });
      Action[] loss = [
        () => host.Project = null,
        () => host.Active = null,
        () => host.Active = Stub(otherType),
        () => host.Active = Stub(Renga.ViewType.ViewType_View3D),
        () => host.A.NoCamera = true
      ];
      foreach (var unavailable in loss)
      {
        host.KeyDown(Key.NumPad1);
        unavailable();
        host.Finish();
        host.KeyDown(Key.Home);
        host.Finish();
        host.Project = host.First;
        host.Active = host.A.View;
        host.A.NoCamera = false;
        host.Finish();
        Check(host.Writes == 0, "A stale key was replayed after recovery.");
      }
      host.KeyDown(Key.D6);
      host.Finish();
      host.A.ExpectCamera(Face.Left);
      Check(host.Writes == 1, "Fresh key did not recover after an unavailable view.");
    }
    Console.WriteLine("PASS: project/view absent, non-3D, missing IView3DParams, no camera, then fresh command.");

    using (var host = new Host(secondId: 7))
    {
      host.KeyDown(Key.Home);
      host.Active = host.B.View;
      host.Project = Host.NewProject();
      host.NotifyViewChanged();
      host.Finish();
      host.ExpectCube(Face.Right);
      Check(host.Writes == 0, "ActiveViewChanged failed to stop an animation on reused view ID.");
    }
    Console.WriteLine("PASS: simulated ActiveViewChanged canceled a same-ID project transition (hidden plugin).");
  }

  private static int ProbeAmbiguousSwitches()
  {
    int stale = 0;
    void Report(Host host, string scenario)
    {
      host.Finish();
      bool cross = host.Writes != 0 || !host.B.LastFocus.Equals(host.B.Anchor);
      if (cross) stale++;
      Console.WriteLine($"{(cross ? "STALE" : "SAFE")} {scenario}: LookAt A={host.A.Writes}, B={host.B.Writes}, " +
        $"B focus=({host.B.LastFocus.X},{host.B.LastFocus.Y},{host.B.LastFocus.Z}), expected (-470,30,75).");
    }
    using (var host = new Host())
    {
      host.A.OnUpRead = () => { host.Active = host.B.View; host.NotifyViewChanged(); };
      host.KeyDown(Key.D1);
      Check(ReferenceEquals(host.Active, host.B.View), "Reentrant switch did not run.");
      Report(host, "simulated reentrant view change while reading the starting UpVector");
    }
    using (var host = new Host(secondId: 7))
    {
      host.KeyDown(Key.D1);
      host.Project = Host.NewProject();
      host.Active = host.B.View;
      Report(host, "project + camera replacement with same view ID, no ActiveViewChanged callback");
    }
    using (var host = new Host(secondId: 7))
    {
      host.KeyDown(Key.Home);
      host.Active = host.B.View;
      Report(host, "same project and same ID, replacement view");
    }
    using (var host = new Host())
    {
      host.KeyDown(Key.Home);
      host.Project = Host.NewProject();
      Report(host, "replacement project alone");
    }
    using (var host = new Host())
    {
      host.A.OnUpRead = () => { host.NotifyViewChanged(); };
      host.KeyDown(Key.Home);
      Report(host, "invalidation during UpVector even if the original view is active again");
      host.KeyDown(Key.D3);
      host.Finish();
      Check(host.A.Writes == 1, "Fresh input blocked after interrupted read");
    }
    using (var host = new Host())
    {
      host.KeyDown(Key.D1);
      host.A.Camera = host.B.Camera;
      Report(host, "replacement camera alone");
    }
    using (var host = new Host())
    {
      var rotate = Bind<Action<object, Cube.ViewRotationEventArgs>>(host.Overlay, "CubeControl_ViewRotated");
      host.A.OnUpRead = () => { host.Active = host.B.View; host.NotifyViewChanged(); };
      rotate(host.Cube, new Cube.ViewRotationEventArgs(new Vector3D(1, 0, 0)));
      Check(ReferenceEquals(host.Active, host.B.View), "Rotation switch did not run");
      Report(host, "reentrant view change while preparing a drag rotation");
      rotate(host.Cube, new Cube.ViewRotationEventArgs(new Vector3D(-1, 0, 0)));
      Check(host.B.Writes == 1, "Fresh rotation blocked");
      host.B.ExpectCamera(Face.Right);
    }
    using (var host = new Host())
    {
      host.A.OnUpRead = () => throw new System.Runtime.InteropServices.COMException();
      host.KeyDown(Key.Home);
      Report(host, "camera invalidated by COM exception");
    }
    Console.WriteLine($"Simulated boundary conditions with stale writes: {stale}/8. No live Renga evidence.");
    return stale == 0 ? 0 : 2;
  }
}
