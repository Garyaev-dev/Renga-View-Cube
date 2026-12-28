using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Media3D;

namespace ViewCubeOverlay
{
  public partial class ViewCubeControl
  {
    private static readonly Dictionary<object, string> ViewNames = new()
    {
      [CubeFace.Top] = "Сверху",
      [CubeFace.Bottom] = "Снизу",
      [CubeFace.Front] = "Спереди",
      [CubeFace.Back] = "Сзади",
      [CubeFace.Right] = "Справа",
      [CubeFace.Left] = "Слева",
      [CubeEdge.TopFront] = "Сверху и спереди",
      [CubeEdge.TopBack] = "Сверху и сзади",
      [CubeEdge.TopLeft] = "Сверху и слева",
      [CubeEdge.TopRight] = "Сверху и справа",
      [CubeEdge.BottomFront] = "Снизу и спереди",
      [CubeEdge.BottomBack] = "Снизу и сзади",
      [CubeEdge.BottomLeft] = "Снизу и слева",
      [CubeEdge.BottomRight] = "Снизу и справа",
      [CubeEdge.FrontLeft] = "Спереди и слева",
      [CubeEdge.FrontRight] = "Спереди и справа",
      [CubeEdge.BackLeft] = "Сзади и слева",
      [CubeEdge.BackRight] = "Сзади и справа",
      [CubeCorner.TopFrontRight] = "Сверху, спереди и справа",
      [CubeCorner.TopFrontLeft] = "Сверху, спереди и слева",
      [CubeCorner.TopBackRight] = "Сверху, сзади и справа",
      [CubeCorner.TopBackLeft] = "Сверху, сзади и слева",
      [CubeCorner.BottomFrontRight] = "Снизу, спереди и справа",
      [CubeCorner.BottomFrontLeft] = "Снизу, спереди и слева",
      [CubeCorner.BottomBackRight] = "Снизу, сзади и справа",
      [CubeCorner.BottomBackLeft] = "Снизу, сзади и слева"
    };

    private object ViewOf(GeometryModel3D model)
    {
      if (model == null)
        return null;
      if (_faceByModel.TryGetValue(model, out var face))
        return face;
      if (_edgeByModel.TryGetValue(model, out var edge))
        return edge;
      if (_cornerByModel.TryGetValue(model, out var corner))
        return corner;
      return null;
    }

    private void RequestView(object view)
    {
      switch (view)
      {
        case CubeFace face: FaceClicked?.Invoke(this, face); break;
        case CubeEdge edge: EdgeClicked?.Invoke(this, edge); break;
        case CubeCorner corner: CornerClicked?.Invoke(this, corner); break;
      }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
      base.OnKeyDown(e);
      if (!e.Handled && IsKeyboardFocusWithin)
        e.Handled = HandleNavigationKey(e.Key, Keyboard.Modifiers, e.IsRepeat);
    }

    private bool HandleNavigationKey(Key key, ModifierKeys modifiers, bool isRepeat)
    {
      if (modifiers != ModifierKeys.None)
        return false;
      if (_pressed)
      {
        if (key != Key.Escape)
          return false;
        CancelPointer();
        return true;
      }

      // Enter и пробел на кнопках обрабатывает сама кнопка.
      if (key == Key.F4 || (IsKeyboardFocused && (key == Key.Enter || key == Key.Space)))
      {
        if (!isRepeat)
          OpenViewsMenu();
        return true;
      }

      if (key == Key.Home)
      {
        if (!isRepeat)
          HomeClicked?.Invoke(this, EventArgs.Empty);
        return true;
      }

      int face = (int)key - (int)Key.D1;
      if (face < 0 || face > 5)
        face = (int)key - (int)Key.NumPad1;
      if (face < 0 || face > 5)
        return false;
      if (!isRepeat)
        RequestView((CubeFace)face);
      return true;
    }

    private void ViewsButton_Click(object sender, RoutedEventArgs e)
    {
      OpenViewsMenu();
    }

    private void OpenViewsMenu()
    {
      ClearHover();
      // Не назначаем ContextMenu самому кубу — ПКМ открывает команды окна.
      var menu = CreateViewsMenu();
      menu.PlacementTarget = ViewsButton;
      menu.Placement = PlacementMode.Left;
      menu.IsOpen = true;
    }

    private ContextMenu CreateViewsMenu()
    {
      var menu = new ContextMenu();
      var home = new MenuItem { Header = "Домой", InputGestureText = "Home" };
      home.Click += HomeButton_Click;
      menu.Items.Add(home);
      menu.Items.Add(new Separator());
      var current = ViewOf(_activeModel);
      menu.Items.Add(CreateGroup<CubeFace>("Грани", current));
      menu.Items.Add(CreateGroup<CubeEdge>("Рёбра", current));
      menu.Items.Add(CreateGroup<CubeCorner>("Углы", current));
      return menu;
    }

    private MenuItem CreateGroup<T>(string title, object current) where T : struct, Enum
    {
      var group = new MenuItem { Header = title };
      foreach (object view in Enum.GetValues<T>())
      {
        var item = new MenuItem
        {
          Header = ViewNames[view],
          Tag = view,
          IsChecked = view.Equals(current),
          InputGestureText = view is CubeFace face ? ((int)face + 1).ToString() : ""
        };
        item.Click += (sender, e) => RequestView(((MenuItem)sender).Tag);
        group.Items.Add(item);
      }
      return group;
    }
  }
}
