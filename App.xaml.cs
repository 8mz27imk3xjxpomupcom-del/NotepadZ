using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace NotepadWin11;

public partial class App : Application
{
    public static void ApplyTheme(string mode)
    {
        bool isDark = mode switch
        {
            "Dark" => true,
            "Light" => false,
            _ => IsSystemDarkMode()
        };

        var res = Current.Resources;
        if (isDark)
        {
            res["TitleBarBgBrush"] = new SolidColorBrush(Color.FromRgb(32, 32, 32));
            res["ToolbarBgBrush"] = new SolidColorBrush(Color.FromRgb(44, 44, 44));
            res["EditorBgBrush"] = new SolidColorBrush(Color.FromRgb(39, 39, 39));
            res["StatusBarBgBrush"] = new SolidColorBrush(Color.FromRgb(32, 32, 32));
            res["FlyoutBgBrush"] = new SolidColorBrush(Color.FromRgb(44, 44, 44));
            res["CardBgBrush"] = new SolidColorBrush(Color.FromRgb(45, 45, 45));
            res["SettingsBgBrush"] = new SolidColorBrush(Color.FromRgb(32, 32, 32));
            res["BorderSubtleBrush"] = new SolidColorBrush(Color.FromRgb(62, 62, 62));
            res["HoverBgBrush"] = new SolidColorBrush(Color.FromRgb(58, 58, 58));
            res["PressedBgBrush"] = new SolidColorBrush(Color.FromRgb(70, 70, 70));
            res["TextPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(250, 250, 250));
            res["TextSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(170, 170, 170));
            res["AccentBrush"] = new SolidColorBrush(Color.FromRgb(76, 194, 255));
            res["AccentHoverBrush"] = new SolidColorBrush(Color.FromRgb(102, 207, 255));
        }
        else
        {
            res["TitleBarBgBrush"] = new SolidColorBrush(Color.FromRgb(243, 243, 243));
            res["ToolbarBgBrush"] = new SolidColorBrush(Color.FromRgb(249, 249, 249));
            res["EditorBgBrush"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            res["StatusBarBgBrush"] = new SolidColorBrush(Color.FromRgb(243, 243, 243));
            res["FlyoutBgBrush"] = new SolidColorBrush(Color.FromRgb(252, 252, 252));
            res["CardBgBrush"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            res["SettingsBgBrush"] = new SolidColorBrush(Color.FromRgb(243, 243, 243));
            res["BorderSubtleBrush"] = new SolidColorBrush(Color.FromRgb(229, 229, 229));
            res["HoverBgBrush"] = new SolidColorBrush(Color.FromRgb(234, 234, 234));
            res["PressedBgBrush"] = new SolidColorBrush(Color.FromRgb(224, 224, 224));
            res["TextPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(26, 26, 26));
            res["TextSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(102, 102, 102));
            res["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0, 103, 192));
            res["AccentHoverBrush"] = new SolidColorBrush(Color.FromRgb(0, 90, 158));
        }
    }

    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 0;
        }
        catch { return false; }
    }
}