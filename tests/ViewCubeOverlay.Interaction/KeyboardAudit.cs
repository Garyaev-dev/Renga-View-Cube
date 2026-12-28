using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cube = ViewCubeOverlay.ViewCubeControl;

internal static partial class Program
{
  // KeyEventArgs requires a source. This object has no CompositionTarget,
  // never registers with WPF and never calls Focus or creates a native window.
  private sealed class DetachedSource(Visual visual) : PresentationSource
  {
    public override Visual RootVisual { get; set; } = visual;
    public override bool IsDisposed => false;
    protected override CompositionTarget GetCompositionTargetCore() => null!;
  }

  private static void CheckUnfocusedKeys()
  {
    var cube = new Cube();
    cube.Measure(new Size(196, 196));
    cube.Arrange(new Rect(0, 0, 196, 196));
    var events = Observe(cube);
    var source = new DetachedSource(cube);
    var button = Named<Button>(cube, "HomeButton");
    Check(!cube.IsKeyboardFocusWithin && PresentationSource.FromVisual(cube) == null,
      "Expected an unhosted, unfocused cube.");
    int observedRoutes = 0;
    cube.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, _) => observedRoutes++), true);
    foreach (UIElement origin in new UIElement[] { cube, button })
      foreach (Key k in new[] { Key.D1, Key.NumPad6, Key.Home })
      {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, k) { RoutedEvent = Keyboard.KeyDownEvent };
        origin.RaiseEvent(args);
        Check(!args.Handled && events.Count == 0, $"Unfocused cube consumed {k} from {origin.GetType().Name}.");
      }
    Check(observedRoutes == 6, "A synthetic routed event did not reach the cube.");

    // Test the command decoder independently of the real keyboard focus guard.
    var key = Bind<Func<Key, ModifierKeys, bool, bool>>(cube, "HandleNavigationKey");
    Key[] navigation = [Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6,
      Key.NumPad1, Key.NumPad2, Key.NumPad3, Key.NumPad4, Key.NumPad5, Key.NumPad6, Key.Home];
    ModifierKeys[] blocked = [ModifierKeys.Windows, ModifierKeys.Shift, ModifierKeys.Alt,
      ModifierKeys.Control, ModifierKeys.Control | ModifierKeys.Alt, ModifierKeys.Control | ModifierKeys.Shift];
    foreach (var k in navigation)
    {
      foreach (var modifiers in blocked)
        Check(!key(k, modifiers, false), $"Command decoder captured {modifiers}+{k}.");
      Check(key(k, ModifierKeys.None, true), $"Auto-repeat leaked through for {k}.");
    }
    foreach (var k in new[] { Key.D0, Key.D7, Key.NumPad0, Key.NumPad7, Key.Escape, Key.Tab,
                               Key.Left, Key.Right, Key.Enter, Key.Space })
      Check(!key(k, ModifierKeys.None, false), $"Unexpected command for {k}.");
    Check(events.Count == 0, "One of the ignored keys launched a command.");
    var center = Named<Viewport3D>(cube, "Viewport");
    var point = new Point(center.ActualWidth / 2, center.ActualHeight / 2);
    Bind<Action<Point>>(cube, "BeginPointer")(point);
    foreach (var k in navigation)
      Check(!key(k, ModifierKeys.None, false), $"Press was interrupted by {k}.");
    Check(!key(Key.Escape, ModifierKeys.Control, false) && key(Key.Escape, ModifierKeys.None, false),
      "Only plain Escape should cancel the pending gesture.");
    Bind<Action<Point>>(cube, "EndPointer")(point);
    Check(events.Count == 0 && !cube.IsKeyboardFocusWithin && !cube.IsMouseCaptureWithin,
      "A canceled key/pointer sequence changed navigation or input ownership.");
    Console.WriteLine("PASS: 6 unfocused WPF routes, 78 modified shortcuts, 13 repeats, 10 unrelated keys, press/escape.");
  }
}
