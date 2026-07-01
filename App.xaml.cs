using System;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace HardwareMonitor;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyThemeAndAccent();
    }

    public static void ApplyThemeAndAccent()
    {
        var settings = SettingsManager.Current;
        string theme = settings.ThemeMode;
        string accentHex = settings.AccentColor;

        // 1. Determine light or dark theme
        bool isDark = true;
        if (theme == "Light")
        {
            isDark = false;
        }
        else if (theme == "System")
        {
            isDark = IsSystemDarkTheme();
        }

        // 2. Parse accent color
        Color accentColor;
        try
        {
            accentColor = (Color)ColorConverter.ConvertFromString(accentHex);
        }
        catch
        {
            // Fallback to default cyan
            accentColor = Color.FromRgb(0, 173, 181);
        }

        // 3. Define theme colors
        Color windowBgColor = isDark ? Color.FromRgb(9, 9, 11) : Color.FromRgb(240, 240, 243);
        Color windowBorderColor = isDark ? Color.FromRgb(30, 30, 34) : Color.FromRgb(208, 208, 217);
        Color cardBgColor = isDark ? Color.FromRgb(19, 19, 22) : Color.FromRgb(255, 255, 255);
        Color cardBorderColor = isDark ? Color.FromRgb(37, 37, 42) : Color.FromRgb(226, 226, 233);
        Color primaryTextColor = isDark ? Color.FromRgb(241, 241, 244) : Color.FromRgb(26, 26, 30);
        Color secondaryTextColor = isDark ? Color.FromRgb(138, 138, 147) : Color.FromRgb(92, 92, 102);
        Color progressBarBgColor = isDark ? Color.FromRgb(27, 27, 34) : Color.FromRgb(234, 234, 239);

        // 4. Update Application level resources so they propagate to all windows
        SetResource("WindowBackgroundBrush", new SolidColorBrush(windowBgColor));
        SetResource("WindowBorderBrush", new SolidColorBrush(windowBorderColor));
        SetResource("CardBackgroundBrush", new SolidColorBrush(cardBgColor));
        SetResource("CardBorderBrush", new SolidColorBrush(cardBorderColor));
        SetResource("PrimaryTextBrush", new SolidColorBrush(primaryTextColor));
        SetResource("SecondaryTextBrush", new SolidColorBrush(secondaryTextColor));
        SetResource("ProgressBarBackgroundBrush", new SolidColorBrush(progressBarBgColor));
        SetResource("AccentBrush", new SolidColorBrush(accentColor));
        SetResource("AccentColorValue", accentColor);
    }

    private static void SetResource(string key, object value)
    {
        if (Current != null)
        {
            Current.Resources[key] = value;
        }
    }

    private static bool IsSystemDarkTheme()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key != null)
                {
                    object? value = key.GetValue("AppsUseLightTheme");
                    if (value is int i)
                    {
                        return i == 0;
                    }
                }
            }
        }
        catch
        {
            // Fallback to dark on error
        }
        return true;
    }

    public App()
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
    }

    private void SystemEvents_UserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.General)
        {
            if (SettingsManager.Current != null && SettingsManager.Current.ThemeMode == "System")
            {
                // Refresh theme on UI thread
                Dispatcher.Invoke(() => ApplyThemeAndAccent());
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        base.OnExit(e);
    }
}
