using System.IO;

namespace FlipModel.Core;

/// <summary>One place every task and flip action reports to: the Activity page and session.log.</summary>
public static class AppLog
{
    private static readonly object Gate = new();
    public static event Action<string>? Line;

    public static void Write(string line)
    {
        var clean = line.Replace("\r", "").TrimEnd();
        if (clean.Length == 0) return;
        Ui.Post(() => Line?.Invoke(clean));
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.LogDir);
                var file = Path.Combine(Paths.LogDir, "session.log");
                // Keep one previous log; the folder never grows past about 2 MB.
                if (File.Exists(file) && new FileInfo(file).Length > 1024 * 1024)
                    File.Move(file, Path.Combine(Paths.LogDir, "session.old.log"), true);
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + clean + Environment.NewLine);
            }
        }
        catch { }
    }
}
