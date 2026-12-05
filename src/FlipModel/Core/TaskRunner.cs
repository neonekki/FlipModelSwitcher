using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FlipModel.Core;

public sealed class TaskRunner
{
    private readonly object _gate = new();
    public event Action<string>? Output;
    public event Action<bool>? RunningChanged;
    public event Action<string, bool>? Completed;

    public bool IsRunning { get; private set; }
    private CancellationTokenSource? _cts;

    public void Cancel()
    {
        try { _cts?.Cancel(); } catch { }
    }

    public async Task RunAsync(string id, Dictionary<string, string>? payload = null)
    {
        TaskCatalog.EnsureReady();
        lock (_gate) { if (IsRunning) return; IsRunning = true; }
        RunningChanged?.Invoke(true);
        var def = TaskCatalog.Get(id);
        var label = def?.Label ?? id;
        bool ok = false;
        _cts = new CancellationTokenSource();
        try
        {
            Emit("Starting: " + label);
            if (def is null) throw new InvalidOperationException("Unknown task: " + id);
            if (def.Admin && !Win32.IsAdmin())
                ok = await RunElevatedAsync(def, payload ?? new(), _cts.Token);
            else
            {
                var ctx = new TaskContext { TaskId = id, Payload = payload ?? new(), Elevated = Win32.IsAdmin(), Cancellation = _cts.Token, Write = Emit };
                await def.Run(ctx);
                ok = ctx.Results.Count == 0 || ctx.Results.All(r => r.Ok);
                if (ctx.Results.Count > 0)
                    Emit(ok ? "Finished: every check passed." : "Finished: some checks did not pass. See the failed lines above.");
                else Emit("Finished.");
            }
        }
        catch (OperationCanceledException)
        {
            Emit("Cancelled.");
            ok = false;
        }
        catch (Exception ex)
        {
            Emit("Failed: " + ex.Message);
            ok = false;
        }
        finally
        {
            lock (_gate) IsRunning = false;
            RunningChanged?.Invoke(false);
            _cts.Dispose();
            _cts = null;
            Completed?.Invoke(label, ok);
        }
    }

    private async Task<bool> RunElevatedAsync(TaskDefinition def, Dictionary<string, string> payload, CancellationToken ct)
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

        Emit("Administrator permission is required for: " + def.Label);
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
            Emit("The administrator prompt was cancelled.");
            Cleanup(reqPath, logPath);
            return false;
        }

        if (process is null) { Emit("The elevated process did not start."); Cleanup(reqPath, logPath); return false; }

        long position = 0;
        try
        {
            while (true)
            {
                position = Pump(logPath, position);
                if (process.HasExited) break;
                await Task.Delay(120, ct);
            }
            position = Pump(logPath, position);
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

    private long Pump(string path, long position)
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
                Emit(line);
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

    private void Emit(string line)
    {
        var clean = line.Replace("\r", "").TrimEnd();
        if (clean.Length == 0) return;
        Ui.Post(() => Output?.Invoke(clean));
        try
        {
            Directory.CreateDirectory(Paths.LogDir);
            File.AppendAllText(Path.Combine(Paths.LogDir, "session.log"), DateTime.Now.ToString("HH:mm:ss") + "  " + clean + Environment.NewLine);
        }
        catch { }
    }
}

public sealed class ElevatedRequest
{
    public string TaskId { get; set; } = "";
    public Dictionary<string, string> Payload { get; set; } = new();
    public string LogPath { get; set; } = "";
}
