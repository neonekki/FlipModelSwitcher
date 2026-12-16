using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace FlipModel.Core;

public sealed class ElevatedRequest
{
    public string TaskId { get; set; } = "";
    public Dictionary<string, string> Payload { get; set; } = new();
    /// <summary>SID of the user who started the request, so HKCU writes land in their hive.</summary>
    public string UserSid { get; set; } = "";
    /// <summary>The user's FlipModel data folder, so state and backups land in their profile.</summary>
    public string DataDir { get; set; } = "";
}

/// <summary>
/// Runs an administrator task in a second FlipModel process through a UAC prompt.
/// The child streams its log through a file next to the request; the caller reloads state afterwards.
/// </summary>
public static class Elevation
{
    public const string OkMarker = "__FLIPMODEL_OK__";
    public const string FailMarker = "__FLIPMODEL_FAIL__";

    // Under `dotnet FlipModel.dll` the process is dotnet.exe, which cannot take --elevated-task.
    public static bool IsSupported
        => Environment.ProcessPath is { } exe && !Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);

    public static string LogPathFor(string requestPath) => Path.ChangeExtension(requestPath, ".log");

    public static async Task<bool> RunTaskAsync(TaskDefinition def, Dictionary<string, string> payload, Action<string> emit, CancellationToken ct = default)
    {
        if (!IsSupported || Environment.ProcessPath is not { } exe)
            throw new InvalidOperationException("Start FlipModel from FlipModel.exe to use administrator tasks.");

        var temp = Path.Combine(Path.GetTempPath(), "FlipModel");
        Directory.CreateDirectory(temp);
        var reqPath = Path.Combine(temp, "task-" + Guid.NewGuid().ToString("N") + ".json");
        var logPath = LogPathFor(reqPath);
        string sid;
        using (var identity = WindowsIdentity.GetCurrent()) sid = identity.User?.Value ?? "";
        var request = new ElevatedRequest { TaskId = def.Id, Payload = payload, UserSid = sid, DataDir = Paths.DataDir };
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

        Process? process;
        try { process = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            emit("The administrator prompt was cancelled.");
            Cleanup(reqPath, logPath);
            return false;
        }

        if (process is null) { emit("The elevated process did not start."); Cleanup(reqPath, logPath); return false; }

        using (process)
        {
            long position = 0;
            var ok = false;
            try
            {
                while (!process.HasExited)
                {
                    position = Pump(logPath, position, emit, ref ok);
                    await Task.Delay(120, ct);
                }
                await process.WaitForExitAsync(ct);
                Pump(logPath, position, emit, ref ok, flush: true);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
                Cleanup(reqPath, logPath);
                throw;
            }

            Cleanup(reqPath, logPath);
            return ok && process.ExitCode == 0;
        }
    }

    /// <summary>Emits every complete line written since <paramref name="position"/>. A half-written
    /// trailing line is left for the next call unless the child has exited.</summary>
    private static long Pump(string path, long position, Action<string> emit, ref bool ok, bool flush = false)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (position > fs.Length) position = 0;
            fs.Position = position;
            var buffer = new byte[fs.Length - position];
            var read = fs.Read(buffer, 0, buffer.Length);
            var end = flush ? read : Array.LastIndexOf(buffer, (byte)'\n', Math.Max(0, read - 1)) + 1;
            if (end <= 0) return position;
            foreach (var raw in Encoding.UTF8.GetString(buffer, 0, end).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line == OkMarker) { ok = true; continue; }
                if (line == FailMarker || line.Length == 0) continue;
                emit(line);
            }
            return position + end;
        }
        catch { return position; }
    }

    private static void Cleanup(string req, string log)
    {
        try { File.Delete(req); } catch { }
        try { File.Delete(log); } catch { }
    }
}
