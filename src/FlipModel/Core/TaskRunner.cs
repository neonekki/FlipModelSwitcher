using System.IO;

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

    private Task<bool> RunElevatedAsync(TaskDefinition def, Dictionary<string, string> payload, CancellationToken ct)
        => Elevation.RunTaskAsync(def, payload, Emit, ct);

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
