using System.IO;
using WindowCropper.Services;
using Xunit;

namespace WindowCropper.Tests;

public class SettingsTests
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;

    [Fact]
    public void FormatHotkey_IncludesModifiersAndKey()
    {
        string formatted = SettingsService.FormatHotkey(ModControl | ModShift, 0x58); // X

        Assert.Equal("Ctrl + Shift + X", formatted);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsPreferences()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"WindowCropperTest_{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var svc = new SettingsService(settingsPath);
            svc.Current.PinNewCropsByDefault = true;
            svc.Current.Theme = ThemePreference.Dark;
            svc.Current.CropModifiers = ModAlt | ModShift;
            svc.Current.CropVirtualKey = 0x43; // C
            svc.Save();

            var reloaded = new SettingsService(settingsPath);
            Assert.True(reloaded.Current.PinNewCropsByDefault);
            Assert.Equal(ThemePreference.Dark, reloaded.Current.Theme);
            Assert.Equal(ModAlt | ModShift, reloaded.Current.CropModifiers);
            Assert.Equal((uint)0x43, reloaded.Current.CropVirtualKey);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
