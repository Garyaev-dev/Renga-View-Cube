using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using static ViewCubeOverlay.OverlayPlacement;

namespace ViewCubeOverlay
{
  public partial class ViewCubeWindow : Window
  {
    private readonly Renga.IApplication m_app;
    private ViewCubeSettings m_settings;
    private IntPtr m_rengaMainHwnd = IntPtr.Zero;

    private System.Windows.Threading.DispatcherTimer _timer;

    private Renga.FloatPoint3D? _lastCamPosition;
    private Renga.FloatPoint3D? _lastCamFocus;
    private Renga.FloatVector3D? _lastCamUp;

    // Renga can dispatch a view change inside a COM property getter. A view
    // number alone is not unique across projects, or even across reopenings.
    private sealed record CameraCommand(long Generation, string ProjectId,
      int ViewId, Renga.ICamera3D Camera);
    private long _generation;
    private CameraCommand _animation;
    private DateTime _animStart;
    private readonly TimeSpan _animDuration = TimeSpan.FromMilliseconds(280);
    private Renga.FloatPoint3D _animStartPos;
    private Renga.FloatPoint3D _animTargetPos;
    private Renga.FloatPoint3D _animFocus;
    private Renga.FloatVector3D _animStartUp;
    private Renga.FloatVector3D _animTargetUp;
    private double _animDistance;

    private bool _userMovedWindow;
    private bool _isDragging;
    private double _dockOffsetX;
    private double _dockOffsetY;
    private int _tickCounter;
    private SettingsWindow _settingsUi;

    public event EventHandler DockChanged;
    public event EventHandler AppearanceChanged;

    public ViewCubeWindow(Renga.IApplication app, ViewCubeSettings settings)
    {
      m_app = app;
      m_settings = settings ?? new ViewCubeSettings();
      InitializeComponent();

      ApplySettings(m_settings);

      CubeControl.FaceClicked += CubeControl_FaceClicked;
      CubeControl.CornerClicked += CubeControl_CornerClicked;
      CubeControl.EdgeClicked += CubeControl_EdgeClicked;
      CubeControl.ViewRotated += CubeControl_ViewRotated;
      CubeControl.HomeClicked += CubeControl_HomeClicked;
      CubeControl.ScaleStepRequested += CubeControl_ScaleStepRequested;

      _timer = new System.Windows.Threading.DispatcherTimer
      {
        Interval = TimeSpan.FromMilliseconds(33)
      };
      _timer.Tick += Timer_Tick;
    }

    public void ApplySettings(ViewCubeSettings settings)
    {
      m_settings = settings ?? new ViewCubeSettings();
      _userMovedWindow = m_settings.UserMovedWindow;
      _dockOffsetX = m_settings.DockOffsetX;
      _dockOffsetY = m_settings.DockOffsetY;
      ApplyAppearance(persist: false, reposition: true, rebuildCube: true);
    }

    public void WriteDockTo(ViewCubeSettings settings)
    {
      if (settings == null)
        return;

      settings.UserMovedWindow = _userMovedWindow;
      settings.DockOffsetX = _dockOffsetX;
      settings.DockOffsetY = _dockOffsetY;
    }

    public void SetRengaMainWindowHandle(int hwnd)
    {
      m_rengaMainHwnd = (IntPtr)hwnd;
      AttachOwner();
    }

    internal void FocusCube() => CubeControl.Focus();

    public void StartSync()
    {
      if (_timer != null && !_timer.IsEnabled)
        _timer.Start();
    }

    public void StopSync()
    {
      CancelCommand();
      _lastCamPosition = null;
      _timer?.Stop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
      base.OnSourceInitialized(e);
      // Не ставить RenderMode.SoftwareOnly: layered software поверх OpenGL/D3D
      // Renga заставляет DWM композитить кадр на CPU и убивает FPS.
      // Белый квад Viewport3D в AllowsTransparency прячется только на время DragMove.
      AttachOwner();
      PositionOverRenga();
    }

