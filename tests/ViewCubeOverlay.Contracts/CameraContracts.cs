using System;
using System.Collections.Generic;
using System.Windows.Media.Media3D;

namespace ViewCubeOverlay
{
  internal static class CameraContracts
  {
    private const double Epsilon = 1e-9;
    private const int Steps = 32;
    private static readonly Vector3D WorldUp = new Vector3D(0, 0, 1);
    private readonly record struct View(string Name, Vector3D Look, Vector3D Up);

    internal static int Run()
    {
      var views = new List<View>();
      foreach (var face in Enum.GetValues<ViewCubeControl.CubeFace>())
      {
        if (!CameraMath.TryGetFaceCamera(face, default, 1, out var position, out var up))
          throw new InvalidOperationException($"Missing face {face}");
        views.Add(new View(face.ToString(), new Vector3D(-position.X, -position.Y, -position.Z),
                           new Vector3D(up.X, up.Y, up.Z)));
      }
      foreach (var edge in Enum.GetValues<ViewCubeControl.CubeEdge>())
      {
        if (!CameraMath.TryGetEdgeDirection(edge, out var radial))
          throw new InvalidOperationException($"Missing edge {edge}");
        views.Add(new View(edge.ToString(), -radial, WorldUp));
      }
      foreach (var corner in Enum.GetValues<ViewCubeControl.CubeCorner>())
      {
        if (!CameraMath.TryGetCornerDirection(corner, out var radial))
          throw new InvalidOperationException($"Missing corner {corner}");
        views.Add(new View(corner.ToString(), -radial, WorldUp));
      }
      var directions = new HashSet<Vector3D>();
      foreach (var view in views)
        directions.Add(view.Look);
      if (views.Count != 26 || directions.Count != 26)
        throw new InvalidOperationException("Expected 26 distinct cube views.");

      // Count complete paths, including the stationary cases, once per path.
      int paths = 0;
      foreach (var start in views)
        foreach (var target in views)
        {
          CheckPath(start, target);
          paths++;
        }

      var front = new View("Front", new Vector3D(0, 1, 0), WorldUp);
      CheckPath(front, new View("Half-roll", front.Look, -WorldUp));
      CheckPath(new View("Parallel", WorldUp, WorldUp), front, checkStart: false);
      CheckPath(new View("Near parallel", WorldUp, new Vector3D(1e-14, 0, 1)), front, checkStart: false);
      CheckPath(new View("Zero", default, default), front, checkStart: false);
      return paths + 4;
    }

    private static void CheckPath(View start, View target, bool checkStart = true)
    {
      // The shortest rigid rotation spans at most pi radians. Each unit axis
      // travels a chord no longer than the corresponding arc in a uniform step.
      double maxStep = Math.PI / Steps + Epsilon;
      var previous = default((Vector3D Look, Vector3D Up));
      for (int step = 0; step <= Steps; step++)
      {
        var frame = CameraMath.InterpolateFrame(start.Look, start.Up, target.Look, target.Up,
                                                step / (double)Steps);
        bool valid = Math.Abs(frame.Look.LengthSquared - 1) < Epsilon &&
                     Math.Abs(frame.Up.LengthSquared - 1) < Epsilon &&
                     Math.Abs(Vector3D.DotProduct(frame.Look, frame.Up)) < Epsilon;
        if (!valid)
          throw new InvalidOperationException($"{start.Name} -> {target.Name}, step {step}: invalid frame.");
        if (step > 0 && ((frame.Look - previous.Look).Length > maxStep ||
                         (frame.Up - previous.Up).Length > maxStep))
          throw new InvalidOperationException($"{start.Name} -> {target.Name}, step {step}: discontinuity.");
        if (step == 0 && checkStart)
          CheckEndpoint(frame, start);
        if (step == Steps || start == target)
          CheckEndpoint(frame, target);
        previous = frame;
      }
    }

    private static void CheckEndpoint((Vector3D Look, Vector3D Up) actual, View expected)
    {
      // Renga's world-up hint for an oblique view has a component along Look.
      var up = expected.Up - expected.Look * Vector3D.DotProduct(expected.Look, expected.Up);
      up.Normalize();
      if ((actual.Look - expected.Look).Length > Epsilon || (actual.Up - up).Length > Epsilon)
        throw new InvalidOperationException($"Incorrect camera orientation at {expected.Name}.");
    }
  }
}
