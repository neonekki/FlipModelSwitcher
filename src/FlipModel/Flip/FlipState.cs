using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlipModel.Flip;

public sealed class FlipEntry
{
    public string ExePath { get; set; } = "";
    public bool Existed { get; set; }
    public string KeyName { get; set; } = "";
    public int? OriginalFlags { get; set; }
    public int? AppliedFlags { get; set; }
    public string AppliedMode { get; set; } = "";
    public string AppliedAt { get; set; } = "";
    public string LayersAdded { get; set; } = "";
    public string LayersRemoved { get; set; } = "";
    public string HklmLayersAdded { get; set; } = "";
    public string HklmLayersRemoved { get; set; } = "";

    /// <summary>True when FlipModel has an entry in the all-users compatibility key for this game.</summary>
    [JsonIgnore]
    public bool TouchedAllUsers => !string.IsNullOrWhiteSpace(HklmLayersAdded) || !string.IsNullOrWhiteSpace(HklmLayersRemoved);
}

public sealed class FlipHistoryItem
{
    public string Time { get; set; } = "";
    public string Action { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string Detail { get; set; } = "";
}

public sealed class FlipState
{
    public int Version { get; set; } = 4;
    public List<FlipEntry> Entries { get; set; } = new();
    public List<FlipHistoryItem> History { get; set; } = new();
}

public static class FlipStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly object Gate = new();

    public static FlipState Current { get; private set; } = new();

    public static void Load()
    {
        lock (Gate)
        {
            // A torn or corrupt state.json must not lose the restore data, so fall back to the last good copy.
            Current = Read(PathsState()) ?? Read(FlipModel.Core.Paths.StateBak) ?? new FlipState();
        }
    }

    private static string PathsState() => FlipModel.Core.Paths.StatePath;

    private static FlipState? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) return null;
            var state = JsonSerializer.Deserialize<FlipState>(text, Options);
            if (state is null) return null;
            state.Entries ??= new();
            state.History ??= new();
            foreach (var e in state.Entries) e.ExePath ??= "";
            return state;
        }
        catch { return null; }
    }

    public static void Save()
    {
        lock (Gate)
        {
            try
            {
                Core.Paths.Ensure();
                var path = PathsState();
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
                if (File.Exists(path))
                {
                    if (Read(path) is not null)
                    {
                        try { File.Copy(path, FlipModel.Core.Paths.StateBak, true); } catch { }
                    }
                }
                File.Move(tmp, path, true);
            }
            catch { }
        }
    }

    public static FlipEntry? Tracked(string path)
        => Current.Entries.FirstOrDefault(e => string.Equals(e.ExePath, path, StringComparison.OrdinalIgnoreCase));

    public static void Remember(string action, string exe, string detail)
    {
        Current.History.Add(new FlipHistoryItem
        {
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Action = action,
            ExePath = exe,
            Detail = detail
        });
        while (Current.History.Count > 400) Current.History.RemoveAt(0);
    }

    public static void Remove(string path)
    {
        Current.Entries.RemoveAll(e => string.Equals(e.ExePath, path, StringComparison.OrdinalIgnoreCase));
    }
}
