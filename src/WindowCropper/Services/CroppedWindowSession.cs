using System.Windows;
using System.Windows.Threading;
using WindowCropper.Models;
using WindowCropper.Native;
using WindowCropper.Views;

namespace WindowCropper.Services;

/// <summary>
/// Manages the lifecycle of a single cropped window and its synchronized floating HUD.
/// Uses native SetWindowRgn for GDI/Win32 windows, and DWM Thumbnail + off-screen tucking
/// for DirectComposition windows (Chromium/Brave/Edge/Electron/UWP).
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

    private PixelRect _originalBounds;
    private PixelRect _thumbnailScreenRect;

    public IntPtr TargetHwnd { get; }
    public CropRect Crop { get; private set; }
    public string Title { get; }
    public bool IsThumbnailMode { get; }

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

        string className = NativeMethods.GetWindowClassName(targetHwnd);
        IsThumbnailMode = className.StartsWith("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase)
            || className.Equals("ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase)
            || className.Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase);

        _wasInitiallyTopmost = NativeMethods.IsWindowTopmost(targetHwnd);
        _isTopmost = _wasInitiallyTopmost || pinByDefault;

        _winEventDelegate = OnWinEvent;
    }

    public bool Start()
    {
        if (!NativeMethods.IsWindow(TargetHwnd))
            return false;

        if (NativeMethods.IsIconic(TargetHwnd))
        {
            NativeMethods.ShowWindow(TargetHwnd, NativeMethods.SW_RESTORE);
        }
        else if (NativeMethods.IsZoomed(TargetHwnd))
        {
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

        if (NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT startRect))
            _originalBounds = startRect.ToPixelRect();

        if (IsThumbnailMode)
        {
            _thumbnailScreenRect = Crop.ToScreenRect(_originalBounds);

            // Tuck target window off-screen (keep 1px on-screen so DWM continues 60fps updates)
            int virtualRight = (int)Math.Round(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth);
            _isMovingTarget = true;
            try
            {
                NativeMethods.SetWindowPos(
                    TargetHwnd,
                    IntPtr.Zero,
                    virtualRight - 1,
                    _originalBounds.Top,
                    0,
                    0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            }
            finally
            {
                _isMovingTarget = false;
            }
        }
        else
        {
            if (!ApplyWindowRegion())
            {
                Dispose();
                return false;
            }
        }

        if (_isTopmost && !_wasInitiallyTopmost && !IsThumbnailMode)
        {
            NativeMethods.SetWindowPos(
                TargetHwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        _hud = new CropHudWindow(this, _isTopmost, IsThumbnailMode);
        _hud.Show();
        SyncHudPosition();

        uint tid = NativeMethods.GetWindowThreadProcessId(TargetHwnd, out uint pid);
        _winEventHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MINIMIZESTART,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventDelegate,
            pid,
            tid,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        return true;
    }

    public void MoveTargetBy(int dxPx, int dyPx)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;

        if (IsThumbnailMode)
        {
            _thumbnailScreenRect = new PixelRect(
                _thumbnailScreenRect.Left + dxPx,
                _thumbnailScreenRect.Top + dyPx,
                _thumbnailScreenRect.Right + dxPx,
                _thumbnailScreenRect.Bottom + dyPx);
            SyncHudPosition();
            return;
        }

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

        if (IsThumbnailMode)
        {
            _thumbnailScreenRect = PixelRect.FromXYWH(
                _thumbnailScreenRect.Left,
                _thumbnailScreenRect.Top,
                Crop.Width,
                Crop.Height);
        }
        else
        {
            ApplyWindowRegion();
        }

        SyncHudPosition();
    }

    public void ResizeCrop(ResizeEdge edge, int dxPx, int dyPx, CropRect anchorCrop)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;
        if (!NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT rect)) return;

        PixelRect winRect = rect.ToPixelRect();
        CropRect next = anchorCrop.Resize(edge, dxPx, dyPx, winRect.Width, winRect.Height);

        if (IsThumbnailMode)
        {
            int dLeft = next.X - Crop.X;
            int dTop = next.Y - Crop.Y;
            int dRight = next.Right - Crop.Right;
            int dBottom = next.Bottom - Crop.Bottom;

            _thumbnailScreenRect = new PixelRect(
                _thumbnailScreenRect.Left + dLeft,
                _thumbnailScreenRect.Top + dTop,
                _thumbnailScreenRect.Right + dRight,
                _thumbnailScreenRect.Bottom + dBottom);
        }

        Crop = next;
        if (!IsThumbnailMode)
        {
            ApplyWindowRegion();
        }

        SyncHudPosition();
    }

    public void SetTopmost(bool topmost)
    {
        if (_isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;

        _isTopmost = topmost;
        if (!IsThumbnailMode)
        {
            IntPtr insertAfter = topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST;
            NativeMethods.SetWindowPos(
                TargetHwnd,
                insertAfter,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        _hud?.UpdateTopmost(topmost);
    }

    public void ForwardMouseMessage(uint msg, int localXInCrop, int localYInCrop, int wParamHigh = 0)
    {
        if (!IsThumbnailMode || _isDisposed || !NativeMethods.IsWindow(TargetHwnd)) return;
        if (!NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT winRect)) return;

        int targetScreenX = winRect.Left + Crop.X + localXInCrop;
        int targetScreenY = winRect.Top + Crop.Y + localYInCrop;
        var screenPt = new NativeMethods.POINT { X = targetScreenX, Y = targetScreenY };

        var clientPt = screenPt;
        NativeMethods.ScreenToClient(TargetHwnd, ref clientPt);
        IntPtr child = NativeMethods.ChildWindowFromPointEx(
            TargetHwnd,
            clientPt,
            NativeMethods.CWP_SKIPINVISIBLE | NativeMethods.CWP_SKIPDISABLED | NativeMethods.CWP_SKIPTRANSPARENT);

        IntPtr destHwnd = child != IntPtr.Zero ? child : TargetHwnd;
        var destPt = screenPt;
        NativeMethods.ScreenToClient(destHwnd, ref destPt);

        IntPtr lParam = new((destPt.Y << 16) | (destPt.X & 0xFFFF));
        IntPtr wParam = msg == NativeMethods.WM_MOUSEWHEEL
            ? new IntPtr(wParamHigh << 16)
            : IntPtr.Zero;

        NativeMethods.PostMessageW(destHwnd, msg, wParam, lParam);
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

    private bool ApplyWindowRegion()
    {
        if (!NativeMethods.IsWindow(TargetHwnd)) return false;

        IntPtr hRgn = NativeMethods.CreateRectRgn(Crop.X, Crop.Y, Crop.Right, Crop.Bottom);
        if (hRgn == IntPtr.Zero) return false;

        int result = NativeMethods.SetWindowRgn(TargetHwnd, hRgn, true);
        DiagnosticLog.Write($"SetWindowRgn hwnd=0x{TargetHwnd.ToInt64():X} crop={Crop} result={result} err={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
        if (result == 0)
        {
            NativeMethods.DeleteObject(hRgn);
            return false;
        }

        return true;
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

        if (IsThumbnailMode)
        {
            _hud.PositionAround(_thumbnailScreenRect, TargetHwnd, Crop);
        }
        else if (NativeMethods.GetWindowRect(TargetHwnd, out NativeMethods.RECT winRect))
        {
            PixelRect cropScreen = Crop.ToScreenRect(winRect.ToPixelRect());
            _hud.PositionAround(cropScreen, TargetHwnd, Crop);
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

        if (_isMovingTarget || IsThumbnailMode)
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

        if (_hud is not null)
        {
            _hud.CloseFromSession();
            _hud = null;
        }

        if (NativeMethods.IsWindow(TargetHwnd))
        {
            if (IsThumbnailMode)
            {
                if (_originalBounds.Width > 0 && _originalBounds.Height > 0)
                {
                    NativeMethods.SetWindowPos(
                        TargetHwnd,
                        IntPtr.Zero,
                        _originalBounds.Left,
                        _originalBounds.Top,
                        0,
                        0,
                        NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                }
            }
            else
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
        }

        SessionEnded?.Invoke(this);
    }
}
