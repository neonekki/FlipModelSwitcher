using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FlipModel.Flip;

public sealed record GameInfo(string Game, string Source, string Path);

public static class GameScanner
{
    private static readonly Regex Junk = new(
        @"^(unins\w*|vc_?redist.*|dxsetup|dxwebsetup|dotnet.*|UnityCrashHandler.*|crashpad.*|crashreport.*|UE4?PrereqSetup.*|setup|installer|EasyAntiCheat.*|BEService.*|notification_helper)\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<GameInfo> GetInstalledGames()
    {
        var list = new List<GameInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string game, string source, string? exe)
        {
            if (string.IsNullOrWhiteSpace(exe)) return;
            string full;
            try { full = Path.GetFullPath(exe); } catch { return; }
            if (!File.Exists(full) || !seen.Add(full)) return;
            list.Add(new GameInfo(string.IsNullOrWhiteSpace(game) ? Path.GetFileNameWithoutExtension(full) : game, source, full));
        }

        try
        {
            foreach (var steamApps in SteamLibraries())
            {
                foreach (var manifest in Directory.GetFiles(steamApps, "appmanifest_*.acf"))
                {
                    try
                    {
                        var text = File.ReadAllText(manifest);
                        var dirMatch = Regex.Match(text, "\"installdir\"\\s+\"([^\"]*)\"");
                        if (!dirMatch.Success) continue;
                        var nameMatch = Regex.Match(text, "\"name\"\\s+\"([^\"]*)\"");
                        var name = nameMatch.Success ? nameMatch.Groups[1].Value : dirMatch.Groups[1].Value;
                        if (Regex.IsMatch(name, @"^(Steamworks Common Redistributables|Steam Linux Runtime.*|Proton.*)$")) continue;
                        foreach (var exe in FindGameExes(Path.Combine(steamApps, "common", dirMatch.Groups[1].Value)))
                            Add(name, "Steam", exe);
                    }
                    catch { }
                }
            }
        }
        catch { }

        try
        {
            var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (Directory.Exists(epic))
            {
                foreach (var file in Directory.GetFiles(epic, "*.item"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(file));
                        var root = doc.RootElement;
                        var install = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() : null;
                        if (string.IsNullOrWhiteSpace(install)) continue;
                        var name = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() ?? "Epic game" : "Epic game";
                        if (root.TryGetProperty("LaunchExecutable", out var le) && le.GetString() is { Length: > 0 } launch)
                            Add(name, "Epic", Path.Combine(install, launch));
                        foreach (var exe in FindGameExes(install)) Add(name, "Epic", exe);
                    }
                    catch { }
                }
            }
        }
        catch { }

        try
        {
            using var gog = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games", false);
            if (gog is not null)
            {
                foreach (var name in gog.GetSubKeyNames())
                {
                    using var key = gog.OpenSubKey(name, false);
                    if (key is null) continue;
                    var game = Convert.ToString(key.GetValue("gameName")) ?? "GOG game";
                    if (key.GetValue("exe") is string direct) Add(game, "GOG", direct);
                    if (key.GetValue("path") is string folder)
                        foreach (var exe in FindGameExes(folder)) Add(game, "GOG", exe);
                }
            }
        }
        catch { }

        return list.OrderBy(g => g.Game, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> SteamLibraries()
    {
        var libraries = new List<string>();
        string? root = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", false);
            root = key?.GetValue("SteamPath") as string;
        }
        catch { }
        if (string.IsNullOrWhiteSpace(root)) return libraries;
        root = root.Replace('/', '\\');
        var first = Path.Combine(root, "steamapps");
        if (Directory.Exists(first)) libraries.Add(first);
        var vdf = Path.Combine(first, "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            try
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var folder = m.Groups[1].Value.Replace(@"\\", @"\");
                    var apps = Path.Combine(folder, "steamapps");
                    if (Directory.Exists(apps) && !libraries.Contains(apps, StringComparer.OrdinalIgnoreCase)) libraries.Add(apps);
                }
            }
            catch { }
        }
        return libraries;
    }

    private static List<string> FindGameExes(string folder)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return found;
        var spots = new List<string> { folder, Path.Combine(folder, "Binaries", "Win64"), Path.Combine(folder, "bin", "x64") };
        try
        {
            foreach (var sub in Directory.GetDirectories(folder))
                spots.Add(Path.Combine(sub, "Binaries", "Win64"));
        }
        catch { }
        foreach (var spot in spots)
        {
            if (!Directory.Exists(spot)) continue;
            try
            {
                foreach (var exe in Directory.GetFiles(spot, "*.exe"))
                    if (!Junk.IsMatch(Path.GetFileName(exe))) found.Add(exe);
            }
            catch { }
        }
        return found;
    }
}
