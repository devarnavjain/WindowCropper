using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WindowCropper.Models;
using WindowCropper.Native;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;

namespace WindowCropper.Views;

public partial class SnipOverlayWindow : Window
{
    private Point _startDip;
    private bool _isDragging;

    public IntPtr SelectedWindow { get; private set; }
    public CropRect? SelectedCrop { get; private set; }

    public SnipOverlayWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateDimmer(Rect.Empty);

        // Position hint pill near top-center of primary screen
        double primaryCenterX = (SystemParameters.PrimaryScreenWidth / 2.0) - Left;
        double primaryTopY = -Top + 20;
        HintPill.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        HintPill.Margin = new Thickness(
            Math.Max(12, primaryCenterX - (HintPill.DesiredSize.Width / 2.0)),
            Math.Max(12, primaryTopY),
            0, 0);

        Activate();
        Focus();
    }

    private void OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
        }
    }

    private void OnMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        Cancel();
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startDip = e.GetPosition(RootGrid);
        _isDragging = true;
        CaptureMouse();
        UpdateSelectionVisuals(new Rect(_startDip, _startDip));
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        Point current = e.GetPosition(RootGrid);
        var rect = new Rect(_startDip, current);
        UpdateSelectionVisuals(rect);
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ReleaseMouseCapture();

        Point endDip = e.GetPosition(RootGrid);
        var selectionDip = new Rect(_startDip, endDip);

        if (selectionDip.Width < 12 || selectionDip.Height < 12)
        {
            Cancel();
            return;
        }

        // Convert selection corners to physical screen pixels before hiding
        Point topLeftPx = PointToScreen(selectionDip.TopLeft);
        Point bottomRightPx = PointToScreen(selectionDip.BottomRight);
        var selectionPx = new PixelRect(
            (int)Math.Round(topLeftPx.X),
            (int)Math.Round(topLeftPx.Y),
            (int)Math.Round(bottomRightPx.X),
            (int)Math.Round(bottomRightPx.Y));

        // Hide overlay before resolving target window
        Hide();

        IntPtr rootHwnd = FindTargetWindow(selectionPx);
        Services.DiagnosticLog.Write($"Snip selection={selectionPx}, foundHwnd=0x{rootHwnd.ToInt64():X} ('{NativeMethods.GetWindowTitle(rootHwnd)}')");

        if (rootHwnd != IntPtr.Zero && NativeMethods.GetWindowRect(rootHwnd, out NativeMethods.RECT winRect))
        {
            PixelRect winPx = winRect.ToPixelRect();
            CropRect? crop = CropRect.FromScreenSelection(selectionPx, winPx);
            Services.DiagnosticLog.Write($"WindowRect={winPx}, computedCrop={crop}");
            if (crop.HasValue)
            {
                SelectedWindow = rootHwnd;
                SelectedCrop = crop.Value;
                Close();
                return;
            }
        }

        Close();
    }

    private IntPtr FindTargetWindow(PixelRect selectionPx)
    {
        int centerX = (selectionPx.Left + selectionPx.Right) / 2;
        int centerY = (selectionPx.Top + selectionPx.Bottom) / 2;
        IntPtr shellHwnd = NativeMethods.GetShellWindow();
        IntPtr desktopHwnd = NativeMethods.GetDesktopWindow();
        uint ownPid = (uint)Environment.ProcessId;

        IntPtr firstCenterMatch = IntPtr.Zero;
        IntPtr bestOverlapMatch = IntPtr.Zero;
        int bestOverlapArea = 0;

        NativeMethods.EnumWindows((hwnd, lParam) =>
        {
            if (hwnd == IntPtr.Zero || hwnd == shellHwnd || hwnd == desktopHwnd)
                return true;

            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid)
                return true;

            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsWindowCloaked(hwnd))
                return true;

            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0)
                return true;

            if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0 && (exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
                return true;

            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && string.IsNullOrEmpty(NativeMethods.GetWindowTitle(hwnd)))
                return true;

            PixelRect bounds = NativeMethods.GetDwmBoundsOrWindowRect(hwnd);
            if (bounds.Width < CropRect.DefaultMinSize || bounds.Height < CropRect.DefaultMinSize)
                return true;

            if (centerX >= bounds.Left && centerX < bounds.Right &&
                centerY >= bounds.Top && centerY < bounds.Bottom)
            {
                firstCenterMatch = hwnd;
                return false; // Topmost window containing selection center
            }

            PixelRect overlap = selectionPx.Intersect(bounds);
            int area = overlap.Width * overlap.Height;
            if (area > bestOverlapArea &&
                overlap.Width >= CropRect.MinSelectionThreshold &&
                overlap.Height >= CropRect.MinSelectionThreshold)
            {
                bestOverlapArea = area;
                bestOverlapMatch = hwnd;
            }

            return true;
        }, IntPtr.Zero);

        return firstCenterMatch != IntPtr.Zero ? firstCenterMatch : bestOverlapMatch;
    }

    private void UpdateSelectionVisuals(Rect rect)
    {
        UpdateDimmer(rect);

        SelectionBorder.Visibility = Visibility.Visible;
        SelectionBorder.Margin = new Thickness(rect.Left, rect.Top, 0, 0);
        SelectionBorder.Width = rect.Width;
        SelectionBorder.Height = rect.Height;

        Point tl = PointToScreen(rect.TopLeft);
        Point br = PointToScreen(rect.BottomRight);
        int pxW = Math.Max(0, (int)Math.Round(br.X - tl.X));
        int pxH = Math.Max(0, (int)Math.Round(br.Y - tl.Y));

        SizeText.Text = $"{pxW} × {pxH}";
        SizeBadge.Visibility = Visibility.Visible;
        SizeBadge.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));

        double badgeTop = rect.Top >= SizeBadge.DesiredSize.Height + 8
            ? rect.Top - SizeBadge.DesiredSize.Height - 6
            : rect.Bottom + 6;
        double badgeLeft = Math.Clamp(rect.Left, 4, Math.Max(4, ActualWidth - SizeBadge.DesiredSize.Width - 4));
        SizeBadge.Margin = new Thickness(badgeLeft, badgeTop, 0, 0);
    }

    private void UpdateDimmer(Rect cutout)
    {
        var fullScreen = new RectangleGeometry(new Rect(0, 0, Width, Height));
        if (cutout.IsEmpty || cutout.Width < 1 || cutout.Height < 1)
        {
            DimmerPath.Data = fullScreen;
            return;
        }

        var hole = new RectangleGeometry(cutout);
        DimmerPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, fullScreen, hole);
    }

    private void Cancel()
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
        }

        Close();
    }
}
