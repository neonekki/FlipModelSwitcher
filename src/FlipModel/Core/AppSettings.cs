using System.IO;
using System.Text.Json;

namespace FlipModel.Core;

public sealed class AppSettings
{
    public string Theme { get; set; } = "system";
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 820;
    public bool WindowMaximized { get; set; }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(Paths.SettingsPath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Paths.SettingsPath)) ?? new();
        }
        catch { Current = new(); }
        if (string.IsNullOrWhiteSpace(Current.Theme)) Current.Theme = "system";
    }

    public static void Save()
    {
        try
        {
            Paths.Ensure();
            var tmp = Paths.SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
            File.Move(tmp, Paths.SettingsPath, true);
        }
        catch { }
    }
}
