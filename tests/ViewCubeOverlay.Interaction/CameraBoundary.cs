using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Media3D;
using ViewCubeOverlay;

// No COM activation. The Release overlay receives in-process test doubles for
// the four SDK interfaces and the active project, with no live model access.
public class SdkDouble : DispatchProxy
{
  private Func<string, object?[], object?> handler = null!;

  public static T For<T>(Func<string, object?[], object?> call) where T : class
  {
    var instance = Create<T, SdkDouble>();
    ((SdkDouble)(object)instance).handler = call;
    return instance;
  }

  protected override object? Invoke(MethodInfo? method, object?[]? args) =>
    handler(method!.Name, args ?? []);
}

public interface ITestView : Renga.IView, Renga.IView3DParams { }

internal static partial class Program
{
  private static void CheckCameraBoundary()
  {
    var focus = new Renga.FloatPoint3D { X = 100, Y = -210, Z = 40 };
    var position = new Renga.FloatPoint3D { X = 100, Y = -460, Z = 40 };
    var up = new Renga.FloatVector3D { Z = 1 };
    int calls = 0;
    int viewId = 7;
    // The local Renga 9.4 host returns distinct wrappers even for the same
    // project, view and camera. Each proxy below shares the same scene state.
    Renga.ICamera3D NewCamera() => SdkDouble.For<Renga.ICamera3D>((name, args) =>
    {
      switch (name)
      {
        case "get_Position": return position;
        case "get_UpVector": return up;
        case "get_FocusPoint": return focus;
        case "LookAt":
          Check(focus.Equals(args[0]), "Focus changed");
          position = (Renga.FloatPoint3D)args[1]!;
          up = (Renga.FloatVector3D)args[2]!;
          calls++;
          return null;
        default: throw new MissingMemberException(name);
      }
    });
    ITestView NewView() => SdkDouble.For<ITestView>((name, _) => name switch
    {
      "get_Type" => Renga.ViewType.ViewType_View3D,
      "get_Id" => viewId,
      "get_Camera" => NewCamera(),
      _ => throw new MissingMemberException(name)
    });
    string projectId = Guid.NewGuid().ToString();
    var app = SdkDouble.For<Renga.IApplication>((name, _) => name switch
    {
      "get_Project" => Host.NewProject(projectId),
      "get_ActiveView" => NewView(),
      _ => throw new MissingMemberException(name)
    });
    var settings = new ViewCubeSettings { UserMovedWindow = true, DockOffsetX = -1600 };
    var window = new ViewCubeWindow(app, settings);
    var cube = Named<ViewCubeControl>(window, "CubeControl");
    var sync = Bind<Action>(window, "SyncFromRengaCamera");
    var key = Bind<Func<Key, ModifierKeys, bool, bool>>(cube, "HandleNavigationKey");
    try
    {
      sync();
      Click(Named<Button>(cube, "ScaleUpButton"));
      window.ApplySettings(settings);
      sync();
      Check(calls == 0 && settings.DockOffsetX == -1600, "Restoring appearance moved camera or dock");
      key(Key.D1, ModifierKeys.None, false);
      viewId++;
      sync();
      Check(calls == 0, "Animation leaked across 3D views");
      key(Key.Home, ModifierKeys.None, false);
      window.StopSync();
      sync();
      Check(calls == 0, "Hidden overlay kept animating");

      void Complete(object target)
      {
        int before = calls;
        Thread.Sleep(320);
        sync();
        var radial = new Vector3D(position.X - focus.X, position.Y - focus.Y, position.Z - focus.Z);
        Check(calls == before + 1 && (radial - 250 * Direction(target)).Length < 0.001,
          $"Incorrect target or changed zoom at {target}");
      }
      key(Key.D1, ModifierKeys.None, false);
      Complete(ViewCubeControl.CubeFace.Top);
      var menu = Bind<Func<ContextMenu>>(cube, "CreateViewsMenu")();
      var edge = ViewCubeControl.CubeEdge.BottomLeft;
      var item = menu.Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>())
        .Single(m => Equals(m.Tag, edge));
      item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
      Complete(edge);
      Click(Named<Button>(cube, "HomeButton"));
      Complete(ViewCubeControl.CubeCorner.TopFrontRight);
      Console.WriteLine("PASS: Release overlay with fresh simulated COM wrappers, face, edge, Home, focus, radius 250, view switch, stop");
    }
    finally
    {
      window.StopSync();
      window.Close();
    }
  }
}
