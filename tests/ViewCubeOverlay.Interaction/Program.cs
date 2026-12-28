using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using ViewCubeOverlay;
using Cube = ViewCubeOverlay.ViewCubeControl;
using Face = ViewCubeOverlay.ViewCubeControl.CubeFace;
using Edge = ViewCubeOverlay.ViewCubeControl.CubeEdge;
using Corner = ViewCubeOverlay.ViewCubeControl.CubeCorner;

internal static partial class Program
{
  private const int Width = 1280, Height = 720;
  private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
  private static readonly object[] Targets = [
    .. Enum.GetValues<Face>().Cast<object>(),
    .. Enum.GetValues<Edge>().Cast<object>(),
    .. Enum.GetValues<Corner>().Cast<object>()
  ];

  [STAThread]
  private static int Main(string[] args)
  {
    try
    {
      if (args is ["--displays"])
        return ReportDisplays();
      if (args.Length != 1)
        throw new ArgumentException("Pass an output directory for the PNG files.");
      string output = Directory.CreateDirectory(args[0]).FullName;
      Console.WriteLine($"WPF in memory, {typeof(Cube).Assembly.FullName}");
      CheckCommands();
      CheckCameraBoundary();
      CheckUnfocusedKeys();
      CheckActiveViews();
      Check(ProbeAmbiguousSwitches() == 0, "Cross-view camera write");
      CheckNarrowSettings(output);
      foreach (int percent in new[] { 100, 125, 150, 200 })
      {
        double scale = percent / 100d;
        Console.WriteLine($"Testing {percent}% ({96 * scale} dpi), {Width}x{Height}");
        foreach (string preset in new[] { ViewCubeSettings.PresetClassic, ViewCubeSettings.PresetRenga })
          CheckPointer(scale, preset);
        RenderCubes(scale, Path.Combine(output, $"cube-{percent}.png"));
        CheckPreview(scale, Path.Combine(output, $"settings-{percent}.png"));
      }
      Console.WriteLine("PASS: WPF interaction and preview. No native input, monitor switch or Renga session.");
      return 0;
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine(ex);
      return 1;
    }
  }

  private static void Check(bool ok, string description)
  {
    if (!ok) throw new InvalidOperationException(description);
  }

  // Exercise the same handlers as the UI without a presentation source, OS input or mouse capture.
  // Resolve only the test hooks of this build. Obfuscar may give different
  // signatures the same Unicode name. Do not trim that name (it may be a space).
  private static string MappedName(string member, bool field, Type? owner = null)
  {
    owner ??= typeof(Cube);
    string map = Path.Combine(AppContext.BaseDirectory, "Mapping.txt");
    if (!File.Exists(map)) throw new MissingMemberException(owner.FullName, member);
    string key = owner.FullName + "::" + member + (field ? " -> " : "[");
    var row = File.ReadLines(map).Single(line => line.Contains(key, StringComparison.Ordinal));
    int arrow = row.LastIndexOf(" -> ", StringComparison.Ordinal);
    return arrow < 0 ? member : row[(arrow + 4)..];
  }

  private static T Bind<T>(object instance, string method) where T : Delegate
  {
    Type type = instance.GetType();
    var signature = typeof(T).GetMethod("Invoke")!;
    var args = signature.GetParameters().Select(p => p.ParameterType).ToArray();
    var candidates = type.GetMethods(Private | BindingFlags.DeclaredOnly)
      .Where(m => !m.IsGenericMethod && m.ReturnType == signature.ReturnType &&
                  m.GetParameters().Select(p => p.ParameterType).SequenceEqual(args)).ToArray();
    var member = candidates.SingleOrDefault(m => m.Name == method);
    if (member == null)
    {
      string mapped = MappedName(method, false, type);
      member = candidates.Single(m => m.Name == mapped);
    }
    return member.CreateDelegate<T>(instance);
  }

  private static readonly Dictionary<string, FieldInfo> Fields = new();
  private static object? Field(Cube cube, string name)
  {
    if (!Fields.TryGetValue(name, out var field))
    {
      var type = name == "_baseMaterials" ? typeof(Dictionary<GeometryModel3D, Material>) : typeof(GeometryModel3D);
      var mapped = typeof(Cube).GetField(name, Private)?.Name ?? MappedName(name, true);
      field = typeof(Cube).GetFields(Private | BindingFlags.DeclaredOnly)
        .Single(f => f.Name == mapped && f.FieldType == type);
      Fields.Add(name, field);
    }
    return field.GetValue(cube);
  }

