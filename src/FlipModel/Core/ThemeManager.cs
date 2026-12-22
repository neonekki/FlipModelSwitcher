using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FlipModel;

public static class ThemeManager
{
    private readonly record struct Shade(uint Light, uint Dark, uint Oled);

    private static readonly Shade
        Base = new(0xFFF3F3F3, 0xFF202020, 0xFF000000),
        Layer = new(0xFFF9F9F9, 0xFF272727, 0x00000000),
        Card = new(0xFFFFFFFF, 0xFF2D2D2D, 0xFF0B0B0B),
        Control = new(0xFFFBFBFB, 0xFF353535, 0xFF141414),
        ControlHover = new(0xFFF0F0F0, 0xFF3C3C3C, 0xFF1E1E1E),
        Stroke = new(0xFFE5E5E5, 0xFF3A3A3A, 0xFF1F1F1F),
        ControlStroke = new(0xFFD0D0D0, 0xFF454545, 0xFF2C2C2C),
        Text = new(0xFF1A1A1A, 0xFFFFFFFF, 0xFFFFFFFF),
        TextSecondary = new(0xFF5C5C5C, 0xFFC8C8C8, 0xFFBEBEBE),
        TextTertiary = new(0xFF6E6E6E, 0xFF9E9E9E, 0xFF8C8C8C),
        AccentFill = new(0xFF000000, 0xFFFFFFFF, 0xFFFFFFFF),
        AccentHover = new(0xFF2B2B2B, 0xFFE6E6E6, 0xFFE6E6E6),
        AccentPressed = new(0xFF444444, 0xFFCCCCCC, 0xFFCCCCCC),
        OnAccent = new(0xFFFFFFFF, 0xFF000000, 0xFF000000),
        NavHover = new(0x0A000000, 0x0FFFFFFF, 0x0FFFFFFF),
        Good = new(0xFF0F7B45, 0xFF6CCB8F, 0xFF6CCB8F),
        Caution = new(0xFF8A6100, 0xFFF2C661, 0xFFF2C661),
        Bad = new(0xFFC42B1C, 0xFFFF8A80, 0xFFFF8A80);

    /// <summary>Theme resources painted with each shade. WinUI's control brushes are aliases of these,
    /// so buttons, dialogs, flyouts and tooltips follow without per-control overrides.
    /// TextFillColorPrimaryBrush is missing on purpose: WinUI locks it, and its own colours already match.</summary>
    private static readonly (Shade Shade, string[] Brushes)[] Palette =
    {
        (Base, ["SolidBackgroundFillColorBaseBrush"]),
        (Layer, ["LayerFillColorDefaultBrush"]),
        (Card, ["FlipModelCardBrush", "CardBackgroundFillColorDefaultBrush", "LayerFillColorAltBrush",
            "AcrylicInAppFillColorDefaultBrush", "AcrylicBackgroundFillColorDefaultBrush", "DesktopAcrylicTransparentBrush"]),
        (Control, ["FlipModelSubtleBrush", "ControlFillColorDefaultBrush", "ControlFillColorDisabledBrush",
            "ControlFillColorInputActiveBrush", "SystemControlBackgroundChromeMediumLowBrush"]),
        (ControlHover, ["ControlFillColorSecondaryBrush", "ControlFillColorTertiaryBrush"]),
        (Stroke, ["FlipModelStrokeBrush", "CardStrokeColorDefaultBrush", "DividerStrokeColorDefaultBrush"]),
        (ControlStroke, ["ControlStrokeColorDefaultBrush", "ControlStrokeColorSecondaryBrush", "ControlElevationBorderBrush",
            "TextControlElevationBorderBrush", "SurfaceStrokeColorDefaultBrush", "SurfaceStrokeColorFlyoutBrush"]),
        (TextSecondary, ["TextFillColorSecondaryBrush"]),
        (TextTertiary, ["TextFillColorTertiaryBrush", "FlipModelMutedBrush"]),
        (AccentFill, ["AccentFillColorDefaultBrush", "AccentFillColorSelectedTextBackgroundBrush"]),
        (AccentHover, ["AccentFillColorSecondaryBrush"]),
        (AccentPressed, ["AccentFillColorTertiaryBrush"]),
        (OnAccent, ["TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSelectedTextBrush"]),
        (NavHover, ["SubtleFillColorSecondaryBrush"]),
        (Good, ["SystemFillColorSuccessBrush"]),
        (Caution, ["SystemFillColorCautionBrush"]),
        (Bad, ["SystemFillColorCriticalBrush"])
    };

