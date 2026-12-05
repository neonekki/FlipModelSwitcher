using System.IO;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Windows.UI;
using FlipModel.Core;

namespace FlipModel;

public static class ThemeManager
{
    public static bool IsDark { get; private set; } = true;
    public static string CurrentMode { get; private set; } = "system";
    public static event Action? Changed;

    public static readonly SolidColorBrush Accent = new(Color.FromArgb(255, 91, 157, 255));
    public static readonly SolidColorBrush Success = new(Color.FromArgb(255, 76, 195, 138));
    public static readonly SolidColorBrush Warning = new(Color.FromArgb(255, 232, 184, 75));
    public static readonly SolidColorBrush Danger = new(Color.FromArgb(255, 240, 96, 96));
    public static readonly SolidColorBrush Muted = new(Color.FromArgb(255, 152, 156, 163));

    public static void Apply(Window window, string mode)
    {
        if (window.Content is not FrameworkElement root) return;
        CurrentMode = mode;
        root.RequestedTheme = mode switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        IsDark = root.ActualTheme == ElementTheme.Dark;
        UpdatePalette();
        ApplyBackdrop(window, root, mode);
        ApplyCaptionColors(window);
        Changed?.Invoke();
    }

    public static void Refresh(Window window)
    {
        if (window.Content is not FrameworkElement root) return;
        var dark = root.ActualTheme == ElementTheme.Dark;
        if (dark == IsDark) return;
        IsDark = dark;
        UpdatePalette();
        ApplyBackdrop(window, root, CurrentMode);
        ApplyCaptionColors(window);
        Changed?.Invoke();
    }

    private static void ApplyBackdrop(Window window, FrameworkElement root, string mode)
    {
        var useMica = false;
        try
        {
            if (MicaController.IsSupported())
            {
                var systemDark = SystemUsesDark();
                useMica = mode == "system" || (mode == "dark" && systemDark) || (mode == "light" && !systemDark);
            }
        }
        catch { useMica = false; }

        if (root is not Grid grid) return;

        if (useMica)
        {
            try
            {
                window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
                grid.Background = new SolidColorBrush(Colors.Transparent);
                return;
            }
            catch { }
        }

        window.SystemBackdrop = null;
        grid.Background = new SolidColorBrush(IsDark
            ? Color.FromArgb(255, 26, 26, 29)
            : Color.FromArgb(255, 243, 243, 243));
    }

    private static void ApplyCaptionColors(Window window)
    {
        try
        {
            var bar = window.AppWindow.TitleBar;
            if (bar is null) return;
            bar.BackgroundColor = Colors.Transparent;
            bar.InactiveBackgroundColor = Colors.Transparent;
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            var fg = IsDark ? Color.FromArgb(255, 244, 244, 244) : Color.FromArgb(255, 30, 30, 30);
            var fgDim = IsDark ? Color.FromArgb(255, 140, 140, 140) : Color.FromArgb(255, 120, 120, 120);
            var hover = IsDark ? Color.FromArgb(255, 48, 48, 52) : Color.FromArgb(255, 228, 228, 228);
            var pressed = IsDark ? Color.FromArgb(255, 62, 62, 68) : Color.FromArgb(255, 212, 212, 212);
            bar.ButtonForegroundColor = fg;
            bar.ButtonInactiveForegroundColor = fgDim;
            bar.ButtonHoverBackgroundColor = hover;
            bar.ButtonHoverForegroundColor = fg;
            bar.ButtonPressedBackgroundColor = pressed;
            bar.ButtonPressedForegroundColor = fg;
        }
        catch { }
    }

    private static void UpdatePalette()
    {
        Accent.Color = IsDark ? Color.FromArgb(255, 91, 157, 255) : Color.FromArgb(255, 15, 108, 189);
        Success.Color = IsDark ? Color.FromArgb(255, 76, 195, 138) : Color.FromArgb(255, 15, 123, 69);
        Warning.Color = IsDark ? Color.FromArgb(255, 232, 184, 75) : Color.FromArgb(255, 138, 97, 0);
        Danger.Color = IsDark ? Color.FromArgb(255, 240, 96, 96) : Color.FromArgb(255, 196, 43, 28);
        Muted.Color = IsDark ? Color.FromArgb(255, 152, 156, 163) : Color.FromArgb(255, 95, 99, 104);
    }

    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return Convert.ToInt32(key?.GetValue("AppsUseLightTheme") ?? 1) == 0;
        }
        catch { return true; }
    }
}
