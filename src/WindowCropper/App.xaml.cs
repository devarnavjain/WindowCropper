using System.Windows;
using System.Windows.Forms;
using WindowCropper.Services;
using WindowCropper.Views;

namespace WindowCropper;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService? _settingsService;
    private ThemeService? _themeService;
    private CropManager? _cropManager;
    private HotkeyService? _hotkeyService;
    private TrayService? _trayService;
    private SettingsWindow? _settingsWindow;
    private bool _isSnipping;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Global\WindowCropper_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, _) => _cropManager?.RestoreAll();
        DispatcherUnhandledException += (_, args) =>
        {
            _cropManager?.RestoreAll();
            args.Handled = false;
        };

        _settingsService = new SettingsService();
        _themeService = new ThemeService(_settingsService.Current.Theme);
        _cropManager = new CropManager(Dispatcher);
        _hotkeyService = new HotkeyService();
        _trayService = new TrayService();

        _hotkeyService.CropRequested += () => Dispatcher.BeginInvoke(StartSnip);
        _hotkeyService.RestoreAllRequested += () => Dispatcher.BeginInvoke(() => _cropManager.RestoreAll());

        _trayService.SettingsRequested += OpenSettings;
        _trayService.CropRequested += StartSnip;
        _trayService.RestoreAllRequested += () => _cropManager.RestoreAll();
        _trayService.ExitRequested += () => Shutdown();

        _cropManager.ActiveCountChanged += count =>
            Dispatcher.BeginInvoke(() => _settingsWindow?.UpdateActiveCount(count));

        var (cropOk, restoreOk) = ApplyConfiguredHotkeys();
        if (!cropOk || !restoreOk)
        {
            _trayService.ShowBalloon(
                "WindowCropper",
                "Could not register one or more hotkeys. You can change them in Settings.",
                ToolTipIcon.Warning);
        }

        bool startMinimized = e.Args.Any(arg =>
            string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

        if (!startMinimized)
        {
            OpenSettings();
        }
    }

    private (bool CropOk, bool RestoreOk) ApplyConfiguredHotkeys()
    {
        if (_hotkeyService is null || _settingsService is null || _trayService is null)
            return (false, false);

        AppSettings s = _settingsService.Current;
        var result = _hotkeyService.Register(
            s.CropModifiers,
            s.CropVirtualKey,
            s.RestoreModifiers,
            s.RestoreVirtualKey);

        _trayService.UpdateShortcutLabels(
            SettingsService.FormatHotkey(s.CropModifiers, s.CropVirtualKey),
            SettingsService.FormatHotkey(s.RestoreModifiers, s.RestoreVirtualKey));

        return result;
    }

    private void OpenSettings()
    {
        if (_settingsService is null || _themeService is null || _cropManager is null) return;

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(
                _settingsService,
                _themeService,
                _cropManager.ActiveCount,
                ApplyConfiguredHotkeys,
                StartSnip,
                () => _cropManager.RestoreAll(),
                () => Shutdown());
        }

        _settingsWindow.UpdateActiveCount(_cropManager.ActiveCount);
        _settingsWindow.Show();
        if (_settingsWindow.WindowState == WindowState.Minimized)
            _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void StartSnip()
    {
        if (_isSnipping || _cropManager is null || _settingsService is null) return;

        _isSnipping = true;
        try
        {
            var overlay = new SnipOverlayWindow();
            overlay.ShowDialog();
            if (overlay.SelectedWindow != IntPtr.Zero && overlay.SelectedCrop.HasValue)
            {
                _cropManager.ApplyCrop(
                    overlay.SelectedWindow,
                    overlay.SelectedCrop.Value,
                    _settingsService.Current.PinNewCropsByDefault);
            }
        }
        finally
        {
            _isSnipping = false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _settingsWindow?.AllowClose();
        _cropManager?.Dispose();
        _hotkeyService?.Dispose();
        _trayService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