    /// <summary>The theme on screen: "light", "dark" (grey) or "oled".</summary>
    public static string Theme { get; private set; } = "dark";
    public static bool IsDark => Theme != "light";
    public static bool IsOled => Theme == "oled";
    public static event Action? Changed;

    public static readonly SolidColorBrush Accent = new();
    public static readonly SolidColorBrush Success = new();
    public static readonly SolidColorBrush Warning = new();
    public static readonly SolidColorBrush Danger = new();
    public static readonly SolidColorBrush Muted = new();

    private static string _mode = "system";

    public static void Apply(Window window, string mode)
    {
        if (window.Content is not Panel root) return;
        _mode = mode;
        Theme = Resolve(mode);
        PaintBrushes();

        root.RequestedTheme = IsDark ? ElementTheme.Dark : ElementTheme.Light;
        // Dialogs and flyouts live outside the window's tree and do not follow its theme by themselves.
        if (root.XamlRoot is not null)
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot))
                if (popup.Child is FrameworkElement child) child.RequestedTheme = root.RequestedTheme;

        var mica = !IsOled && MicaController.IsSupported();
        window.SystemBackdrop = mica ? new MicaBackdrop() : null;
        root.Background = new SolidColorBrush(mica ? Colors.Transparent : Pick(Base));
        ApplyCaptionColors(window);
        Changed?.Invoke();
    }

    /// <summary>Call when Windows colours change; repaints only when that changes the theme.</summary>
    public static void Refresh(Window window)
    {
        if (Resolve(_mode) != Theme) Apply(window, _mode);
    }

    private static string Resolve(string mode)
    {
        // Testing hook for screenshots, never saved.
        if (Environment.GetEnvironmentVariable("NEONEKKI_THEME") is "light" or "dark" or "oled")
            mode = Environment.GetEnvironmentVariable("NEONEKKI_THEME")!;
        return mode is "light" or "dark" or "oled" ? mode : SystemTheme();
    }

    /// <summary>Light or dark as Windows apps are set, and OLED when Windows paints the taskbar pure black.</summary>
    public static string SystemTheme()
    {
        using var colors = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        if (colors?.GetValue("AppsUseLightTheme") is not 0) return "light";
        using var accent = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
        // AccentPalette holds eight RGBA entries; the taskbar uses entries 4 and 5.
        var blackTaskbar = colors.GetValue("SystemUsesLightTheme") is 0
            && colors.GetValue("ColorPrevalence") is 1
            && accent?.GetValue("AccentPalette") is byte[] { Length: >= 32 } p
            && (p[16] | p[17] | p[18] | p[20] | p[21] | p[22]) == 0;
        return blackTaskbar ? "oled" : "dark";
    }

    private static Color Pick(Shade shade)
    {
        var argb = Theme switch { "light" => shade.Light, "oled" => shade.Oled, _ => shade.Dark };
        return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    private static void PaintBrushes()
    {
        Accent.Color = Pick(AccentFill);
        Success.Color = Pick(Good);
        Warning.Color = Pick(Caution);
        Danger.Color = Pick(Bad);
        Muted.Color = Pick(TextTertiary);

        var key = IsDark ? "Default" : "Light";
        foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (!dictionary.ThemeDictionaries.TryGetValue(key, out var value) || value is not ResourceDictionary theme) continue;
            foreach (var (shade, brushes) in Palette)
                foreach (var name in brushes)
                    if (theme.TryGetValue(name, out var brush)) Paint(brush, Pick(shade));
        }
    }

    private static void Paint(object brush, Color color)
    {
        switch (brush)
        {
            case SolidColorBrush solid:
                solid.Color = color;
                solid.Opacity = 1;
                break;
            case GradientBrush gradient:
                foreach (var stop in gradient.GradientStops) stop.Color = color;
                break;
            case AcrylicBrush acrylic:
                acrylic.FallbackColor = color;
                acrylic.AlwaysUseFallback = true;
                break;
        }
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
            bar.ButtonForegroundColor = Pick(Text);
            bar.ButtonInactiveForegroundColor = Pick(TextTertiary);
            bar.ButtonHoverBackgroundColor = Pick(Stroke);
            bar.ButtonHoverForegroundColor = Pick(Text);
            bar.ButtonPressedBackgroundColor = Pick(ControlStroke);
            bar.ButtonPressedForegroundColor = Pick(Text);
        }
        catch { }
    }
}