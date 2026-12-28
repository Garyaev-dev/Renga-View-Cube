namespace ViewCubeOverlay
{
  // Coordinates use the caller's Win32 desktop space. Only the distances to
  // the bottom-right of the owner cross the DIP boundary, never the origin.
  internal static class OverlayPlacement
  {
    internal readonly record struct Anchor(int Right, int Bottom);
    internal readonly record struct Area(int Left, int Top, int Right, int Bottom);
    internal const int Margin = 16;

    internal static (double X, double Y) Capture(Anchor owner, Anchor cube, double scale) =>
      ((cube.Right - (double)owner.Right) / scale + Margin,
       (cube.Bottom - (double)owner.Bottom) / scale + Margin);

    internal static Anchor? Preferred(Anchor owner, double scale, double offsetX, double offsetY)
    {
      double x = owner.Right + Math.Round((offsetX - Margin) * scale);
      double y = owner.Bottom + Math.Round((offsetY - Margin) * scale);
      // A probe needs at least one pixel above and to the left of the anchor.
      if (!(x > int.MinValue && x <= int.MaxValue && y > int.MinValue && y <= int.MaxValue))
        return null;
      return new Anchor((int)x, (int)y);
    }

    // Keep the probe independent of the current cube's measured size. Otherwise
    // crossing a mixed-DPI seam can select a different screen on every layout.
    internal static Area Probe(Anchor pin, double width, double height, double ownerScale) =>
      new((int)Math.Max(int.MinValue, pin.Right - Math.Max(1, Math.Round(width * ownerScale))),
          (int)Math.Max(int.MinValue, pin.Bottom - Math.Max(1, Math.Round(height * ownerScale))),
          pin.Right, pin.Bottom);

    // The calling code passes the saved anchor only if that monitor still
    // exists. Fallback and clamping are display decisions, never edits.
    internal static (int Left, int Top) Resolve(Anchor owner, double scale, Anchor? visibleAnchor,
      Area work, int width, int height)
    {
      var pin = visibleAnchor ?? Preferred(owner, scale, 0, 0) ?? owner;
      return (FitAxis(pin.Right, width, work.Left, work.Right),
              FitAxis(pin.Bottom, height, work.Top, work.Bottom));
    }

    private static int FitAxis(int end, int length, int min, int max) =>
      (int)Math.Clamp((long)end - length, min, Math.Max(min, (long)max - length));

    internal static double FitScale(Area work, double width, double height, double dpiX, double dpiY)
    {
      double roomX = (work.Right - (double)work.Left) / dpiX;
      double roomY = (work.Bottom - (double)work.Top) / dpiY;
      return Math.Min(1, Math.Min(roomX / width, roomY / height));
    }
  }
}
