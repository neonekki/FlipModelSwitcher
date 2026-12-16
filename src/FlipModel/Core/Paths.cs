using System.IO;

namespace FlipModel.Core;

public static class Paths
{
    // Settable so the elevated child writes into the signed-in user's folder, not the admin account's.
    public static string DataDir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlipModel");
    public static string StatePath => Path.Combine(DataDir, "state.json");
    public static string StateBak => Path.Combine(DataDir, "state.bak.json");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string SnapshotDir => Path.Combine(DataDir, "snapshots");
    public static string BackupDir => Path.Combine(DataDir, "backups");
    public static string LogDir => Path.Combine(DataDir, "logs");

    /// <summary>Removes leftovers: request and log files from admin tasks that did not finish cleanly.</summary>
    public static void CleanTemp()
    {
        try
        {
            var temp = Path.Combine(Path.GetTempPath(), "FlipModel");
            if (!Directory.Exists(temp)) return;
            foreach (var file in Directory.GetFiles(temp, "task-*"))
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1)) { try { File.Delete(file); } catch { } }
            if (!Directory.EnumerateFileSystemEntries(temp).Any()) Directory.Delete(temp);
        }
        catch { }
    }

    public static void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(SnapshotDir);
        Directory.CreateDirectory(BackupDir);
        Directory.CreateDirectory(LogDir);
    }
}
