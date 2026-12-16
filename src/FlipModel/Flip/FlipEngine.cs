using System.IO;
using Microsoft.Win32;
using FlipModel.Core;

namespace FlipModel.Flip;

public sealed record FlipRegKey(string Name, int? Flags);

/// <summary>Every GameConfigStore child that points at one executable. Windows sometimes keeps duplicates,
/// and it may read any of them, so writes go to all keys.</summary>
public sealed record FlipRegEntry(string ExePath, List<FlipRegKey> Keys)
{
    public string KeyName => Keys[0].Name;
    public int? Flags => Keys[0].Flags;
}
public sealed record FlipApplyResult(int Applied, int Skipped, int Failed, string Message);

public static class FlipEngine
{
    public const string ChildrenSub = @"System\GameConfigStore\Children";
    public const string ParentsSub = @"System\GameConfigStore\Parents";
    public const string LayersSub = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    public const string TokenFso = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
    public const string TokenDpi = "HIGHDPIAWARE";
    private static readonly string[] DpiRivals = { "DPIUNAWARE", "GDIDPISCALING" };
    private static bool _backedUp;

    private static RegistryKey Hive(bool allUsers) => allUsers ? Registry.LocalMachine : RegistryUtil.CurrentUser;

    public static Dictionary<string, FlipRegEntry> ReadRegistryMap()
    {
        var map = new Dictionary<string, FlipRegEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var children = RegistryUtil.CurrentUser.OpenSubKey(ChildrenSub, false);
            if (children is null) return map;
            foreach (var name in children.GetSubKeyNames())
            {
                using var sub = children.OpenSubKey(name, false);
                if (sub is null) continue;
                if (sub.GetValue("MatchedExeFullPath") is not string path || string.IsNullOrWhiteSpace(path)) continue;
                int? flags = sub.GetValue("Flags") is int i ? i : null;
                if (map.TryGetValue(path, out var entry)) entry.Keys.Add(new FlipRegKey(name, flags));
                else map[path] = new FlipRegEntry(path, new List<FlipRegKey> { new(name, flags) });
            }
        }
        catch { }
        return map;
    }

    public static Dictionary<string, string> ReadLayerMap(bool allUsers = false)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Hive(allUsers).OpenSubKey(LayersSub, false);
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

    public static string? GetLayerValue(string exe, bool allUsers = false)
    {
        try
        {
            using var key = Hive(allUsers).OpenSubKey(LayersSub, false);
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

    private static List<string> NormalizeTokens(IEnumerable<string> tokens)
    {
        var list = new List<string>();
        foreach (var token in tokens)
        {
            if (string.IsNullOrWhiteSpace(token)) continue;
            if (list.Contains(token, StringComparer.OrdinalIgnoreCase)) continue;
            list.Add(token);
        }
        var tilde = list.FindIndex(t => t == "~");
        if (tilde > 0)
        {
            list.RemoveAt(tilde);
            list.Insert(0, "~");
        }
        return list;
    }

    private static void SetLayer(string exe, string value, bool allUsers)
    {
        try
        {
            using var key = Hive(allUsers).CreateSubKey(LayersSub, true)
                ?? throw new UnauthorizedAccessException("Could not open the compatibility flags key.");
            key.SetValue(exe, value, RegistryValueKind.String);
        }
        catch (Exception ex)
        {
            throw new UnauthorizedAccessException(allUsers
                ? "Administrator rights are required to write the all-user compatibility flags. " + ex.Message
                : "Could not write the compatibility flags: " + ex.Message, ex);
        }
    }

    private static void RemoveLayer(string exe, bool allUsers)
    {
        try
        {
            using var key = Hive(allUsers).OpenSubKey(LayersSub, true);
            key?.DeleteValue(exe, false);
        }
        catch (Exception ex)
        {
            throw new UnauthorizedAccessException(allUsers
                ? "Administrator rights are required to remove the all-user compatibility flags. " + ex.Message
                : "Could not remove the compatibility flags: " + ex.Message, ex);
        }
    }

    private sealed class LayerChange
    {
        public List<string> Added { get; } = new();
        public List<string> Removed { get; } = new();
        public bool Cleared { get; set; }
    }

    private static LayerChange UpdateLayers(string exe, bool fso, bool dpi, bool allUsers)
    {
        var change = new LayerChange();
        var old = GetLayerValue(exe, allUsers);
        var tokens = NormalizeTokens(SplitTokens(old));
        var hadValue = old is not null;
        var touched = false;

        bool Remove(string token)
        {
            var index = tokens.FindIndex(t => string.Equals(t, token, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            change.Removed.Add(tokens[index]);
            tokens.RemoveAt(index);
            return true;
        }

        if (fso)
        {
            if (!tokens.Contains(TokenFso, StringComparer.OrdinalIgnoreCase))
            {
                tokens.Add(TokenFso);
                change.Added.Add(TokenFso);
                touched = true;
            }
        }
        else if (Remove(TokenFso))
        {
            change.Cleared = true;
            touched = true;
        }

        if (dpi)
        {
            for (var i = tokens.Count - 1; i >= 0; i--)
            {
                if (DpiRivals.Contains(tokens[i], StringComparer.OrdinalIgnoreCase))
                {
                    change.Removed.Add(tokens[i]);
                    tokens.RemoveAt(i);
                    touched = true;
                }
            }
            if (!tokens.Contains(TokenDpi, StringComparer.OrdinalIgnoreCase))
            {
                tokens.Add(TokenDpi);
                change.Added.Add(TokenDpi);
                touched = true;
            }
        }
        else if (Remove(TokenDpi))
        {
            change.Cleared = true;
            touched = true;
        }

        if (!touched) return change;

        var rest = tokens.Where(t => t != "~").ToList();
        if (rest.Count == 0)
        {
            // Nothing left for this executable, so drop the whole layer value instead of leaving a bare "~".
            if (hadValue) RemoveLayer(exe, allUsers);
            return change;
        }

        var value = "~ " + string.Join(' ', rest);
        if (!string.Equals(value, old?.Trim(), StringComparison.Ordinal)) SetLayer(exe, value, allUsers);
        return change;
    }

    private static bool HasFlipLayers(string exe, bool allUsers)
    {
        var tokens = SplitTokens(GetLayerValue(exe, allUsers));
        return tokens.Contains(TokenFso, StringComparer.OrdinalIgnoreCase)
            || tokens.Contains(TokenDpi, StringComparer.OrdinalIgnoreCase);
    }

    private static string UndoLayerChange(FlipEntry entry, bool allUsers)
    {
        var added = SplitTokens(allUsers ? entry.HklmLayersAdded : entry.LayersAdded);
        var removed = SplitTokens(allUsers ? entry.HklmLayersRemoved : entry.LayersRemoved);
        if (added.Length == 0 && removed.Length == 0) return "";
        var value = GetLayerValue(entry.ExePath, allUsers);
        if (value is null) return "compatibility flags were already gone";
        var tokens = NormalizeTokens(SplitTokens(value))
            .Where(t => !added.Contains(t, StringComparer.OrdinalIgnoreCase))
            .ToList();
        foreach (var t in removed)
            if (!tokens.Contains(t, StringComparer.OrdinalIgnoreCase)) tokens.Add(t);
        var rest = tokens.Where(t => t != "~").ToList();
        if (rest.Count == 0)
        {
            RemoveLayer(entry.ExePath, allUsers);
            return "removed compatibility flags";
        }
        SetLayer(entry.ExePath, string.Join(' ', tokens), allUsers);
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
                (Sub: @"System\GameConfigStore", Reg: RegistryUtil.CurrentUser.Name + @"\System\GameConfigStore", File: $"GameConfigStore_{stamp}.reg"),
                (Sub: LayersSub, Reg: RegistryUtil.CurrentUser.Name + @"\" + LayersSub, File: $"AppCompatLayers_{stamp}.reg"),
                (Sub: LayersSub, Reg: @"HKLM\" + LayersSub, File: $"AppCompatLayersAllUsers_{stamp}.reg")
            };
            var saved = new List<string>();
            var tried = 0;
            foreach (var job in jobs)
            {
                var hive = job.Reg.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase) ? Registry.LocalMachine : RegistryUtil.CurrentUser;
                using var key = hive.OpenSubKey(job.Sub);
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
                    .Skip(9); // the last three backup runs
                foreach (var f in stale) { try { f.Delete(); } catch { } }
            }
        }
        catch { }
    }

    public static FlipApplyResult Apply(IEnumerable<string> paths, FlipMode mode, int flags, bool fso, bool dpi, Action<string> log, bool allUsers = false)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return new FlipApplyResult(0, 0, 0, "No valid .exe files selected.");
        if (allUsers && !Win32.IsAdmin())
            return new FlipApplyResult(0, 0, list.Count, "All-user compatibility flags need administrator rights.");
        // Another FlipModel window or the elevated child may have saved since this process loaded.
        FlipStore.Load();
        BackupRegistry();
        var applied = 0;
        var skipped = 0;
        var failed = new List<string>();
        var registry = ReadRegistryMap();
        RegistryKey? root = null;
        try
        {
            root = RegistryUtil.CurrentUser.OpenSubKey(ChildrenSub, true) ?? RegistryUtil.CurrentUser.CreateSubKey(ChildrenSub, true);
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
                        if (tracked is null && current.Flags == flags && !fso && !dpi && !HasFlipLayers(exe, allUsers))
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
                        else if (!tracked.Existed && current.Keys.FirstOrDefault(k => k.Name != tracked.KeyName) is { } windowsKey)
                        {
                            // Windows registered the game itself since FlipModel created an entry; restore to its value.
                            tracked.Existed = true;
                            tracked.KeyName = windowsKey.Name;
                            tracked.OriginalFlags = windowsKey.Flags;
                        }

                        var written = 0;
                        var repaired = new List<string>();
                        foreach (var key in current.Keys)
                        {
                            using var sub = root?.OpenSubKey(key.Name, true);
                            if (sub is null) continue;
                            sub.SetValue("Flags", flags, RegistryValueKind.DWord);
                            repaired.AddRange(CompleteEntry(root!, sub, key.Name, exe));
                            written++;
                        }
                        if (repaired.Count > 0)
                            log("Completed the Windows entry for " + Path.GetFileName(exe) + ": added " + string.Join(", ", repaired.Distinct()) + ".");
                        if (written == 0) throw new InvalidOperationException("The registry entry vanished while applying.");
                        var was = current.Flags is null ? "no Flags value" : "0x" + current.Flags.Value.ToString("X");
                        FlipStore.Remember("Applied", exe, $"{mode.Name}, was {was}" + (written > 1 ? $", {written} duplicate entries" : ""));
                        log("Applied " + mode.Name + " to " + Path.GetFileName(exe) + (written > 1 ? $" ({written} entries)." : "."));
                    }
                    else
                    {
                        // Same shape Windows uses: lowercase GUID without braces.
                        var guid = Guid.NewGuid().ToString();
                        using (var sub = root!.CreateSubKey(guid, true))
                        {
                            sub.SetValue("MatchedExeFullPath", exe, RegistryValueKind.String);
                            sub.SetValue("Flags", flags, RegistryValueKind.DWord);
                            CompleteEntry(root, sub, guid, exe);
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
                        FlipStore.Remember("Created", exe, mode.Name + ", Windows had no entry, so FlipModel created a complete one");
                        log("Windows had no entry for " + Path.GetFileName(exe) + "; created one the way Windows does and applied " + mode.Name + ".");
                    }

                    tracked.AppliedAt = stamp;
                    tracked.AppliedFlags = flags;
                    tracked.AppliedMode = mode.Name;

                    _ = UndoLayerChange(tracked, false);
                    _ = UndoLayerChange(tracked, true);
                    tracked.LayersAdded = "";
                    tracked.LayersRemoved = "";
                    tracked.HklmLayersAdded = "";
                    tracked.HklmLayersRemoved = "";

                    var change = UpdateLayers(exe, fso, dpi, allUsers);
                    var layers = SplitTokens(GetLayerValue(exe, allUsers));
                    var missing = new List<string>();
                    if (fso && !layers.Contains(TokenFso, StringComparer.OrdinalIgnoreCase)) missing.Add("fullscreen optimizations");
                    if (dpi && !layers.Contains(TokenDpi, StringComparer.OrdinalIgnoreCase)) missing.Add("high DPI application scaling");
                    if (!fso && layers.Contains(TokenFso, StringComparer.OrdinalIgnoreCase)) missing.Add("fullscreen optimizations (remove)");
                    if (!dpi && layers.Contains(TokenDpi, StringComparer.OrdinalIgnoreCase)) missing.Add("high DPI application scaling (remove)");
                    if (missing.Count > 0)
                        throw new InvalidOperationException("The compatibility flags did not stick: " + string.Join(", ", missing) + ".");

                    if (change.Added.Count > 0 || change.Removed.Count > 0)
                    {
                        log("Compatibility flags for " + Path.GetFileName(exe) + (allUsers ? " (all users): " : ": ")
                            + (layers.Length == 0 ? "none" : string.Join(' ', layers)));
                        if (allUsers)
                        {
                            tracked.HklmLayersAdded = JoinUnique("", change.Added);
                            tracked.HklmLayersRemoved = JoinUnique("", change.Removed);
                        }
                        else
                        {
                            tracked.LayersAdded = JoinUnique("", change.Added);
                            tracked.LayersRemoved = JoinUnique("", change.Removed);
                        }
                    }

                    var notes = new List<string>();
                    if (fso) notes.Add("fullscreen optimizations off");
                    if (dpi) notes.Add("high DPI = application");
                    if (change.Cleared) notes.Add("compatibility flags cleared");
                    if (notes.Count > 0)
                    {
                        var scope = allUsers ? " (all users)" : "";
                        FlipStore.Remember("Compat", exe, string.Join(", ", notes) + scope);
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
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return new FlipApplyResult(0, 0, 0, "Nothing to revert.");
        FlipStore.Load();
        BackupRegistry();
        var registry = ReadRegistryMap();
        RegistryKey? root = null;
        try { root = RegistryUtil.CurrentUser.OpenSubKey(ChildrenSub, true); } catch { }
        var ok = 0;
        var untracked = new List<string>();
        var failed = new List<string>();
        try
        {
            foreach (var path in list)
            {
                var entry = FlipStore.Tracked(path);
                if (entry is null) { untracked.Add(Path.GetFileName(path)); continue; }
                try
                {
                    var detail = "registry entry no longer existed";
                    if (root is not null && registry.TryGetValue(path, out var current))
                    {
                        if (entry.Existed)
                        {
                            // Apply wrote every duplicate key, so restore every one of them.
                            foreach (var key in current.Keys)
                            {
                                using var sub = root.OpenSubKey(key.Name, true);
                                if (sub is null) continue;
                                if (entry.OriginalFlags is null) sub.DeleteValue("Flags", false);
                                else sub.SetValue("Flags", entry.OriginalFlags.Value, RegistryValueKind.DWord);
                            }
                            detail = entry.OriginalFlags is null
                                ? "removed the Flags value (there was none before)"
                                : "restored Flags to 0x" + entry.OriginalFlags.Value.ToString("X");
                        }
                        else if (current.Keys.Any(k => k.Name == entry.KeyName))
                        {
                            // FlipModel created this entry, so restoring removes it; Windows makes its own when needed.
                            root.DeleteSubKeyTree(entry.KeyName, false);
                            Unlink(entry.KeyName, path);
                            detail = "removed the entry created by FlipModel";
                        }
                    }
                    var layer = UndoLayerChange(entry, false);
                    if (!string.IsNullOrEmpty(layer)) detail += "; " + layer;
                    var hklm = UndoLayerChange(entry, true);
                    if (!string.IsNullOrEmpty(hklm)) detail += "; all users: " + hklm;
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
        var message = ok > 0 ? $"Restored {ok} game(s). Restart them for it to take effect." : "Nothing was restored.";
        if (untracked.Count > 0) message += " No saved values for " + string.Join(", ", untracked) + "; use Delete all values to reset those.";
        if (failed.Count > 0) message += " Failed: " + string.Join(", ", failed) + ".";
        log(message);
        return new FlipApplyResult(ok, untracked.Count, failed.Count, message);
    }

    /// <summary>
    /// Deletes every flip and compatibility value for the games, whether or not FlipModel saved them.
    /// Windows and the game recreate their defaults on the next launch.
    /// </summary>
    public static FlipApplyResult DeleteAll(IEnumerable<string> paths, Action<string> log)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return new FlipApplyResult(0, 0, 0, "No valid .exe files selected.");
        FlipStore.Load();
        BackupRegistry();
        var registry = ReadRegistryMap();
        RegistryKey? root = null;
        try { root = RegistryUtil.CurrentUser.OpenSubKey(ChildrenSub, true); } catch { }
        var cleared = 0;
        var failed = new List<string>();
        try
        {
            foreach (var exe in list)
            {
                try
                {
                    var notes = new List<string>();
                    if (root is not null && registry.TryGetValue(exe, out var current))
                    {
                        foreach (var key in current.Keys)
                        {
                            root.DeleteSubKeyTree(key.Name, false);
                            Unlink(key.Name, exe);
                        }
                        notes.Add(current.Keys.Count > 1 ? $"{current.Keys.Count} flip entries" : "flip entry");
                    }
                    if (GetLayerValue(exe, false) is not null)
                    {
                        RemoveLayer(exe, false);
                        notes.Add("compatibility flags");
                    }
                    if (GetLayerValue(exe, true) is not null)
                    {
                        RemoveLayer(exe, true);
                        notes.Add("all-user compatibility flags");
                    }

                    var detail = notes.Count == 0
                        ? "nothing was set"
                        : "deleted " + string.Join(" and ", notes) + "; Windows recreates the defaults on launch";
                    FlipStore.Remove(exe);
                    FlipStore.Remember("Deleted", exe, detail);
                    log("Deleted values for " + Path.GetFileName(exe) + ": " + detail + ".");
                    cleared++;
                }
                catch (Exception ex)
                {
                    failed.Add(Path.GetFileName(exe));
                    FlipStore.Remember("Error", exe, ex.Message);
                    log("Failed to delete values for " + Path.GetFileName(exe) + ": " + ex.Message);
                }
            }
        }
        finally
        {
            root?.Close();
            FlipStore.Save();
        }

        var message = $"Deleted all values for {cleared} game(s). Windows recreates the defaults when a game starts.";
        if (failed.Count > 0) message += " Failed: " + string.Join(", ", failed) + ".";
        log(message);
        return new FlipApplyResult(cleared, 0, failed.Count, message);
    }

    /// <summary>Key name under Parents: SHA-1 of the lowercase file name in UTF-16, as Windows computes it.</summary>
    public static string ParentKeyName(string exe)
        => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(
            System.Text.Encoding.Unicode.GetBytes(Path.GetFileName(exe).ToLowerInvariant()))).ToLowerInvariant();

    /// <summary>Fills in every value Windows itself writes for a game, so a FlipModel-made entry is
    /// indistinguishable from one Windows registered, and links it under Parents. Existing values stay.
    /// Returns the names of the values it added.</summary>
    internal static List<string> CompleteEntry(RegistryKey children, RegistryKey entry, string keyName, string exe)
    {
        var added = new List<string>();
        void Ensure(string name, object value, RegistryValueKind kind)
        {
            if (entry.GetValue(name) is not null) return;
            entry.SetValue(name, value, kind);
            added.Add(name);
        }

        Ensure("Type", 1, RegistryValueKind.DWord);
        if (SampleRevision(children) is int revision) Ensure("Revision", revision, RegistryValueKind.DWord);
        // Parent is the lowercase file name, DPAPI-encrypted for this user. Another account's key cannot
        // be used from here, so skip it then; Windows fills it in on the next launch.
        if (RegistryUtil.CurrentUserIsCaller)
        {
            try { Ensure("Parent", Win32.Protect(System.Text.Encoding.Unicode.GetBytes(Path.GetFileName(exe).ToLowerInvariant())), RegistryValueKind.Binary); }
            catch { }
        }
        Ensure("GameDVR_GameGUID", Guid.NewGuid().ToString(), RegistryValueKind.String);
        Ensure("LastAccessed", DateTime.UtcNow.ToFileTimeUtc(), RegistryValueKind.QWord);

        using var parent = RegistryUtil.CurrentUser.CreateSubKey(ParentsSub + "\\" + ParentKeyName(exe), true);
        var list = (parent.GetValue("Children") as string[] ?? Array.Empty<string>()).ToList();
        if (!list.Contains(keyName, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(keyName);
            parent.SetValue("Children", list.ToArray(), RegistryValueKind.MultiString);
            added.Add("Parents link");
        }
        return added;
    }

    /// <summary>Removes a child from its Parents list, and the Parents key once it lists no child.</summary>
    private static void Unlink(string keyName, string exe)
    {
        try
        {
            var sub = ParentsSub + "\\" + ParentKeyName(exe);
            using (var parent = RegistryUtil.CurrentUser.OpenSubKey(sub, true))
            {
                if (parent?.GetValue("Children") is not string[] list) return;
                var rest = list.Where(c => !c.Equals(keyName, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (rest.Length > 0) { parent.SetValue("Children", rest, RegistryValueKind.MultiString); return; }
            }
            RegistryUtil.CurrentUser.DeleteSubKeyTree(sub, false);
        }
        catch { }
    }

    /// <summary>The Revision Windows stamps on its own entries; copied so a new entry matches them.</summary>
    private static int? SampleRevision(RegistryKey children)
    {
        foreach (var name in children.GetSubKeyNames())
        {
            using var sub = children.OpenSubKey(name, false);
            if (sub?.GetValue("Revision") is int revision && sub.GetValue("Parent") is not null) return revision;
        }
        return null;
    }

    private static List<string> RunningNames(IEnumerable<string> exes)
    {
        try
        {
            var running = Win32.RunningExePaths();
            return exes.Where(running.Contains).Select(Path.GetFileName).OfType<string>().ToList();
        }
        catch { return new List<string>(); }
    }
}
