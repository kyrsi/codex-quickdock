using Microsoft.Win32;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickDock;

internal static class Theme
{
    // The default light palette lives in Dock.xaml. Match the Windows app
    // preference at startup without touching the host's theme or settings.
    internal static void Apply(UserControl dock)
    {
        if (Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0) ApplyDark(dock);
    }

    internal static void ApplyDark(UserControl dock)
    {
        void Gray(string key, byte level)
        {
            var brush = new SolidColorBrush(Color.FromRgb(level, level, level));
            brush.Freeze();
            dock.Resources[key] = brush;
        }

        Gray("Surface", 0x21);
        Gray("Edge", 0x3D);
        Gray("Ink", 0xF0);
        Gray("Muted", 0xD2);
        Gray("Secondary", 0xB4);
        Gray("Hover", 0x2D);
        Gray("Tint", 0x38);
        Gray("Accent", 0xFA);
        Gray("Action", 0xFF);
        Gray("OnAction", 0x00);
        Gray("ControlFill", 0x29);
        dock.Resources["Blue"] = new SolidColorBrush(Color.FromRgb(91, 169, 255));
        dock.Resources["ExitHover"] = new SolidColorBrush(Color.FromRgb(255, 155, 146));
    }
}
