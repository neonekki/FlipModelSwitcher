using System.Collections.Concurrent;

namespace FlipModel.Core;

public sealed class TaskContext
{
    public required string TaskId { get; init; }
    public required Dictionary<string, string> Payload { get; init; }
    public required bool Elevated { get; init; }
    public required CancellationToken Cancellation { get; init; }
    public required Action<string> Write { get; init; }
    public List<Tweaks.TweakResult> Results { get; } = new();

    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public string? Get(string key) => _values.TryGetValue(key, out var value) ? value : null;
    public void Set(string key, string value) => _values[key] = value;

    public void Log(string line) => Write(line);
    public void Ok(string line) => Write("[ok] " + line);
    public void Warn(string line) => Write("[!!] " + line);
    public void Step(string line) => Write("-- " + line);

    public void Add(Tweaks.TweakResult result)
    {
        Results.Add(result);
        Write((result.Ok ? "[ok] " : "[!!] ") + result.Label + (string.IsNullOrWhiteSpace(result.Detail) ? "" : "  (" + result.Detail + ")"));
    }

    public void AddRange(IEnumerable<Tweaks.TweakResult> results)
    {
        foreach (var r in results) Add(r);
    }

    public bool IsAdmin => Elevated || Win32.IsAdmin();
}
