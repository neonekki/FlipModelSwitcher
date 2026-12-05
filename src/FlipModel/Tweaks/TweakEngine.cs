using System.IO;
using System.Text.Json;
using FlipModel.Core;

namespace FlipModel.Tweaks;

public static class TweakEngine
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string SnapshotPath(string group) => Path.Combine(Paths.SnapshotDir, "snapshot_" + group + ".json");

    public static bool HasSnapshot(string group) => File.Exists(SnapshotPath(group));

    public static List<TweakResult> Apply(string group, IEnumerable<RegValue> allValues, IEnumerable<RegValue> values, string title, Action<string>? log = null)
    {
        var results = new List<TweakResult>();
        Paths.Ensure();
        var snap = SnapshotPath(group);
        try
        {
            if (!File.Exists(snap))
            {
                var entries = new List<SnapshotEntry>();
                foreach (var v in Dedupe(allValues))
                {
                    var state = RegistryUtil.Read(v);
                    entries.Add(new SnapshotEntry { H = v.Hive, P = v.Path, N = v.Name, Exists = state.Exists, K = state.Kind, D = state.Data });
                }
                File.WriteAllText(snap, JsonSerializer.Serialize(entries, Options));
                log?.Invoke($"Saved the original {entries.Count} value(s) for restore.");
            }
            else log?.Invoke("The original values were saved earlier; keeping those.");

            foreach (var v in values)
            {
                var name = string.IsNullOrEmpty(v.Name) ? "(Default)" : v.Name;
                try
                {
                    RegistryUtil.Write(v);
                    var state = RegistryUtil.Read(v);
                    var ok = RegistryUtil.Matches(state, v);
                    results.Add(new TweakResult(title, v.Label.Length > 0 ? v.Label : name, RegistryUtil.Friendly(v), ok));
                    log?.Invoke((ok ? "[ok] " : "[!!] ") + (v.Label.Length > 0 ? v.Label : name) + (ok ? "" : " could not be verified"));
                }
                catch (Exception ex)
                {
                    results.Add(new TweakResult(title, v.Label.Length > 0 ? v.Label : name, ex.Message, false));
                    log?.Invoke("[!!] " + name + ": " + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            log?.Invoke("[!!] " + ex.Message);
            results.Add(new TweakResult(title, "Snapshot", ex.Message, false));
        }
        return results;
    }

    public static List<TweakResult> Restore(string group, IEnumerable<RegValue>? defaults, string title, Action<string>? log = null)
    {
        var results = new List<TweakResult>();
        var snap = SnapshotPath(group);
        if (!File.Exists(snap))
        {
            if (defaults is null)
            {
                log?.Invoke("Nothing to restore: these values were not changed by FlipModel and there is no saved original.");
                results.Add(new TweakResult(title, "Restore", "No saved original values.", false));
                return results;
            }
            foreach (var v in defaults)
            {
                try
                {
                    RegistryUtil.Write(v);
                    var state = RegistryUtil.Read(v);
                    var ok = RegistryUtil.Matches(state, v);
                    results.Add(new TweakResult(title, v.Label.Length > 0 ? v.Label : v.Name, "Windows default", ok));
                    log?.Invoke((ok ? "[ok] " : "[!!] ") + (v.Label.Length > 0 ? v.Label : v.Name));
                }
                catch (Exception ex)
                {
                    results.Add(new TweakResult(title, v.Label.Length > 0 ? v.Label : v.Name, ex.Message, false));
                    log?.Invoke("[!!] " + ex.Message);
                }
            }
            return results;
        }

        List<SnapshotEntry> entries;
        try { entries = JsonSerializer.Deserialize<List<SnapshotEntry>>(File.ReadAllText(snap)) ?? new(); }
        catch (Exception ex)
        {
            log?.Invoke("[!!] The saved values could not be read: " + ex.Message);
            results.Add(new TweakResult(title, "Saved values", ex.Message, false));
            return results;
        }

        foreach (var s in entries)
        {
            var label = string.IsNullOrEmpty(s.N) ? "(Default) " + s.P : s.N;
            try
            {
                if (s.Exists)
                {
                    var v = new RegValue(s.H, s.P, s.N, s.K switch { "DWord" => RegKind.DWord, "Binary" => RegKind.Binary, _ => RegKind.String }, s.D);
                    RegistryUtil.Write(v);
                    var state = RegistryUtil.Read(v);
                    var ok = RegistryUtil.Matches(state, v);
                    results.Add(new TweakResult(title, label, "restored", ok));
                    log?.Invoke((ok ? "[ok] " : "[!!] ") + label + " restored");
                }
                else
                {
                    RegistryUtil.Delete(s.H, s.P, s.N);
                    var ok = !RegistryUtil.Read(s.H, s.P, s.N).Exists;
                    results.Add(new TweakResult(title, label, "removed (it did not exist before)", ok));
                    log?.Invoke((ok ? "[ok] " : "[!!] ") + label + " removed");
                }
            }
            catch (Exception ex)
            {
                results.Add(new TweakResult(title, label, ex.Message, false));
                log?.Invoke("[!!] " + label + ": " + ex.Message);
            }
        }

        if (results.All(r => r.Ok)) File.Delete(snap);
        return results;
    }

    public static bool IsApplied(IEnumerable<RegValue> values)
    {
        var list = values.ToList();
        return list.Count > 0 && list.All(v => RegistryUtil.Matches(RegistryUtil.Read(v), v));
    }

    public static bool AnyApplied(IEnumerable<RegValue> values) => values.Any(v => RegistryUtil.Matches(RegistryUtil.Read(v), v));

    private static IEnumerable<RegValue> Dedupe(IEnumerable<RegValue> values)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in values)
        {
            var key = v.Hive + "\\" + v.Path + "\\" + v.Name;
            if (seen.Add(key)) yield return v;
        }
    }

    public static List<TweakResult> Verify(string title, IEnumerable<RegValue> values)
    {
        return values.Select(v => new TweakResult(title, v.Label.Length > 0 ? v.Label : v.Name, RegistryUtil.Friendly(v), RegistryUtil.Matches(RegistryUtil.Read(v), v))).ToList();
    }
}
