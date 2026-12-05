using System.IO;

namespace FlipModel.Core;

public static class Paths
{
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlipModel");
    public static string StatePath => Path.Combine(DataDir, "state.json");
    public static string StateBak => Path.Combine(DataDir, "state.bak.json");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string SnapshotDir => Path.Combine(DataDir, "snapshots");
    public static string BackupDir => Path.Combine(DataDir, "backups");
    public static string LogDir => Path.Combine(DataDir, "logs");

    public static void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(SnapshotDir);
        Directory.CreateDirectory(BackupDir);
        Directory.CreateDirectory(LogDir);
    }
}
