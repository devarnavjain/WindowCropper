using System.Windows.Threading;
using WindowCropper.Models;
using WindowCropper.Native;
using WindowCropper.Views;

namespace WindowCropper.Services;

/// <summary>
/// Manages the lifecycle of a single cropped window and its synchronized floating HUD.
/// </summary>
public sealed class CroppedWindowSession : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly bool _wasInitiallyTopmost;
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private IntPtr _winEventHook;
    private CropHudWindow? _hud;
    private bool _isDisposed;
    private bool _isMovingTarget;
    private bool _isTopmost;

    public IntPtr TargetHwnd { get; }
    public CropRect Crop { get; private set; }
    public string Title { get; }

    public event Action<CroppedWindowSession>? SessionEnded;

    public CroppedWindowSession(
        IntPtr targetHwnd,
        CropRect initialCrop,
        Dispatcher dispatcher,
        bool pinByDefault = false)
    {
        TargetHwnd = targetHwnd;
        Crop = initialCrop;
        _dispatcher = dispatcher;
        Title = NativeMethods.GetWindowTitle(targetHwnd);
        if (string.IsNullOrWhiteSpace(Title))
            Title = "Cropped Window";

        _wasInitiallyTopmost = NativeMethods.IsWindowTopmost(targetHwnd);
        _isTopmost = _wasInitiallyTopmost || pinByDefault;

        // Keep delegate rooted for the lifetime of the hook
        _winEventDelegate = OnWinEvent;
    }

    public void Start()
    {
        if (!NativeMethods.IsWindow(TargetHwnd))
            return;

        if (NativeMethods.IsIconic(TargetHwnd))
        {
            NativeMethods.ShowWindow(TargetHwnd, NativeMethods.SW_RESTORE);
        }
        else if (NativeMethods.IsZoomed(TargetHwnd))
        {
            // Un-maximize while preserving current screen rect so the cropped region can be dragged
            NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT maxRect);
            NativeMethods.ShowWindow(TargetHwnd, NativeMethods.SW_RESTORE);
            NativeMethods.SetWindowPos(
                TargetHwnd,
                IntPtr.Zero,
                maxRect.Left,
                maxRect.Top,
                maxRect.Right - maxRect.Left,
                maxRect.Bottom - maxRect.Top,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        ApplyWindowRegion();

        if (_isTopmost && !_wasInitiallyTopmost)
        {
            NativeMethods.SetWindowPos(
                TargetHwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        _hud = new CropHudWindow(this, _isTopmost);
        _hud.Show();
        SyncHudPosition();

        uint pid = 0;
        uint tid = NativeMethods.GetWindowThreadProcessId(TargetHwnd, out pid);
        _winEventHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MINIMIZESTART,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventDelegate,
            pid,
            tid,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
    }

    public void MoveTargetBy(int dxPx, int dyPx)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;
        if (!NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT rect)) return;

        _isMovingTarget = true;
        try
        {
            NativeMethods.SetWindowPos(
                TargetHwnd,
                IntPtr.Zero,
                rect.Left + dxPx,
                rect.Top + dyPx,
                0,
                0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

            SyncHudPosition();
        }
        finally
        {
            _isMovingTarget = false;
        }
    }

    public void UpdateCrop(CropRect newCrop)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;
        if (!NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT rect)) return;

        PixelRect winRect = rect.ToPixelRect();
        Crop = newCrop.ClampToWindow(winRect.Width, winRect.Height);
        ApplyWindowRegion();
        SyncHudPosition();
    }

    public void ResizeCrop(ResizeEdge edge, int dxPx, int dyPx, CropRect anchorCrop)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;
        if (!NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT rect)) return;

        PixelRect winRect = rect.ToPixelRect();
        Crop = anchorCrop.Resize(edge, dxPx, dyPx, winRect.Width, winRect.Height);
        ApplyWindowRegion();
        SyncHudPosition();
    }

    public void SetTopmost(bool topmost)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;

        _isTopmost = topmost;
        IntPtr insertAfter = topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST;

        NativeMethods.SetWindowPos(
            TargetHwnd,
            insertAfter,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);

        _hud?.UpdateTopmost(topmost);
    }

    public void CloseTargetWindow()
    {
        IntPtr hwnd = TargetHwnd;
        Dispose();
        if (NativeMethods.IsWindow(hwnd))
        {
            NativeMethods.PostMessageW(hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public PixelRect GetTargetWindowRect()
    {
        return NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT r)
            ? r.ToPixelRect()
            : default;
    }

    private void ApplyWindowRegion()
    {
        if (!NativeMethods.IsWindow(TargetHwnd)) return;

        IntPtr hRgn = NativeMethods.CreateRectRgn(Crop.X, Crop.Y, Crop.Right, Crop.Bottom);
        if (hRgn == IntPtr.Zero) return;

        // SetWindowRgn takes ownership of hRgn on success; only delete on failure
        int result = NativeMethods.SetWindowRgn(TargetHwnd, hRgn, true);
        if (result == 0)
        {
            NativeMethods.DeleteObject(hRgn);
        }
    }

    private void SyncHudPosition()
    {
        if (_isDisposed || _hud is null || !NativeMethods.IsWindow(TargetHwnd)) return;

        if (NativeMethods.IsIconic(TargetHwnd))
        {
            _hud.Hide();
            return;
        }

        if (!_hud.IsVisible)
            _hud.Show();

        if (NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT winRect))
        {
            PixelRect cropScreen = Crop.ToScreenRect(winRect.ToPixelRect());
            _hud.PositionAround(cropScreen, TargetHwnd);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_isDisposed || hwnd != TargetHwnd || idObject != NativeMethods.OBJID_WINDOW)
            return;

        if (eventType == NativeMethods.EVENT_OBJECT_DESTROY)
        {
            _dispatcher.BeginInvoke(Dispose);
            return;
        }

        if (_isMovingTarget)
            return;

        if (eventType is NativeMethods.EVENT_OBJECT_LOCATIONCHANGE
            or NativeMethods.EVENT_SYSTEM_MINIMIZESTART
            or NativeMethods.EVENT_SYSTEM_MINIMIZEEND)
        {
            _dispatcher.BeginInvoke(SyncHudPosition);
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        if (_winEventHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }

        if (NativeMethods.IsWindow(TargetHwnd))
        {
            NativeMethods.SetWindowRgn(TargetHwnd, IntPtr.Zero, true);

            if (_isTopmost != _wasInitiallyTopmost)
            {
                IntPtr insertAfter = _wasInitiallyTopmost
                    ? NativeMethods.HWND_TOPMOST
                    : NativeMethods.HWND_NOTOPMOST;
                NativeMethods.SetWindowPos(
                    TargetHwnd,
                    insertAfter,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
        }

        if (_hud is not null)
        {
            _hud.CloseFromSession();
            _hud = null;
        }

        SessionEnded?.Invoke(this);
    }
}
