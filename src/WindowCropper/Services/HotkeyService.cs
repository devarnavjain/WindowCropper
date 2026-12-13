using System.Windows.Interop;
using WindowCropper.Native;

namespace WindowCropper.Services;

/// <summary>
/// Registers global Win32 hotkeys using a hidden message-only HwndSource.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int CropHotkeyId = 1;
    private const int RestoreHotkeyId = 2;

    private readonly HwndSource _hwndSource;
    private bool _cropRegistered;
    private bool _restoreRegistered;

    public event Action? CropRequested;
    public event Action? RestoreAllRequested;

    public HotkeyService()
    {
        var parameters = new HwndSourceParameters("WindowCropper_HotkeyHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public (bool CropOk, bool RestoreOk) Register(
        uint cropModifiers,
        uint cropVirtualKey,
        uint restoreModifiers,
        uint restoreVirtualKey)
    {
        UnregisterAll();

        _cropRegistered = NativeMethods.RegisterHotKey(
            _hwndSource.Handle,
            CropHotkeyId,
            cropModifiers | NativeMethods.MOD_NOREPEAT,
            cropVirtualKey);

        _restoreRegistered = NativeMethods.RegisterHotKey(
            _hwndSource.Handle,
            RestoreHotkeyId,
            restoreModifiers | NativeMethods.MOD_NOREPEAT,
            restoreVirtualKey);

        return (_cropRegistered, _restoreRegistered);
    }

    public void UnregisterAll()
    {
        if (_cropRegistered)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, CropHotkeyId);
            _cropRegistered = false;
        }

        if (_restoreRegistered)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, RestoreHotkeyId);
            _restoreRegistered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == CropHotkeyId)
            {
                CropRequested?.Invoke();
                handled = true;
            }
            else if (id == RestoreHotkeyId)
            {
                RestoreAllRequested?.Invoke();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }
}
