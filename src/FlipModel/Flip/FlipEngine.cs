using System.IO;
using System.Text;
using Microsoft.Win32;
using FlipModel.Core;

namespace FlipModel.Flip;

public sealed record FlipRegEntry(string KeyName, string ExePath, int? Flags);
public sealed record FlipApplyResult(int Applied, int Skipped, int Failed, string Message);

public static class FlipEngine
{
    public const string ChildrenSub = @"System\GameConfigStore\Children";
    public const string LayersSub = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    public const string TokenFso = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
    public const string TokenDpi = "HIGHDPIAWARE";
    private static readonly string[] DpiRivals = { "DPIUNAWARE", "GDIDPISCALING" };
    private static bool _backedUp;

    public static Dictionary<string, FlipRegEntry> ReadRegistryMap()
    {
        var map = new Dictionary<string, FlipRegEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var children = Registry.CurrentUser.OpenSubKey(ChildrenSub, false);
            if (children is null) return map;
            foreach (var name in children.GetSubKeyNames())
            {
                using var sub = children.OpenSubKey(name, false);
                if (sub is null) continue;
                if (sub.GetValue("MatchedExeFullPath") is not string path || string.IsNullOrWhiteSpace(path)) continue;
                if (map.ContainsKey(path)) continue;
                var raw = sub.GetValue("Flags");
                int? flags = raw is int i ? i : null;
                map[path] = new FlipRegEntry(name, path, flags);
            }
        }
        catch { }
        return map;
    }

    public static Dictionary<string, string> ReadLayerMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LayersSub, false);
            if (key is null) return map;
            foreach (var name in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                map[name] = Convert.ToString(key.GetValue(name)) ?? "";
            }
        }
        catch { }
        return map;
    }

    public static string? GetLayerValue(string exe)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LayersSub, false);
            return key?.GetValue(exe) as string;
        }
        catch { return null; }
    }

    public static string[] SplitTokens(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? Array.Empty<string>()
            : value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

    private static string JoinUnique(string a, IEnumerable<string> b)
    {
        var seen = new List<string>();
        foreach (var token in SplitTokens(a).Concat(b))
        {
            if (!string.IsNullOrWhiteSpace(token) && !seen.Contains(token, StringComparer.Ordinal)) seen.Add(token);
        }
        return string.Join(' ', seen);
    }

    private static void SetLayer(string exe, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(LayersSub, true);
        key.SetValue(exe, value, RegistryValueKind.String);
    }

    private static void RemoveLayer(string exe)
    {
        using var key = Registry.CurrentUser.OpenSubKey(LayersSub, true);
        try { key?.DeleteValue(exe, false); } catch { }
    }

    private sealed class LayerChange
    {
        public List<string> Added { get; } = new();
        public List<string> Removed { get; } = new();
    }

    private static LayerChange AddLayers(string exe, bool fso, bool dpi)
    {
        var change = new LayerChange();
        var old = GetLayerValue(exe) ?? "";
        var tokens = SplitTokens(old).ToList();
        if (tokens.Count == 0) tokens.Add("~");
        if (fso && !tokens.Contains(TokenFso, StringComparer.Ordinal))
        {
            tokens.Add(TokenFso);
            change.Added.Add(TokenFso);
        }
        if (dpi)
        {
            for (var i = tokens.Count - 1; i >= 0; i--)
            {
                if (DpiRivals.Contains(tokens[i], StringComparer.OrdinalIgnoreCase))
                {
                    change.Removed.Add(tokens[i]);
                    tokens.RemoveAt(i);
                }
            }
            if (!tokens.Contains(TokenDpi, StringComparer.Ordinal))
            {
                tokens.Add(TokenDpi);
                change.Added.Add(TokenDpi);
            }
        }
        var value = string.Join(' ', tokens);
        if (!string.Equals(value, old.Trim(), StringComparison.Ordinal)) SetLayer(exe, value);
        return change;
    }

    private static string UndoLayerChange(FlipEntry entry)
    {
        var added = SplitTokens(entry.LayersAdded);
        var removed = SplitTokens(entry.LayersRemoved);
        if (added.Length == 0 && removed.Length == 0) return "";
        var value = GetLayerValue(entry.ExePath);
        if (value is null) return "compatibility flags were already gone";
        var tokens = SplitTokens(value)
            .Where(t => !added.Contains(t, StringComparer.Ordinal))
            .ToList();
        foreach (var t in removed)
            if (!tokens.Contains(t, StringComparer.Ordinal)) tokens.Add(t);
        var rest = tokens.Where(t => t != "~").ToList();
        if (rest.Count == 0)
        {
            RemoveLayer(entry.ExePath);
            return "removed compatibility flags";
        }
        SetLayer(entry.ExePath, string.Join(' ', tokens));
        return "removed the compatibility flags added by FlipModel";
    }

    public static void BackupRegistry()
    {
        if (_backedUp) return;
        try
        {
            Directory.CreateDirectory(Paths.BackupDir);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var jobs = new[]
            {
                (Sub: @"System\GameConfigStore", Reg: @"HKCU\System\GameConfigStore", File: $"GameConfigStore_{stamp}.reg"),
                (Sub: LayersSub, Reg: @"HKCU\" + LayersSub, File: $"AppCompatLayers_{stamp}.reg")
            };
            var saved = new List<string>();
            var tried = 0;
            foreach (var job in jobs)
            {
                using var key = Registry.CurrentUser.OpenSubKey(job.Sub);
                if (key is null) continue;
                tried++;
                var path = Path.Combine(Paths.BackupDir, job.File);
                try
                {
                    using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("reg.exe", $"export \"{job.Reg}\" \"{path}\" /y")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    });
                    if (p is not null) { p.WaitForExit(30000); if (p.ExitCode == 0 && File.Exists(path)) saved.Add(job.File); }
                }
                catch { }
            }
            if (tried == 0) { _backedUp = true; return; }
            if (saved.Count > 0)
            {
                _backedUp = true;
                FlipStore.Remember("Backup", "", "saved " + string.Join(", ", saved));
                var stale = Directory.GetFiles(Paths.BackupDir, "*.reg")
                    .Select(f => new FileInfo(f))
                    .OrderByDescending(f => f.LastWriteTime)
                    .Skip(20);
                foreach (var f in stale) { try { f.Delete(); } catch { } }
            }
        }
        catch { }
    }

    public static async Task<FlipApplyResult> ApplyAsync(IEnumerable<string> paths, FlipMode mode, int flags, bool fso, bool dpi, Action<string> log)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return new FlipApplyResult(0, 0, 0, "No valid .exe files selected.");
        BackupRegistry();
        var applied = 0;
        var skipped = 0;
        var failed = new List<string>();
        var registry = ReadRegistryMap();
        RegistryKey? root = null;
        try
        {
            root = Registry.CurrentUser.OpenSubKey(ChildrenSub, true) ?? Registry.CurrentUser.CreateSubKey(ChildrenSub, true);
        }
        catch (Exception ex)
        {
            return new FlipApplyResult(0, 0, list.Count, "Could not open the game registry: " + ex.Message);
        }

        try
        {
            foreach (var exe in list)
            {
                try
                {
                    var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    var tracked = FlipStore.Tracked(exe);
                    if (registry.TryGetValue(exe, out var current))
                    {
                        if (tracked is null && current.Flags == flags && !fso && !dpi)
                        {
                            FlipStore.Remember("Skipped", exe, "already set by something else; left alone");
                            log("Skipped " + Path.GetFileName(exe) + ": already set outside FlipModel.");
                            skipped++;
                            continue;
                        }
                        if (tracked is null)
                        {
                            tracked = new FlipEntry
                            {
                                ExePath = exe,
                                Existed = true,
                                KeyName = current.KeyName,
                                OriginalFlags = current.Flags,
                                AppliedAt = stamp
                            };
                            FlipStore.Current.Entries.Add(tracked);
                        }
                        else
                        {
                            if (!tracked.Existed && tracked.KeyName != current.KeyName)
                            {
                                tracked.Existed = true;
                                tracked.OriginalFlags = current.Flags;
                            }
                            tracked.KeyName = current.KeyName;
                        }

                        using var sub = root?.OpenSubKey(current.KeyName, true)
                            ?? throw new InvalidOperationException("The registry entry vanished while applying.");
                        sub.SetValue("Flags", flags, RegistryValueKind.DWord);
                        FlipStore.Remember("Applied", exe, $"{mode.Name}, was " + (current.Flags is null ? "no Flags value" : "0x" + current.Flags.Value.ToString("X")));
                        log("Applied " + mode.Name + " to " + Path.GetFileName(exe) + ".");
                    }
                    else
                    {
                        var guid = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
                        using (var sub = root!.CreateSubKey(guid, true))
                        {
                            sub.SetValue("MatchedExeFullPath", exe, RegistryValueKind.String);
                            sub.SetValue("Flags", flags, RegistryValueKind.DWord);
                        }
                        if (tracked is null)
                        {
                            tracked = new FlipEntry { ExePath = exe, Existed = false, KeyName = guid, OriginalFlags = null, AppliedAt = stamp };
                            FlipStore.Current.Entries.Add(tracked);
                        }
                        else
                        {
                            tracked.Existed = false;
                            tracked.KeyName = guid;
                            tracked.OriginalFlags = null;
                        }
                        FlipStore.Remember("Created", exe, mode.Name + ", no entry existed so one was made (Windows may not honor it)");
                        log("Created an entry for " + Path.GetFileName(exe) + " and applied " + mode.Name + ".");
                    }

                    tracked.AppliedAt = stamp;
                    tracked.AppliedFlags = flags;
                    tracked.AppliedMode = mode.Name;

                    _ = UndoLayerChange(tracked);
                    tracked.LayersAdded = "";
                    tracked.LayersRemoved = "";
                    if (fso || dpi)
                    {
                        var change = AddLayers(exe, fso, dpi);
                        tracked.LayersAdded = JoinUnique(tracked.LayersAdded, change.Added);
                        tracked.LayersRemoved = JoinUnique(tracked.LayersRemoved, change.Removed);
                        var notes = new List<string>();
                        if (fso) notes.Add("fullscreen optimizations off");
                        if (dpi) notes.Add("high DPI = application");
                        FlipStore.Remember("Compat", exe, string.Join(", ", notes));
                    }
                    applied++;
                }
                catch (Exception ex)
                {
                    failed.Add(Path.GetFileName(exe));
                    FlipStore.Remember("Error", exe, ex.Message);
                    log("Failed on " + Path.GetFileName(exe) + ": " + ex.Message);
                }
            }
        }
        finally
        {
            root?.Close();
            FlipStore.Save();
        }

        var message = $"{mode.Name} applied to {applied} game(s).";
        if (skipped > 0) message += $" {skipped} skipped.";
        if (failed.Count > 0) message += " Failed: " + string.Join(", ", failed) + ".";
        var running = RunningNames(list);
        if (running.Count > 0) message += " Restart " + string.Join(", ", running) + " for it to take effect.";
        else if (applied > 0) message += " Start the game to test it.";
        log(message);
        return new FlipApplyResult(applied, skipped, failed.Count, message);
    }

    public static FlipApplyResult Revert(IEnumerable<string> paths, Action<string> log)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (list.Count == 0) return new FlipApplyResult(0, 0, 0, "Nothing to revert.");
        BackupRegistry();
        var registry = ReadRegistryMap();
        RegistryKey? root = null;
        try { root = Registry.CurrentUser.OpenSubKey(ChildrenSub, true); } catch { }
        var ok = 0;
        var failed = new List<string>();
        try
        {
            foreach (var path in list)
            {
                var entry = FlipStore.Tracked(path);
                if (entry is null) { failed.Add(Path.GetFileName(path)); continue; }
                try
                {
                    var detail = "registry entry no longer existed";
                    if (root is not null && registry.TryGetValue(path, out var current))
                    {
                        var name = current.KeyName;
                        var dropKey = false;
                        using (var sub = root.OpenSubKey(name, true))
                        {
                            if (sub is not null)
                            {
                                if (entry.Existed)
                                {
                                    if (entry.OriginalFlags is null)
                                    {
                                        sub.DeleteValue("Flags", false);
                                        detail = "removed the Flags value (there was none before)";
                                    }
                                    else
                                    {
                                        sub.SetValue("Flags", entry.OriginalFlags.Value, RegistryValueKind.DWord);
                                        detail = "restored Flags to 0x" + entry.OriginalFlags.Value.ToString("X");
                                    }
                                }
                                else
                                {
                                    var others = sub.GetValueNames().Where(n => n != "MatchedExeFullPath" && n != "Flags").ToList();
                                    if (others.Count == 0 && sub.SubKeyCount == 0) dropKey = true;
                                    else
                                    {
                                        sub.DeleteValue("Flags", false);
                                        detail = "removed the Flags value (the entry holds other values, so it was kept)";
                                    }
                                }
                            }
                        }
                        if (dropKey)
                        {
                            root.DeleteSubKeyTree(name, false);
                            detail = "removed the entry created by FlipModel";
                        }
                    }
                    var layer = UndoLayerChange(entry);
                    if (!string.IsNullOrEmpty(layer)) detail += "; " + layer;
                    FlipStore.Remove(path);
                    FlipStore.Remember("Reverted", path, detail);
                    log("Reverted " + Path.GetFileName(path) + ": " + detail + ".");
                    ok++;
                }
                catch (Exception ex)
                {
                    failed.Add(Path.GetFileName(path));
                    log("Failed to revert " + Path.GetFileName(path) + ": " + ex.Message);
                }
            }
        }
        finally
        {
            root?.Close();
            FlipStore.Save();
        }
        var message = $"Reverted {ok} game(s). Restart them for it to take effect.";
        if (failed.Count > 0) message = $"Reverted {ok}. Failed: " + string.Join(", ", failed);
        log(message);
        return new FlipApplyResult(ok, 0, failed.Count, message);
    }

    private static List<string> RunningNames(IEnumerable<string> exes)
    {
        var result = new List<string>();
        try
        {
            foreach (var exe in exes)
            {
                var baseName = Path.GetFileNameWithoutExtension(exe);
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(baseName))
                {
                    string? module = null;
                    try { module = p.MainModule?.FileName; } catch { }
                    if (module is not null && string.Equals(module, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(Path.GetFileName(exe));
                        break;
                    }
                }
            }
        }
        catch { }
        return result;
    }
}