    protected override void OnContentRendered(EventArgs e)
    {
      base.OnContentRendered(e);
      if (IsVisible && m_rengaMainHwnd != IntPtr.Zero)
        PositionOverRenga();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
      base.OnDpiChanged(oldDpi, newDpi);
      // Refit after WPF has applied the new DPI, without waiting for a timer
      // tick or persisting any of the intermediate window coordinates.
      Dispatcher.BeginInvoke(new Action(() =>
      {
        if (IsVisible && !_isDragging)
          PositionOverRenga();
      }));
    }

    protected override void OnClosed(EventArgs e)
    {
      CloseSettingsUi();
      WriteDockTo(m_settings);
      StopSync();
      _timer = null;
      base.OnClosed(e);
    }

    private void AttachOwner()
    {
      if (m_rengaMainHwnd == IntPtr.Zero || !IsInitialized)
        return;

      try
      {
        var helper = new WindowInteropHelper(this)
        {
          Owner = m_rengaMainHwnd
        };
      }
      catch
      {
        // HWND мог стать недействительным при закрытии.
      }
    }

    private void Timer_Tick(object sender, EventArgs e)
    {
      if (!IsVisible)
        return;
      try
      {
        SyncFromRengaCamera();
      }
      catch (COMException)
      {
        // A view may disappear between reading its camera and applying a frame.
        CancelCommand();
        _lastCamPosition = null;
      }

      if (_isDragging)
        return;

      _tickCounter++;
      if (_tickCounter % 3 == 0)
        PositionOverRenga();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
      if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
      {
        e.Handled = true;
        _isDragging = true;
        CubeControl.SetViewportHidden(true);
        try
        {
          bool canCapture = TryGetDockRects(out _, out var before);
          DragMove();
          if (!canCapture || !RememberDockOffset(before))
            return;
          _userMovedWindow = true;
          WriteDockTo(m_settings);
          DockChanged?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
          // DragMove может бросить, если кнопка уже отпущена.
        }
        finally
        {
          _isDragging = false;
          CubeControl.SetViewportHidden(false);
        }
      }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
      Close();
    }

    private void ResetDockButton_Click(object sender, RoutedEventArgs e)
    {
      _userMovedWindow = false;
      _dockOffsetX = 0;
      _dockOffsetY = 0;
      WriteDockTo(m_settings);
      PositionOverRenga();
      DockChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
      OpenSettings();
    }

    private void SettingsMenu_Click(object sender, RoutedEventArgs e)
    {
      OpenSettings();
    }

    private void ScaleUpMenu_Click(object sender, RoutedEventArgs e)
    {
      ChangeScaleBySteps(1);
    }

    private void ScaleDownMenu_Click(object sender, RoutedEventArgs e)
    {
      ChangeScaleBySteps(-1);
    }

    private void PresetClassicMenu_Click(object sender, RoutedEventArgs e)
    {
      ApplyPreset(ViewCubeSettings.PresetClassic);
    }

    private void PresetNeutralMenu_Click(object sender, RoutedEventArgs e)
    {
      ApplyPreset(ViewCubeSettings.PresetNeutral);
    }

    private void PresetContrastMenu_Click(object sender, RoutedEventArgs e)
    {
      ApplyPreset(ViewCubeSettings.PresetContrast);
    }

    private void PresetRengaMenu_Click(object sender, RoutedEventArgs e)
    {
      ApplyPreset(ViewCubeSettings.PresetRenga);
    }

    private void ShowLabelsMenu_Click(object sender, RoutedEventArgs e)
    {
      if (m_settings == null)
        return;
      m_settings.ShowLabels = ShowLabelsMenu.IsChecked;
      ApplyAppearance(persist: true, reposition: false, rebuildCube: true);
    }

    private void CompactChromeMenu_Click(object sender, RoutedEventArgs e)
    {
      if (m_settings == null)
        return;
      m_settings.CompactChrome = CompactChromeMenu.IsChecked;
      ApplyAppearance(persist: true, reposition: true, rebuildCube: false);
    }

