using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace WindowCropper.Services;

/// <summary>
/// Manages Light/Dark WPF DynamicResource brushes paired with Windows Personalization theme and accent color.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKeyPath = @"Software\Microsoft\Windows\DWM";

    private ThemePreference _preference = ThemePreference.System;

    public bool IsLightTheme { get; private set; }

    public ThemeService(ThemePreference initialPreference = ThemePreference.System)
    {
        _preference = initialPreference;
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void SetPreference(ThemePreference preference)
    {
        _preference = preference;
        ApplyTheme();
    }

    public static bool DetectSystemLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            if (key?.GetValue("AppsUseLightTheme") is int appsLight)
                return appsLight != 0;
            if (key?.GetValue("SystemUsesLightTheme") is int sysLight)
                return sysLight != 0;
        }
        catch
        {
            // Default to dark if registry is inaccessible
        }

        return false;
    }

    public static Color DetectWindowsAccentColor()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(DwmKeyPath);
            if (key?.GetValue("AccentColor") is int abgr)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return Color.FromRgb(r, g, b);
            }
        }
        catch
        {
            // Fall through to SystemParameters
        }

        Color glass = SystemParameters.WindowGlassColor;
        return glass.A > 0
            ? Color.FromRgb(glass.R, glass.G, glass.B)
            : Color.FromRgb(0, 120, 212);
    }

    public void ApplyTheme()
    {
        IsLightTheme = _preference switch
        {
            ThemePreference.Light => true,
            ThemePreference.Dark => false,
            _ => DetectSystemLightTheme()
        };

        Color accent = AdjustAccentForTheme(DetectWindowsAccentColor(), IsLightTheme);
        Color accentText = GetContrastTextColor(accent);

        ResourceDictionary res = System.Windows.Application.Current.Resources;

        res["HudFrameBrush"] = FrozenBrush(accent);
        res["HudAccentBrush"] = FrozenBrush(accent);
        res["AccentButtonText"] = FrozenBrush(accentText);

        if (IsLightTheme)
        {
            res["HudBarBackground"] = FrozenBrush(243, 243, 243);
            res["HudForeground"] = FrozenBrush(31, 41, 55);
            res["HudMutedForeground"] = FrozenBrush(107, 114, 128);
            res["HudButtonHover"] = FrozenBrush(226, 232, 240);
            res["OverlayPillBackground"] = FrozenBrush(255, 255, 255);
            res["OverlayPillBorder"] = FrozenBrush(212, 212, 216);
            res["OverlayPillForeground"] = FrozenBrush(17, 24, 39);

            res["WindowBackground"] = FrozenBrush(243, 244, 246);
            res["CardBackground"] = FrozenBrush(255, 255, 255);
            res["CardBorder"] = FrozenBrush(229, 231, 235);
            res["ControlBackground"] = FrozenBrush(249, 250, 251);
            res["ControlBorder"] = FrozenBrush(209, 213, 219);
        }
        else
        {
            res["HudBarBackground"] = FrozenBrush(32, 32, 32);
            res["HudForeground"] = FrozenBrush(243, 244, 246);
            res["HudMutedForeground"] = FrozenBrush(156, 163, 175);
            res["HudButtonHover"] = FrozenBrush(55, 55, 55);
            res["OverlayPillBackground"] = FrozenBrush(17, 17, 17);
            res["OverlayPillBorder"] = FrozenBrush(63, 63, 70);
            res["OverlayPillForeground"] = FrozenBrush(244, 244, 245);

            res["WindowBackground"] = FrozenBrush(24, 24, 27);
            res["CardBackground"] = FrozenBrush(32, 32, 36);
            res["CardBorder"] = FrozenBrush(52, 52, 58);
            res["ControlBackground"] = FrozenBrush(42, 42, 48);
            res["ControlBorder"] = FrozenBrush(68, 68, 76);
        }
    }

    private static Color AdjustAccentForTheme(Color c, bool isLightTheme)
    {
        double lum = RelativeLuminance(c);

        // Keep accent clearly visible against dark (#202020) or light (#F3F4F6) surfaces
        if (!isLightTheme && lum < 0.18)
            return Lerp(c, Colors.White, 0.30);

        if (isLightTheme && lum > 0.65)
            return Lerp(c, Colors.Black, 0.25);

        return c;
    }

    private static Color GetContrastTextColor(Color bg)
    {
        return RelativeLuminance(bg) > 0.40
            ? Color.FromRgb(15, 23, 42)
            : Colors.White;
    }

    private static double RelativeLuminance(Color c) =>
        (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255),
        (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255),
        (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(ApplyTheme);
        }
    }

    private static Brush FrozenBrush(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private static Brush FrozenBrush(byte r, byte g, byte b) => FrozenBrush(Color.FromRgb(r, g, b));

    private static Brush FrozenBrush(byte a, byte r, byte g, byte b) => FrozenBrush(Color.FromArgb(a, r, g, b));

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
