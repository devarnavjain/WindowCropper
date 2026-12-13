using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WindowCropper.Models;
using WindowCropper.Native;
using WindowCropper.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

namespace WindowCropper.Views;

public partial class CropHudWindow : Window
{
    private const int BorderDip = 6;
    private const int TopBarDip = 28;

    private readonly CroppedWindowSession _session;
    private IntPtr _hwnd;
    private bool _allowClose;

    private bool _isDraggingWindow;
    private NativeMethods.POINT _lastCursorPx;

    private bool _isResizingCrop;
    private ResizeEdge _activeEdge;
    private NativeMethods.POINT _resizeStartCursorPx;
    private CropRect _resizeStartCrop;

    public CropHudWindow(CroppedWindowSession session, bool isTopmost)
    {
        _session = session;
        InitializeComponent();

        TitleText.Text = session.Title;
        UpdateTopmost(isTopmost);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _session.Dispose();
            return;
        }

        base.OnClosing(e);
    }

    public void CloseFromSession()
    {
        _allowClose = true;
        Close();
    }

    public void UpdateTopmost(bool topmost)
    {
        Topmost = topmost;
        PinButton.SetResourceReference(
            System.Windows.Controls.Control.ForegroundProperty,
            topmost ? "HudAccentBrush" : "HudForeground");
    }

    public void PositionAround(PixelRect cropScreen, IntPtr targetHwnd)
    {
        if (_hwnd == IntPtr.Zero) return;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int borderPx = (int)Math.Round(BorderDip * dpi.DpiScaleX);
        int topBarPx = (int)Math.Round(TopBarDip * dpi.DpiScaleY);

        var (outer, innerLocal) = CropRect.ComputeHudBounds(cropScreen, borderPx, topBarPx);

        NativeMethods.SetWindowPos(
            _hwnd,
            Topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_TOP,
            outer.Left,
            outer.Top,
            outer.Width,
            outer.Height,
            NativeMethods.SWP_NOACTIVATE);

        ApplyHollowRegion(outer.Width, outer.Height, innerLocal);
    }

    private void ApplyHollowRegion(int outerWidth, int outerHeight, PixelRect innerLocal)
    {
        IntPtr outerRgn = NativeMethods.CreateRectRgn(0, 0, outerWidth, outerHeight);
        IntPtr innerRgn = NativeMethods.CreateRectRgn(
            innerLocal.Left,
            innerLocal.Top,
            innerLocal.Right,
            innerLocal.Bottom);
        IntPtr resultRgn = NativeMethods.CreateRectRgn(0, 0, 0, 0);

        if (outerRgn != IntPtr.Zero && innerRgn != IntPtr.Zero && resultRgn != IntPtr.Zero)
        {
            NativeMethods.CombineRgn(resultRgn, outerRgn, innerRgn, NativeMethods.RGN_DIFF);
            if (NativeMethods.SetWindowRgn(_hwnd, resultRgn, true) == 0)
            {
                NativeMethods.DeleteObject(resultRgn);
            }
        }
        else if (resultRgn != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(resultRgn);
        }

        if (outerRgn != IntPtr.Zero) NativeMethods.DeleteObject(outerRgn);
        if (innerRgn != IntPtr.Zero) NativeMethods.DeleteObject(innerRgn);
    }

    private void OnDragBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        _isDraggingWindow = true;
        NativeMethods.GetCursorPos(out _lastCursorPx);
        DragBar.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragBarMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingWindow) return;
        NativeMethods.GetCursorPos(out NativeMethods.POINT current);
        int dx = current.X - _lastCursorPx.X;
        int dy = current.Y - _lastCursorPx.Y;
        if (dx != 0 || dy != 0)
        {
            _lastCursorPx = current;
            _session.MoveTargetBy(dx, dy);
        }
    }

    private void OnDragBarMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingWindow) return;
        _isDraggingWindow = false;
        DragBar.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnGripMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not string tag) return;
        if (!Enum.TryParse(tag, out ResizeEdge edge)) return;

        _activeEdge = edge;
        _isResizingCrop = true;
        _resizeStartCrop = _session.Crop;
        NativeMethods.GetCursorPos(out _resizeStartCursorPx);
        el.CaptureMouse();
        e.Handled = true;
    }

    private void OnGripMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isResizingCrop) return;
        NativeMethods.GetCursorPos(out NativeMethods.POINT current);
        int dx = current.X - _resizeStartCursorPx.X;
        int dy = current.Y - _resizeStartCursorPx.Y;
        _session.ResizeCrop(_activeEdge, dx, dy, _resizeStartCrop);
    }

    private void OnGripMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizingCrop) return;
        _isResizingCrop = false;
        if (sender is FrameworkElement el)
            el.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        _session.SetTopmost(!Topmost);
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        _session.Dispose();
    }

    private void OnCloseTargetClick(object sender, RoutedEventArgs e)
    {
        _session.CloseTargetWindow();
    }
}
