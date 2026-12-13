using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WindowCropper.Native;
using WindowCropper.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace WindowCropper.Views;

public partial class SettingsWindow : Window
{
    private enum CaptureTarget
    {
        None,
        Crop,
        Restore
    }

    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private readonly Func<(bool CropOk, bool RestoreOk)> _applyHotkeys;
    private readonly Action _cropNow;
    private readonly Action _restoreAll;
    private readonly Action _exitApp;

    private CaptureTarget _capturing = CaptureTarget.None;
    private bool _isInitializing = true;
    private bool _allowClose;

    public SettingsWindow(
        SettingsService settings,
        ThemeService theme,
        int activeCropCount,
        Func<(bool CropOk, bool RestoreOk)> applyHotkeys,
        Action cropNow,
        Action restoreAll,
        Action exitApp)
    {
        _settings = settings;
        _theme = theme;
        _applyHotkeys = applyHotkeys;
        _cropNow = cropNow;
        _restoreAll = restoreAll;
        _exitApp = exitApp;

        InitializeComponent();

        StartupToggle.IsChecked = _settings.IsRunOnStartupEnabled();
        PinDefaultToggle.IsChecked = _settings.Current.PinNewCropsByDefault;
        SelectThemeItem(_settings.Current.Theme);
        RefreshHotkeyButtons();
        UpdateActiveCount(activeCropCount);

        _isInitializing = false;
    }

    public void UpdateActiveCount(int count)
    {
        ActiveStatusText.Text = count switch
        {
            0 => "No active cropped windows",
            1 => "1 active cropped window",
            _ => $"{count} active cropped windows"
        };
    }

    public void AllowClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _capturing = CaptureTarget.None;
            RefreshHotkeyButtons();
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void SelectThemeItem(ThemePreference pref)
    {
        string targetTag = pref.ToString();
        foreach (ComboBoxItem item in ThemeCombo.Items)
        {
            if (string.Equals(item.Tag as string, targetTag, StringComparison.Ordinal))
            {
                ThemeCombo.SelectedItem = item;
                break;
            }
        }
    }

    private void RefreshHotkeyButtons()
    {
        CropHotkeyButton.Content = _capturing == CaptureTarget.Crop
            ? "Press keys... (Esc)"
            : SettingsService.FormatHotkey(_settings.Current.CropModifiers, _settings.Current.CropVirtualKey);

        RestoreHotkeyButton.Content = _capturing == CaptureTarget.Restore
            ? "Press keys... (Esc)"
            : SettingsService.FormatHotkey(_settings.Current.RestoreModifiers, _settings.Current.RestoreVirtualKey);
    }

    private void OnStartupToggleClick(object sender, RoutedEventArgs e)
    {
        bool desired = StartupToggle.IsChecked == true;
        if (!_settings.SetRunOnStartup(desired))
        {
            StartupToggle.IsChecked = !desired;
        }
    }

    private void OnPinDefaultToggleClick(object sender, RoutedEventArgs e)
    {
        _settings.Current.PinNewCropsByDefault = PinDefaultToggle.IsChecked == true;
        _settings.Save();
    }

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            Enum.TryParse(tag, out ThemePreference pref))
        {
            _settings.Current.Theme = pref;
            _settings.Save();
            _theme.SetPreference(pref);
        }
    }

    private void OnCaptureCropHotkeyClick(object sender, RoutedEventArgs e)
    {
        _capturing = _capturing == CaptureTarget.Crop ? CaptureTarget.None : CaptureTarget.Crop;
        HotkeyStatusText.Visibility = Visibility.Collapsed;
        RefreshHotkeyButtons();
    }

    private void OnCaptureRestoreHotkeyClick(object sender, RoutedEventArgs e)
    {
        _capturing = _capturing == CaptureTarget.Restore ? CaptureTarget.None : CaptureTarget.Restore;
        HotkeyStatusText.Visibility = Visibility.Collapsed;
        RefreshHotkeyButtons();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing == CaptureTarget.None) return;

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _capturing = CaptureTarget.None;
            RefreshHotkeyButtons();
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return;
        }

        uint mods = 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= NativeMethods.MOD_CONTROL;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= NativeMethods.MOD_ALT;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= NativeMethods.MOD_SHIFT;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= NativeMethods.MOD_WIN;

        if (mods == 0)
        {
            HotkeyStatusText.Text = "Include at least one modifier key (Ctrl, Alt, or Shift).";
            HotkeyStatusText.Visibility = Visibility.Visible;
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (_capturing == CaptureTarget.Crop)
        {
            _settings.Current.CropModifiers = mods;
            _settings.Current.CropVirtualKey = vk;
        }
        else
        {
            _settings.Current.RestoreModifiers = mods;
            _settings.Current.RestoreVirtualKey = vk;
        }

        _capturing = CaptureTarget.None;
        _settings.Save();
        RefreshHotkeyButtons();

        var (cropOk, restoreOk) = _applyHotkeys();
        if (!cropOk || !restoreOk)
        {
            HotkeyStatusText.Text = "Warning: Windows or another app already claimed that shortcut.";
            HotkeyStatusText.Visibility = Visibility.Visible;
        }
        else
        {
            HotkeyStatusText.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCropNowClick(object sender, RoutedEventArgs e)
    {
        Hide();
        _cropNow();
    }

    private void OnRestoreAllClick(object sender, RoutedEventArgs e)
    {
        _restoreAll();
    }

    private void OnExitAppClick(object sender, RoutedEventArgs e)
    {
        _exitApp();
    }
}
