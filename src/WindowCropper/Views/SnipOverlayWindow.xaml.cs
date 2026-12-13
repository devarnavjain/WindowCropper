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

        // Hide overlay so WindowFromPoint hits the underlying target window
        Hide();

        var centerPx = new NativeMethods.POINT
        {
            X = (selectionPx.Left + selectionPx.Right) / 2,
            Y = (selectionPx.Top + selectionPx.Bottom) / 2
        };

        IntPtr hitHwnd = NativeMethods.WindowFromPoint(centerPx);
        IntPtr rootHwnd = hitHwnd != IntPtr.Zero
            ? NativeMethods.GetAncestor(hitHwnd, NativeMethods.GA_ROOT)
            : IntPtr.Zero;

        if (IsValidTargetWindow(rootHwnd))
        {
            if (NativeMethods.GetWindowRect(rootHwnd, out NativeMethods.RECT winRect))
            {
                CropRect? crop = CropRect.FromScreenSelection(selectionPx, winRect.ToPixelRect());
                if (crop.HasValue)
                {
                    SelectedWindow = rootHwnd;
                    SelectedCrop = crop.Value;
                    Close();
                    return;
                }
            }
        }

        Close();
    }

    private bool IsValidTargetWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (hwnd == NativeMethods.GetShellWindow() || hwnd == NativeMethods.GetDesktopWindow()) return false;

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == (uint)Environment.ProcessId) return false;

        return NativeMethods.IsWindow(hwnd);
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
