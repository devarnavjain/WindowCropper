namespace WindowCropper.Models;

/// <summary>
/// Screen-space or window-space rectangle in physical pixels.
/// </summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static PixelRect FromXYWH(int x, int y, int width, int height) =>
        new(x, y, x + width, y + height);

    public PixelRect Intersect(PixelRect other)
    {
        int l = Math.Max(Left, other.Left);
        int t = Math.Max(Top, other.Top);
        int r = Math.Min(Right, other.Right);
        int b = Math.Min(Bottom, other.Bottom);
        return r > l && b > t ? new PixelRect(l, t, r, b) : default;
    }
}

[Flags]
public enum ResizeEdge
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
    TopLeft = Top | Left,
    TopRight = Top | Right,
    BottomLeft = Bottom | Left,
    BottomRight = Bottom | Right
}

/// <summary>
/// Crop rectangle relative to a target window's top-left corner, in physical pixels.
/// </summary>
public readonly record struct CropRect(int X, int Y, int Width, int Height)
{
    public const int DefaultMinSize = 48;
    public const int MinSelectionThreshold = 16;

    public int Right => X + Width;
    public int Bottom => Y + Height;

    /// <summary>
    /// Computes a clamped relative crop rectangle from a screen-space selection and target window bounds.
    /// Returns null if the selection does not meaningfully overlap the window.
    /// </summary>
    public static CropRect? FromScreenSelection(
        PixelRect selectionScreen,
        PixelRect windowScreen,
        int minSize = DefaultMinSize)
    {
        if (windowScreen.Width < minSize || windowScreen.Height < minSize)
            return null;

        PixelRect clipped = selectionScreen.Intersect(windowScreen);
        if (clipped.Width < MinSelectionThreshold || clipped.Height < MinSelectionThreshold)
            return null;

        int relX = clipped.Left - windowScreen.Left;
        int relY = clipped.Top - windowScreen.Top;
        int w = Math.Max(minSize, clipped.Width);
        int h = Math.Max(minSize, clipped.Height);

        if (relX + w > windowScreen.Width)
            relX = Math.Max(0, windowScreen.Width - w);
        if (relY + h > windowScreen.Height)
            relY = Math.Max(0, windowScreen.Height - h);

        w = Math.Min(w, windowScreen.Width - relX);
        h = Math.Min(h, windowScreen.Height - relY);

        return new CropRect(relX, relY, w, h);
    }

    /// <summary>
    /// Returns a new <see cref="CropRect"/> adjusted by the given pixel delta on the specified edge(s),
    /// clamped to [0, windowWidth] x [0, windowHeight] with at least <paramref name="minSize"/>.
    /// </summary>
    public CropRect Resize(
        ResizeEdge edge,
        int dx,
        int dy,
        int windowWidth,
        int windowHeight,
        int minSize = DefaultMinSize)
    {
        int left = X;
        int top = Y;
        int right = Right;
        int bottom = Bottom;

        int effectiveMinW = Math.Min(minSize, windowWidth);
        int effectiveMinH = Math.Min(minSize, windowHeight);

        if (edge.HasFlag(ResizeEdge.Left))
            left = Math.Clamp(left + dx, 0, right - effectiveMinW);

        if (edge.HasFlag(ResizeEdge.Right))
            right = Math.Clamp(right + dx, left + effectiveMinW, windowWidth);

        if (edge.HasFlag(ResizeEdge.Top))
            top = Math.Clamp(top + dy, 0, bottom - effectiveMinH);

        if (edge.HasFlag(ResizeEdge.Bottom))
            bottom = Math.Clamp(bottom + dy, top + effectiveMinH, windowHeight);

        return new CropRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Clamps the current crop rect when the underlying window bounds change.
    /// </summary>
    public CropRect ClampToWindow(int windowWidth, int windowHeight, int minSize = DefaultMinSize)
    {
        int w = Math.Clamp(Width, Math.Min(minSize, windowWidth), Math.Max(1, windowWidth));
        int h = Math.Clamp(Height, Math.Min(minSize, windowHeight), Math.Max(1, windowHeight));
        int x = Math.Clamp(X, 0, Math.Max(0, windowWidth - w));
        int y = Math.Clamp(Y, 0, Math.Max(0, windowHeight - h));
        return new CropRect(x, y, w, h);
    }

    /// <summary>
    /// Converts this window-relative crop rect to screen coordinates.
    /// </summary>
    public PixelRect ToScreenRect(PixelRect windowScreen) =>
        new(windowScreen.Left + X, windowScreen.Top + Y, windowScreen.Left + Right, windowScreen.Top + Bottom);

    /// <summary>
    /// Computes the outer HUD window screen bounds and the inner cutout rect (relative to the HUD's top-left).
    /// </summary>
    public static (PixelRect OuterScreen, PixelRect InnerCutoutLocal) ComputeHudBounds(
        PixelRect cropScreen,
        int borderThickness,
        int topBarHeight)
    {
        var outer = new PixelRect(
            cropScreen.Left - borderThickness,
            cropScreen.Top - borderThickness - topBarHeight,
            cropScreen.Right + borderThickness,
            cropScreen.Bottom + borderThickness);

        var innerLocal = new PixelRect(
            borderThickness,
            borderThickness + topBarHeight,
            borderThickness + cropScreen.Width,
            borderThickness + topBarHeight + cropScreen.Height);

        return (outer, innerLocal);
    }
}