    private void CubeControl_ScaleStepRequested(object sender, int steps)
    {
      ChangeScaleBySteps(steps);
    }

    private void ChangeScaleBySteps(int steps)
    {
      if (m_settings == null || !m_settings.ChangeScaleBySteps(steps))
        return;
      ApplyAppearance(persist: true, reposition: true, rebuildCube: false);
    }

    private void ApplyPreset(string preset)
    {
      if (m_settings == null)
        return;
      m_settings.ApplyPreset(preset);
      ApplyAppearance(persist: true, reposition: false, rebuildCube: true);
      _settingsUi?.LoadFromSettings();
    }

    private void ApplyAppearance(bool persist, bool reposition, bool rebuildCube)
    {
      if (m_settings == null)
        return;

      Width = m_settings.WindowWidth;
      Height = m_settings.WindowHeight;
      ApplyChrome();
      if (rebuildCube)
        CubeControl.ApplyAppearance(m_settings);
      ShowLabelsMenu.IsChecked = m_settings.ShowLabels;
      CompactChromeMenu.IsChecked = m_settings.CompactChrome;
      if (_settingsUi != null && _settingsUi.IsLoaded && !_settingsUi.IsActive)
        _settingsUi.LoadFromSettings();

      if (reposition && IsVisible)
        PositionOverRenga();

      if (persist)
      {
        WriteDockTo(m_settings);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    private void ApplyChrome()
    {
      bool compact = m_settings != null && m_settings.CompactChrome;
      double scale = m_settings != null ? m_settings.CubeScale : 1.0;
      double titleH = compact ? 20 : Math.Max(20, 24 * Math.Min(1.0, scale));
      TitleBar.Height = titleH;
      TitleBar.Background = compact
        ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x70, 0, 0, 0))
        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x90, 0, 0, 0));
      TitleText.Visibility = compact || Width < 168 ? Visibility.Collapsed : Visibility.Visible;
      TitleText.FontSize = compact ? 10 : 11;
      CubeControl.Margin = new Thickness(0, titleH, 0, 0);
    }

    private void OpenSettings()
    {
      if (m_settings == null)
        return;

      if (_settingsUi != null && _settingsUi.IsLoaded)
      {
        _settingsUi.LoadFromSettings();
        FitSettingsWindow(_settingsUi);
        _settingsUi.Activate();
        return;
      }

      _settingsUi = new SettingsWindow(m_settings)
      {
        Owner = this
      };
      _settingsUi.SettingsChanged += SettingsUi_SettingsChanged;
      _settingsUi.ScaleChanged += SettingsUi_ScaleChanged;
      _settingsUi.Closed += SettingsUi_Closed;
      _settingsUi.Loaded += (sender, _) => FitSettingsWindow((Window)sender);
      _settingsUi.SourceInitialized += (sender, _) =>
      {
        var dialog = (Window)sender;
        var source = HwndSource.FromHwnd(new WindowInteropHelper(dialog).Handle);
        if (source == null) return;
        IntPtr DisplayChange(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
        {
          // WM_DISPLAYCHANGE and WM_SETTINGCHANGE also cover same-DPI
          // disconnections and changes to the taskbar work area.
          if (message is 0x007E or 0x001A)
            dialog.Dispatcher.BeginInvoke(new Action(() => FitSettingsWindow(dialog)));
          return IntPtr.Zero;
        }
        source.AddHook(DisplayChange);
        dialog.Closed += (_, _) =>
        {
          if (!source.IsDisposed) source.RemoveHook(DisplayChange);
        };
      };
      _settingsUi.DpiChanged += (sender, _) =>
      {
        var dialog = (Window)sender;
        dialog.Dispatcher.BeginInvoke(new Action(() => FitSettingsWindow(dialog)));
      };
      _settingsUi.Show();
    }

    private static void FitSettingsWindow(Window dialog)
    {
      if (!dialog.IsVisible || dialog.WindowState != WindowState.Normal)
        return;
      var hwnd = new WindowInteropHelper(dialog).Handle;
      if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect))
        return;
      if (!TryWorkArea(MonitorFromRect(ref rect, 2), out var work))
        return;
      var dpi = VisualTreeHelper.GetDpi(dialog);
      dialog.MaxWidth = Math.Max(dialog.MinWidth, Math.Floor((work.Right - work.Left) / dpi.DpiScaleX));
      dialog.MaxHeight = Math.Max(dialog.MinHeight, Math.Floor((work.Bottom - work.Top) / dpi.DpiScaleY));
      dialog.UpdateLayout();
      if (!GetWindowRect(hwnd, out rect))
        return;
      var pin = new Anchor(rect.Right, rect.Bottom);
      var (left, top) = Resolve(pin, 1, pin, work, rect.Right - rect.Left, rect.Bottom - rect.Top);
      if (left != rect.Left || top != rect.Top)
        SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x0200);
    }

    private void SettingsUi_SettingsChanged(object sender, EventArgs e)
    {
      ApplyAppearance(persist: true, reposition: true, rebuildCube: true);
    }

    private void SettingsUi_ScaleChanged(object sender, EventArgs e)
    {
      ApplyAppearance(persist: true, reposition: true, rebuildCube: false);
    }

    private void SettingsUi_Closed(object sender, EventArgs e)
    {
      if (_settingsUi != null)
      {
        _settingsUi.SettingsChanged -= SettingsUi_SettingsChanged;
        _settingsUi.ScaleChanged -= SettingsUi_ScaleChanged;
        _settingsUi.Closed -= SettingsUi_Closed;
      }
      _settingsUi = null;
    }

    private void CloseSettingsUi()
    {
      if (_settingsUi == null)
        return;
      _settingsUi.SettingsChanged -= SettingsUi_SettingsChanged;
      _settingsUi.ScaleChanged -= SettingsUi_ScaleChanged;
      _settingsUi.Closed -= SettingsUi_Closed;
      try
      {
        if (_settingsUi.IsLoaded)
          _settingsUi.Close();
      }
      catch
      {
      }
      _settingsUi = null;
    }

    // Use the same Win32 coordinate space for owner, overlay and work area.
    // Only the relative offset is in DIPs. Never scale the desktop origin.
    private bool TryGetDockRects(out RECT owner, out RECT cube)
    {
      owner = cube = default;
      var handle = new WindowInteropHelper(this).Handle;
      return handle != IntPtr.Zero && m_rengaMainHwnd != IntPtr.Zero &&
        !IsIconic(m_rengaMainHwnd) &&
        GetWindowRect(m_rengaMainHwnd, out owner) &&
        GetWindowRect(handle, out cube) &&
        owner.Right > owner.Left && owner.Bottom > owner.Top &&
        cube.Right > cube.Left && cube.Bottom > cube.Top;
    }

    private double OwnerScale()
    {
      if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
        return 1.0;
      var dpi = GetDpiForWindow(m_rengaMainHwnd);
      return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    private bool RememberDockOffset(RECT before)
    {
      if (!TryGetDockRects(out var owner, out var cube) ||
          (cube.Left == before.Left && cube.Top == before.Top))
        return false;
      (_dockOffsetX, _dockOffsetY) = Capture(new Anchor(owner.Right, owner.Bottom),
        new Anchor(cube.Right, cube.Bottom), OwnerScale());
      return true;
    }

    private void PositionOverRenga()
    {
      if (_isDragging || !TryGetDockRects(out var owner, out var cube))
        return;

      // The next sync samples the actual size again after WM_DPICHANGED.
      int width = cube.Right - cube.Left;
      int height = cube.Bottom - cube.Top;
      double scale = OwnerScale();
      var origin = new Anchor(owner.Right, owner.Bottom);
      var monitor = IntPtr.Zero;
      Anchor? requested = _userMovedWindow ? Preferred(origin, scale, _dockOffsetX, _dockOffsetY) : null;
      if (requested is Anchor pin)
      {
        var area = Probe(pin, m_settings.WindowWidth, m_settings.WindowHeight, scale);
        var probe = new RECT { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
        monitor = MonitorFromRect(ref probe, 0); // largest intersection, null if disconnected
      }
      if (!TryWorkArea(monitor, out var work))
      {
        requested = null;
        if (!TryWorkArea(MonitorFromRect(ref owner, 2), out work))
          return;
      }
      // Fit large cubes on short displays without changing the saved scale.
      var dpi = VisualTreeHelper.GetDpi(this);
      double fit = FitScale(work, m_settings.WindowWidth, m_settings.WindowHeight,
                            dpi.DpiScaleX, dpi.DpiScaleY);
      double maxWidth = fit < 1 ? m_settings.WindowWidth * fit : double.PositiveInfinity;
      double maxHeight = fit < 1 ? m_settings.WindowHeight * fit : double.PositiveInfinity;
      if (MaxWidth != maxWidth) MaxWidth = maxWidth;
      if (MaxHeight != maxHeight) MaxHeight = maxHeight;
      var (left, top) = Resolve(origin, scale, requested, work, width, height);
      if (left != cube.Left || top != cube.Top)
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, left, top, 0, 0,
                     0x0001 | 0x0004 | 0x0010 | 0x0200); // NOSIZE | NOZORDER | NOACTIVATE | NOOWNERZORDER
    }

    private static bool TryWorkArea(IntPtr monitor, out Area work)
    {
      work = default;
      var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
      if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        return false;
      work = new Area(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
      return work.Right > work.Left && work.Bottom > work.Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
      public int Size;
      public RECT Monitor, Work;
      public int Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    private void SyncFromRengaCamera()
    {
      if (_animation is CameraCommand command)
      {
        var elapsed = DateTime.Now - _animStart;
        double rawT = _animDuration.TotalMilliseconds <= 0
          ? 1.0
          : Math.Min(1.0, Math.Max(0.0, elapsed.TotalMilliseconds / _animDuration.TotalMilliseconds));
        double t = CameraMath.SmoothStep(rawT);

        var startDir = new Vector3D(
          _animFocus.X - _animStartPos.X,
          _animFocus.Y - _animStartPos.Y,
          _animFocus.Z - _animStartPos.Z);
        var targetDir = new Vector3D(
          _animFocus.X - _animTargetPos.X,
          _animFocus.Y - _animTargetPos.Y,
          _animFocus.Z - _animTargetPos.Z);

        var frame = CameraMath.InterpolateFrame(startDir,
          new Vector3D(_animStartUp.X, _animStartUp.Y, _animStartUp.Z), targetDir,
          new Vector3D(_animTargetUp.X, _animTargetUp.Y, _animTargetUp.Z), t);
        var pos = CameraMath.Offset(_animFocus, -frame.Look.X * _animDistance,
          -frame.Look.Y * _animDistance, -frame.Look.Z * _animDistance);
        var up = CameraMath.Vec(frame.Up.X, frame.Up.Y, frame.Up.Z);
        var focus = _animFocus;

        if (!WriteCamera(command, focus, pos, up))
          return;

        var dirAnim = new Vector3D(focus.X - pos.X, focus.Y - pos.Y, focus.Z - pos.Z);
        if (dirAnim.LengthSquared > 1e-6)
        {
          dirAnim.Normalize();
          CubeControl.UpdateCameraSync(
            new Vector3D(dirAnim.X, dirAnim.Y, dirAnim.Z),
            new Vector3D(up.X, up.Y, up.Z));
        }

        _lastCamPosition = pos;
        _lastCamFocus = focus;
        _lastCamUp = up;

        if (rawT >= 1.0 && ReferenceEquals(command, _animation))
          _animation = null;

        return;
      }

      long generation = _generation;
      if (!TryGetCamera(out _, out _, out var cam))
        return;

      var posCurrent = cam.Position;
      var focusCurrent = cam.FocusPoint;
      var upCurrent = cam.UpVector;
      if (generation != _generation)
        return;

      if (_lastCamPosition.HasValue &&
          _lastCamFocus.HasValue &&
          _lastCamUp.HasValue &&
          IsSameCameraState(posCurrent, focusCurrent, upCurrent,
                            _lastCamPosition.Value,
                            _lastCamFocus.Value,
                            _lastCamUp.Value))
      {
        return;
      }

      _lastCamPosition = posCurrent;
      _lastCamFocus = focusCurrent;
      _lastCamUp = upCurrent;

      var dir = new Vector3D(focusCurrent.X - posCurrent.X, focusCurrent.Y - posCurrent.Y, focusCurrent.Z - posCurrent.Z);
      if (dir.LengthSquared < 1e-6)
        return;
      dir.Normalize();

      CubeControl.UpdateCameraSync(
        new Vector3D(dir.X, dir.Y, dir.Z),
        new Vector3D(upCurrent.X, upCurrent.Y, upCurrent.Z));
    }

    private static bool IsSameCameraState(
      Renga.FloatPoint3D pos, Renga.FloatPoint3D focus, Renga.FloatVector3D up,
      Renga.FloatPoint3D lastPos, Renga.FloatPoint3D lastFocus, Renga.FloatVector3D lastUp)
    {
      const double posEpsSq = 1e-4;
      const double focusEpsSq = 1e-4;
      const double upEpsSq = 1e-6;

      return CameraMath.DistanceSquared(pos, lastPos) < posEpsSq &&
             CameraMath.DistanceSquared(focus, lastFocus) < focusEpsSq &&
             CameraMath.DistanceSquared(up, lastUp) < upEpsSq;
    }

    private void CubeControl_FaceClicked(object sender, ViewCubeControl.CubeFace face)
    {
      ApplyFaceView(face);
    }

    private void CubeControl_CornerClicked(object sender, ViewCubeControl.CubeCorner corner)
    {
      ApplyCornerView(corner);
    }

    private void CubeControl_EdgeClicked(object sender, ViewCubeControl.CubeEdge edge)
    {
      ApplyEdgeView(edge);
    }

    private void CubeControl_ViewRotated(object sender, ViewCubeControl.ViewRotationEventArgs e)
    {
      if (!ReadCommand(out var command, out _, out var focus, out _, out double d))
        return;

      var dir = e.Direction;

      var pos = new Renga.FloatPoint3D
      {
        X = (float)(focus.X - dir.X * d),
        Y = (float)(focus.Y - dir.Y * d),
        Z = (float)(focus.Z - dir.Z * d)
      };

      var up = CameraMath.Vec(0, 0, 1);
      if (!WriteCamera(command, focus, pos, up))
        return;

      _lastCamPosition = pos;
      _lastCamFocus = focus;
      _lastCamUp = up;

      CubeControl.UpdateCameraSync(dir, new Vector3D(0, 0, 1));
    }

    private void CubeControl_HomeClicked(object sender, EventArgs e)
    {
      ApplyCornerView(ViewCubeControl.CubeCorner.TopFrontRight);
    }

    private void ApplyFaceView(ViewCubeControl.CubeFace face)
    {
      if (!ReadCommand(out var command, out var start, out var focus, out var startUp, out double d))
        return;

      if (!CameraMath.TryGetFaceCamera(face, focus, d, out var pos, out var up))
        return;

      BeginCameraAnimation(command, start, pos, focus, startUp, up, d);
    }

    private void ApplyCornerView(ViewCubeControl.CubeCorner corner)
    {
      if (!CameraMath.TryGetCornerDirection(corner, out var dir))
        return;
      ApplyDirectionView(dir);
    }

    private void ApplyEdgeView(ViewCubeControl.CubeEdge edge)
    {
      if (!CameraMath.TryGetEdgeDirection(edge, out var dir))
        return;
      ApplyDirectionView(dir);
    }

    private void ApplyDirectionView(Vector3D dir)
    {
      if (!ReadCommand(out var command, out var start, out var focus, out var startUp, out double d))
        return;

      var pos = new Renga.FloatPoint3D
      {
        X = (float)(focus.X + dir.X * d),
        Y = (float)(focus.Y + dir.Y * d),
        Z = (float)(focus.Z + dir.Z * d)
      };

      var up = CameraMath.Vec(0, 0, 1);
      BeginCameraAnimation(command, start, pos, focus, startUp, up, d);
    }

    private void BeginCameraAnimation(
      CameraCommand command,
      Renga.FloatPoint3D startPos,
      Renga.FloatPoint3D targetPos,
      Renga.FloatPoint3D focus,
      Renga.FloatVector3D startUp,
      Renga.FloatVector3D targetUp,
      double distance)
    {
      if (!IsCurrent(command))
        return;
      _animStart = DateTime.Now;
      _animStartPos = startPos;
      _animTargetPos = targetPos;
      _animFocus = focus;
      _animStartUp = startUp;
      _animTargetUp = targetUp;
      _animDistance = distance;
      _animation = command;
      StartSync();
    }

    private void CancelCommand()
    {
      _generation++;
      _animation = null;
    }

    private bool ReadCommand(out CameraCommand command, out Renga.FloatPoint3D start,
      out Renga.FloatPoint3D focus, out Renga.FloatVector3D up, out double distance)
    {
      CancelCommand();
      long generation = _generation;
      command = null;
      start = focus = default;
      up = default;
      distance = 0;
      try
      {
        if (!TryGetCamera(out var project, out var view, out var camera))
          return false;
        var projectId = project.ProjectInfo?.UniqueIdS;
        if (string.IsNullOrWhiteSpace(projectId))
          return false;
        command = new CameraCommand(generation, projectId, view.Id, camera);
        start = camera.Position;
        focus = camera.FocusPoint;
        up = camera.UpVector;
        distance = CameraMath.Distance(start, focus);
        return generation == _generation && double.IsFinite(distance) && distance >= 1e-3;
      }
      catch (COMException) { return false; }
    }

    private bool IsCurrent(CameraCommand command)
    {
      try
      {
        if (command.Generation != _generation ||
            !TryGetCamera(out var project, out var view, out var camera) ||
            view.Id != command.ViewId ||
            !string.Equals(project.ProjectInfo?.UniqueIdS, command.ProjectId, StringComparison.OrdinalIgnoreCase))
          return false;
        // Renga 9.4 returns fresh COM wrappers on repeated reads. Compare
        // their live frames, but issue LookAt only to the original camera.
        var original = command.Camera;
        return (ReferenceEquals(camera, original) ||
          IsSameCameraState(camera.Position, camera.FocusPoint, camera.UpVector,
                            original.Position, original.FocusPoint, original.UpVector)) &&
          command.Generation == _generation;
      }
      catch (COMException) { return false; }
    }

    private bool WriteCamera(CameraCommand command, Renga.FloatPoint3D focus,
      Renga.FloatPoint3D position, Renga.FloatVector3D up)
    {
      if (IsCurrent(command))
      {
        try
        {
          // Never forward an old frame to a newly obtained camera.
          command.Camera.LookAt(focus, position, up);
          return command.Generation == _generation;
        }
        catch (COMException) { /* View closed while applying this frame. */ }
      }
      if (command.Generation == _generation)
      {
        CancelCommand();
        _lastCamPosition = null;
      }
      return false;
    }

    private bool TryGetCamera(out Renga.IProject project, out Renga.IView view, out Renga.ICamera3D camera)
    {
      camera = null;
      view = null;
      project = m_app.Project;
      if (project == null)
        return false;
      view = m_app.ActiveView;
      if (view == null || view.Type != Renga.ViewType.ViewType_View3D)
        return false;
      var view3D = view as Renga.IView3DParams;
      if (view3D == null)
        return false;
      camera = view3D.Camera;
      return camera != null;
    }

    #region Win32
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
      public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    #endregion
  }
}
