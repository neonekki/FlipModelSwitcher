namespace FlipModel.Flip;

public sealed class FlipMode
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int? Flags { get; set; }
    public string Reports { get; set; } = "";
    public string Evidence { get; set; } = "";
    public string Note { get; set; } = "";
    public string About { get; set; } = "";
    public bool Fso { get; set; }
    public bool Risky { get; set; }
    public string Hex => Flags is null ? "" : "0x" + Flags.Value.ToString("X");
    public string ShortName => Name.Replace("Custom value", "Custom");

    public override string ToString() => Name;
}

public static class FlipModes
{
    public static readonly List<FlipMode> All = new()
    {
        new FlipMode
        {
            Id = "legacy", Name = "Legacy Flip", Flags = 0x211,
            Reports = "Hardware: Legacy Flip", Evidence = "Observed with PresentMon",
            Note = "DWM composition is bypassed", Fso = true,
            About = "Writes the value associated with the legacy flip presentation path. The desktop compositor does not compose the game's frames in this mode. Overlays may not appear and Alt+Tab may take longer. Many Direct3D 12 games ignore this setting."
        },
        new FlipMode
        {
            Id = "indep", Name = "Independent Flip", Flags = 0x11,
            Reports = "MPO on: Hardware Composed · MPO off: Hardware", Evidence = "Observed with PresentMon",
            Note = "MPO decides hardware composed or hardware flip", Fso = false,
            About = "Writes the value used when fullscreen optimizations are enabled. MPO on: Hardware Composed: Independent Flip. MPO off: Hardware: Independent Flip. Alt+Tab and overlays keep working."
        },
        new FlipMode
        {
            Id = "custom", Name = "Custom value", Flags = null,
            Reports = "Depends on the value written", Evidence = "Requires local testing",
            Note = "Check the result in PresentMon", Fso = true, Risky = true,
            About = "Writes any hexadecimal value from 1 to FFFF. The bits are undocumented. Check the result in PresentMon and restore the previous value if the game stutters, flickers or shows a black screen."
        }
    };

    public static FlipMode? ById(string id) => All.FirstOrDefault(m => m.Id == id);
    public static FlipMode? ByFlags(int flags) => All.FirstOrDefault(m => m.Flags == flags);

    public static bool TryParseCustom(string text, out int value)
    {
        value = 0;
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        return int.TryParse(t, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value) && value is >= 1 and <= 0xFFFF;
    }

    public static readonly (string Name, string About)[] Guide =
    {
        ("Hardware: Legacy Flip", "Reached with the Legacy Flip mode. The desktop compositor is bypassed."),
        ("Hardware: Independent Flip", "Independent Flip with MPO off. Frames bypass DWM without hardware overlay planes."),
        ("Hardware Composed: Independent Flip", "Independent Flip with MPO on. The display hardware composes the frame."),
        ("Composed: Flip", "Windowed or borderless presentation composed by DWM. Adds latency. Selected by the window and swap chain, not by a flag."),
        ("Hardware: Legacy Copy to front buffer", "Legacy blt-model exclusive fullscreen. Selected by the game's swap chain, not by this tool."),
        ("Composed: Copy with GPU GDI", "Blt-model window copied by the GPU through GDI, then composed by DWM."),
        ("Composed: Copy with CPU GDI", "CPU copies each frame through GDI.")
    };
}