  private static T Named<T>(FrameworkElement owner, string name) where T : FrameworkElement =>
    owner.FindName(name) as T ?? throw new InvalidOperationException($"Missing {name} ({typeof(T).Name})");

  private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

  private static List<object> Observe(Cube cube)
  {
    var events = new List<object>();
    cube.FaceClicked += (_, face) => events.Add(face);
    cube.EdgeClicked += (_, edge) => events.Add(edge);
    cube.CornerClicked += (_, corner) => events.Add(corner);
    cube.HomeClicked += (_, _) => events.Add("Home");
    cube.ScaleStepRequested += (_, step) => events.Add(step);
    cube.ViewRotated += (_, _) => events.Add("Orbit");
    return events;
  }

  private static void Expect(List<object> events, object expected, string action)
  {
    Check(events.Count == 1 && Equals(events[0], expected),
      $"{action}: expected exactly one {expected}, got [{string.Join(", ", events)}]");
    events.Clear();
  }

  private static void CheckCommands()
  {
    var cube = new Cube();
    var events = Observe(cube);
    Check(cube.Focusable, "Cube cannot receive keyboard focus.");
    foreach (string name in new[] { "HomeButton", "ScaleUpButton", "ScaleDownButton", "ViewsButton" })
    {
      var button = Named<Button>(cube, name);
      Check(button.Focusable && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)),
        $"{name} needs keyboard access and an accessible name.");
    }
    Click(Named<Button>(cube, "HomeButton"));
    Expect(events, "Home", "Home button");
    Click(Named<Button>(cube, "ScaleUpButton"));
    Expect(events, 1, "Scale up");
    Click(Named<Button>(cube, "ScaleDownButton"));
    Expect(events, -1, "Scale down");

    var menu = Bind<Func<ContextMenu>>(cube, "CreateViewsMenu")();
    var parents = menu.Items.OfType<MenuItem>().ToArray();
    var items = parents.SelectMany(p => p.Items.OfType<MenuItem>()).ToArray();
    Check(items.Length == 26 && Targets.Length == 26, "Expected 6 faces, 12 edges and 8 corners.");
    foreach (object target in Targets)
    {
      var item = items.Single(m => Equals(m.Tag, target));
      item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
      Expect(events, target, "Menu");
    }
    parents.Single(p => !p.HasItems).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Expect(events, "Home", "Home menu");
    Check(!menu.IsOpen, "Menu must stay closed.");

    var key = Bind<Func<Key, ModifierKeys, bool, bool>>(cube, "HandleNavigationKey");
    Face[] order = [Face.Top, Face.Bottom, Face.Front, Face.Back, Face.Right, Face.Left];
    foreach (var first in new[] { Key.D1, Key.NumPad1 })
      for (int i = 0; i < order.Length; i++)
      {
        var k = (Key)((int)first + i);
        Check(key(k, ModifierKeys.None, false), $"Unrecognized shortcut {k}");
        Expect(events, order[i], k.ToString());
      }
    Check(key(Key.Home, ModifierKeys.None, false), "Home was ignored.");
    Expect(events, "Home", "Home key");
    foreach (var mod in new[] { ModifierKeys.Shift, ModifierKeys.Control, ModifierKeys.Alt })
      Check(!key(Key.D1, mod, false), $"Intercepted {mod}+1");
    key(Key.Home, ModifierKeys.None, true);
    key(Key.D3, ModifierKeys.None, true);
    Check(!key(Key.Tab, ModifierKeys.None, false) && events.Count == 0,
      "Tab, modified shortcuts or auto-repeat triggered navigation.");
    Console.WriteLine("PASS: buttons, 26 menu targets + Home, row/numpad 1-6, Home, Tab and shortcut guards");
  }

  // Independent expected direction from the public names, e.g. TopFrontRight = (+1,-1,+1).
  private static Vector3D Direction(object target)
  {
    string label = target.ToString()!;
    int Axis(string positive, string negative) => label.Contains(positive) ? 1 : label.Contains(negative) ? -1 : 0;
    var direction = new Vector3D(Axis("Right", "Left"), Axis("Back", "Front"), Axis("Top", "Bottom"));
    direction.Normalize();
    return direction;
  }

  private static Point AimAt(Cube cube, object target)
  {
    var direction = Direction(target);
    var up = Math.Abs(direction.Z) > 0.99 ? new Vector3D(0, 1, 0) : new Vector3D(0, 0, 1);
    cube.UpdateCameraSync(-direction, up);
    var viewport = Named<Viewport3D>(cube, "Viewport");
    Check(viewport.ActualWidth > 0 && viewport.ActualHeight > 0, "Empty 3D viewport.");
    return new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
  }

  private static void CheckPointer(double scale, string preset)
  {
    var settings = new ViewCubeSettings();
    settings.ApplyPreset(preset);
    var cube = new Cube();
    cube.ApplyAppearance(settings);
    Layout(cube, new Size(settings.WindowWidth, settings.WindowWidth), scale);
    Check(Math.Abs(VisualTreeHelper.GetDpi(Named<Viewport3D>(cube, "Viewport")).DpiScaleX - scale) < 1e-6,
      $"Pointer viewport did not inherit DPI {scale}");
    var events = Observe(cube);
    var begin = Bind<Action<Point>>(cube, "BeginPointer");
    var end = Bind<Action<Point>>(cube, "EndPointer");
    var cancel = Bind<Action>(cube, "CancelPointer");
    var key = Bind<Func<Key, ModifierKeys, bool, bool>>(cube, "HandleNavigationKey");
    var hover = Bind<Action<Point>>(cube, "UpdateHover");
    var outside = new Point(-10, -10);
    foreach (object target in Targets)
    {
      var center = AimAt(cube, target);
      var selected = Field(cube, "_activeModel") as GeometryModel3D
        ?? throw new InvalidOperationException($"{preset}/{target}: selection missing");
      var active = selected.Material;
      var original = (IDictionary<GeometryModel3D, Material>)Field(cube, "_baseMaterials")!;
      if (preset == ViewCubeSettings.PresetClassic && target is Edge or Corner)
        CheckOutwardNormals((MeshGeometry3D)selected.Geometry, target);
      Check(active != original[selected], $"{preset}/{target}: selection invisible.");
      hover(center);
      Check(cube.Cursor == Cursors.Hand && Field(cube, "_hoveredModel") == selected && selected.Material != active,
        $"{preset}/{target}: hover must override selection.");
      hover(outside);
      Check(cube.Cursor == Cursors.Arrow && Field(cube, "_hoveredModel") == null && selected.Material == active,
        $"{preset}/{target}: cursor or selection was not restored.");
      begin(center);
      end(center);
      Expect(events, target, $"{preset} viewport center");
      begin(center);
      cancel();
      end(center);
      begin(center);
      end(outside);
      begin(outside);
      end(center);
      begin(center);
      Check(key(Key.Escape, ModifierKeys.None, false), "Escape did not cancel the press.");
      end(center);
      if (target is Face)
      {
        // Still on the same face, but over the click tolerance even without MouseMove.
        begin(center);
        end(new Point(center.X + 7, center.Y));
      }
      hover(outside);
      Check(events.Count == 0, $"{preset}/{target}: a canceled gesture or miss navigated.");
    }
    Console.WriteLine($"PASS: {preset}, 26 center picks, selected/hover/cursor, cancel and miss");
  }

  private static void CheckOutwardNormals(MeshGeometry3D mesh, object target)
  {
    var center = mesh.Bounds.Location + new Vector3D(mesh.Bounds.SizeX, mesh.Bounds.SizeY, mesh.Bounds.SizeZ) * 0.5;
    var indices = mesh.TriangleIndices;
    for (int i = 0; i < indices.Count; i += 3)
    {
      var a = mesh.Positions[indices[i]];
      var b = mesh.Positions[indices[i+1]];
      var c = mesh.Positions[indices[i+2]];
      var normal = Vector3D.CrossProduct(b - a, c - a);
      Check(Vector3D.DotProduct(normal, a - center) > 0, $"{target}: inward marker triangle {i/3}.");
    }
  }

  private static void Layout(FrameworkElement root, Size size, double scale)
  {
    // Build the UserControl and TabControl templates before propagating DPI.
    // A disconnected visual tree has no HwndTarget to update late children.
    root.Measure(size);
    root.Arrange(new Rect(size));
    root.UpdateLayout();
    VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
    Check(Math.Abs(VisualTreeHelper.GetDpi(root).DpiScaleX - scale) < 1e-6,
      $"Root DPI mismatch: expected {scale}, actual {VisualTreeHelper.GetDpi(root).DpiScaleX}.");
    root.InvalidateMeasure();
    root.Measure(size);
    root.Arrange(new Rect(size));
    root.UpdateLayout();
  }

  private static void RenderCubes(double scale, string path)
  {
    var size = new Size(Width / scale, Height / scale);
    var grid = new UniformGrid { Rows = 2, Columns = 3, Background = Brushes.AliceBlue };
    var side = Math.Floor(size.Height / 2 - 32);
    object[] targets = [Face.Front, Edge.TopFront, Corner.TopFrontRight];
    string[] names = ["Грань", "Ребро", "Угол"];
    var cubes = new List<Cube>();
    for (int i = 0; i < 6; i++)
    {
      var cube = new Cube { Width = side, Height = side };
      var settings = new ViewCubeSettings();
      settings.ApplyPreset(i < 3 ? ViewCubeSettings.PresetClassic : ViewCubeSettings.PresetRenga);
      cube.ApplyAppearance(settings);
      cubes.Add(cube);
      var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
      stack.Children.Add(cube);
      stack.Children.Add(new TextBlock
      {
        Text = names[i % 3] + (i < 3 ? " · выбор" : " · наведение"),
        FontSize = 13, Foreground = Brushes.DarkSlateGray, TextAlignment = TextAlignment.Center
      });
      grid.Children.Add(stack);
    }
    Layout(grid, size, scale);
    for (int i = 0; i < cubes.Count; i++)
    {
      var center = AimAt(cubes[i], targets[i % 3]);
      if (i >= 3)
        Bind<Action<Point>>(cubes[i], "UpdateHover")(center);
    }
    SaveFrame(grid, scale, path, cubes);
  }

  private static void CheckNarrowSettings(string output)
  {
    var window = new SettingsWindow(new ViewCubeSettings());
    var preview = Named<Cube>(window, "PreviewCube");
    var tab = Named<TabItem>(window, "PreviewPage");
    var pages = Named<TabControl>(window, "Pages");
    var swatch = Named<ColorField>(window, "FaceTop");
    var host = Named<ContentControl>(window, "PreviewHost");
    var content = (FrameworkElement)window.Content;
    window.Content = null;
    var panel = new Border { Child = content, Resources = window.Resources, Background = window.Background,
      HorizontalAlignment = HorizontalAlignment.Center, Height = 336 };
    var root = new Grid { Background = Brushes.SlateGray };
    root.Children.Add(panel);
    var size = new Size(640, 360);
    foreach (var width in new[] { 540, 450, 360, 540 })
    {
      Check(width >= window.MinWidth, "Settings minimum width exceeds available DIP");
      panel.Width = width - 16; // allow for non-client borders
      Layout(root, size, 2);
      Check(swatch.ActualWidth >= swatch.MinWidth && pages.ActualWidth >= 308,
        "Narrow settings lost color controls");
      if (width == 540)
      {
        Check(tab.Visibility == Visibility.Collapsed && host.Content != null && pages.SelectedIndex == 0,
          "Wide layout did not restore preview");
        continue;
      }
      Check(tab.Visibility == Visibility.Visible && host.Content == null, "Missing preview tab");
      if (width == 450)
        SaveFrame(root, 2, Path.Combine(output, "narrow-settings.png"), []);
      tab.IsSelected = true;
      Layout(root, size, 2);
      Check(root.IsAncestorOf(preview) && preview.ActualWidth > 0, "Compact preview not reachable");
      if (width == 450)
        SaveFrame(root, 2, Path.Combine(output, "narrow-preview.png"), [preview]);
      if (width == 450) pages.SelectedIndex = 0;
    }
    window.Close();
    Console.WriteLine("PASS: WPF 200% wide/narrow/wide settings, preview tab, 1080/900/720 px");
  }

  private static void CheckPreview(double scale, string path)
  {
    var settings = new ViewCubeSettings { CubeScale = 1.3 };
    var window = new SettingsWindow(settings);
    var preview = Named<Cube>(window, "PreviewCube");
    var preset = Named<Button>(window, "PresetRenga");
    int changes = 0;
    window.SettingsChanged += (_, _) => changes++;
    window.ScaleChanged += (_, _) => changes++;

    // Test the actual content and styles, with no Window.Show, native HWND or Renga owner.
    var size = new Size(Width / scale, Height / scale);
    var content = (FrameworkElement)window.Content;
    window.Content = null;
    var panel = new Border
    {
      Child = content, Resources = window.Resources, Background = window.Background,
      UseLayoutRounding = window.UseLayoutRounding,
      Width = Math.Min(window.Width, size.Width), Height = Math.Min(window.Height, size.Height),
      HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    var root = new Grid { Background = Brushes.SlateGray };
    root.Children.Add(panel);
    Layout(root, size, scale);
    var viewport = Named<Viewport3D>(preview, "Viewport");
    Vector3D Look() => ((PerspectiveCamera)viewport.Camera).LookDirection;
    Check(viewport.ActualWidth > 0 && viewport.ActualHeight > 0 && preview.IsHitTestVisible,
      "Settings preview did not participate in layout or input.");
    var key = Bind<Func<Key, ModifierKeys, bool, bool>>(preview, "HandleNavigationKey");
    Check(key(Key.D3, ModifierKeys.None, false) && (Look() + Direction(Face.Front)).Length < 1e-6,
      "Settings preview did not switch to Front.");
    Click(Named<Button>(preview, "HomeButton"));
    Check((Look() + Direction(Corner.TopFrontRight)).Length < 1e-6, "Preview Home did not return to isometry.");
    Click(Named<Button>(preview, "ScaleUpButton"));
    Check(changes == 0 && Math.Abs(settings.CubeScale - 1.3) < 1e-6,
      "Preview scaling leaked into the overlay settings.");
    Click(Named<Button>(preview, "ScaleDownButton"));
    Check(changes == 0 && Math.Abs(settings.CubeScale - 1.3) < 1e-6,
      "Preview navigation changed the overlay preferences.");

    var firstModel = Field(preview, "_activeModel");
    Click(preset);
    Check(settings.IsChamferedShape() && changes == 1 && firstModel != null &&
          Field(preview, "_activeModel") is GeometryModel3D current && current != firstModel,
      "Renga preset did not refresh the preview and raise a single notification.");
    SaveFrame(root, scale, path, [preview]);
    window.Close();
    Console.WriteLine("PASS: preview Front, Home, local scale isolation and Renga preset");
  }

  private static void SaveFrame(FrameworkElement root, double scale, string path, IEnumerable<Cube> cubes)
  {
    root.UpdateLayout();
    var image = new RenderTargetBitmap(Width, Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
    image.Render(root);
    foreach (var cube in cubes)
    {
      var viewport = Named<Viewport3D>(cube, "Viewport");
      Check(Math.Abs(VisualTreeHelper.GetDpi(viewport).DpiScaleX - scale) < 1e-6,
        $"Viewport DPI mismatch: expected {scale}, actual {VisualTreeHelper.GetDpi(viewport).DpiScaleX}.");
      var center = viewport.TranslatePoint(new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2), root);
      int radius = (int)(0.18 * Math.Min(viewport.ActualWidth, viewport.ActualHeight) * scale);
      int x = (int)(center.X * scale), y = (int)(center.Y * scale);
      Check(radius >= 3 && x >= radius && y >= radius && x + radius <= Width && y + radius <= Height,
        $"{path}: viewport center clipped or too small.");
      int side = 2 * radius;
      var pixels = new int[side * side];
      image.CopyPixels(new Int32Rect(x - radius, y - radius, side, side), pixels, side * 4, 0);
      Check(pixels.Any(pixel => pixel != pixels[0]), $"{path}: flat 3D viewport.");
    }
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(image));
    using var file = File.Create(path);
    encoder.Save(file);
    Console.WriteLine(path);
  }
}
