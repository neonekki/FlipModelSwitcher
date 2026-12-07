using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FlipModel.Core;

public sealed class ElevatedRequest
{
    public string TaskId { get; set; } = "";
    public Dictionary<string, string> Payload { get; set; } = new();
    public string LogPath { get; set; } = "";
}

/// <summary>
/// Runs an administrator task in a second FlipModel process through a UAC prompt.
/// The child only writes the task log, so the caller keeps all of its own state.
/// </summary>
public static class Elevation
{
    public static bool IsSupported
        => Environment.ProcessPath is { } exe && exe.EndsWith("FlipModel.exe", StringComparison.OrdinalIgnoreCase);

    public static async Task<bool> RunTaskAsync(TaskDefinition def, Dictionary<string, string> payload, Action<string> emit, CancellationToken ct = default)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith("FlipModel.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Start FlipModel from FlipModel.exe to use administrator tasks.");

        var temp = Path.Combine(Path.GetTempPath(), "FlipModel");
        Directory.CreateDirectory(temp);
        var stamp = Guid.NewGuid().ToString("N");
        var reqPath = Path.Combine(temp, "task-" + stamp + ".json");
        var logPath = Path.Combine(temp, "task-" + stamp + ".log");
        var request = new ElevatedRequest { TaskId = def.Id, Payload = payload, LogPath = logPath };
        File.WriteAllText(reqPath, JsonSerializer.Serialize(request));
        File.WriteAllText(logPath, "");

        emit("Administrator permission is required for: " + def.Label);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = "--elevated-task \"" + reqPath + "\"",
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory
        };

        Process? process = null;
        try { process = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            emit("The administrator prompt was cancelled.");
            Cleanup(reqPath, logPath);
            return false;
        }

        if (process is null) { emit("The elevated process did not start."); Cleanup(reqPath, logPath); return false; }

        long position = 0;
        try
        {
            while (true)
            {
                position = Pump(logPath, position, emit);
                if (process.HasExited) break;
                await Task.Delay(120, ct);
            }
            position = Pump(logPath, position, emit);
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch { }
            throw;
        }

        var all = "";
        try { all = File.ReadAllText(logPath); } catch { }
        var ok = all.Contains("__FLIPMODEL_OK__");
        Cleanup(reqPath, logPath);
        return ok && process.ExitCode == 0;
    }

    private static long Pump(string path, long position, Action<string> emit)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (position > fs.Length) position = 0;
            fs.Position = position;
            using var reader = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (line == "__FLIPMODEL_OK__" || line == "__FLIPMODEL_FAIL__") continue;
                emit(line);
                position += Encoding.UTF8.GetByteCount(line) + 2;
            }
            position = fs.Position;
        }
        catch { }
        return position;
    }

    private static void Cleanup(string req, string log)
    {
        try { File.Delete(req); } catch { }
        try { File.Delete(log); } catch { }
    }
}
