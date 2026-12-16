using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FlipModel.Flip;

public sealed record GameInfo(string Game, string Source, string Path);

public static class GameScanner
{
    private static readonly Regex Junk = new(
        @"^(unins\w*|.*uninstall.*|vc_?redist.*|dxsetup|dxwebsetup|dotnet.*|.*CrashHandler.*|crashpad.*|crashreport.*|CrashReportClient|.*BugReport.*|UE4?PrereqSetup.*|setup|installer|EasyAntiCheat.*|EAAntiCheat.*|BEService.*|start_protected_game|notification_helper|CefSharp\..*|QtWebEngineProcess|7za?|python\w*|pythonw)\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Bundled tools, launchers and helpers that sit next to the real game binary.
    private static readonly Regex Tools = new(
        @"^(hammer\w*|hlmv|hlfaceposer|bspzip|dmxconvert|dmxedit|gmad|gmpublish|studiomdl|vbsp|vrad|vvis|vtex|vpk|captioncompiler|demoinfo|height2\w+|normal2\w+|shadercompile|motionmapper|qc_eyes|glview|mksheet|vconsole2|resourcecompiler|.*LanguageSelect|.*Launcher|Play\w+|.*_BE|.*CrashMailer.*|EOSBootstrapper|EpicWebHelper|UnrealCEFSubProcess|.*CefSubProcess|.*WebHelper|GameLoader|.*Updater|.*Benchmark.*|.*Editor|.*Server|srcds\w*|.*Report\w*|.*Diagnostic\w*|.*Config\w*|.*Settings)\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed class Group(string game, string source, string folder)
    {
        public string Game = game, Source = source, Folder = folder;
        public readonly Dictionary<string, int> Exes = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>One entry per installed game: the executable that most likely owns the game window.
    /// Other executables in the folder can still be added by hand.</summary>
    public static List<GameInfo> GetInstalledGames()
    {
        var groups = new List<Group>();

        void Add(string game, string source, string? exe, string? folder = null, int bonus = 0)
        {
            if (string.IsNullOrWhiteSpace(exe)) return;
            string full;
            try { full = Path.GetFullPath(exe); } catch { return; }
            if (!File.Exists(full)) return;
            folder = string.IsNullOrWhiteSpace(folder) ? Path.GetDirectoryName(full)! : Path.GetFullPath(folder);
            var group = groups.FirstOrDefault(g => g.Source == source && g.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
            if (group is null) groups.Add(group = new Group(string.IsNullOrWhiteSpace(game) ? Path.GetFileNameWithoutExtension(full) : game, source, folder));
            group.Exes[full] = Math.Max(group.Exes.GetValueOrDefault(full), bonus);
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
                        var folder = Path.Combine(steamApps, "common", dirMatch.Groups[1].Value);
                        foreach (var exe in FindGameExes(folder)) Add(name, "Steam", exe, folder);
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
                            Add(name, "Epic", Path.Combine(install, launch), install, 300);
                        foreach (var exe in FindGameExes(install)) Add(name, "Epic", exe, install);
                    }
                    catch { }
                }
            }
        }
        catch { }

        try
        {
            using var ubi = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", false);
            if (ubi is not null)
            {
                foreach (var id in ubi.GetSubKeyNames())
                {
                    using var key = ubi.OpenSubKey(id, false);
                    if (key?.GetValue("InstallDir") is not string folder) continue;
                    folder = folder.Replace('/', '\\').TrimEnd('\\');
                    var name = Path.GetFileName(folder);
                    foreach (var exe in FindGameExes(folder)) Add(name, "Ubisoft", exe, folder);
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
                    var folder = key.GetValue("path") as string;
                    if (key.GetValue("exe") is string direct) Add(game, "GOG", direct, folder, 300);
                    if (folder is not null)
                        foreach (var exe in FindGameExes(folder)) Add(game, "GOG", exe, folder);
                }
            }
        }
        catch { }

        // Every executable Windows itself registered in GameConfigStore. These are the entries the flip flag
        // actually lives on, so they apply reliably even for games no launcher scan finds.
        try
        {
            foreach (var path in FlipEngine.ReadRegistryMap().Keys)
            {
                if (Junk.IsMatch(Path.GetFileName(path))) continue;
                // An executable Windows saw running as a game is the best pick for its install folder.
                var owner = groups.FirstOrDefault(g => path.StartsWith(g.Folder + "\\", StringComparison.OrdinalIgnoreCase));
                if (owner is not null) Add(owner.Game, owner.Source, path, owner.Folder, 1000);
                else Add(FriendlyName(path), "Windows", path);
            }
        }
        catch { }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<GameInfo>();
        foreach (var group in groups)
        {
            var best = group.Exes.Where(e => !seen.Contains(e.Key)).OrderByDescending(e => Score(group, e.Key, e.Value)).Select(e => e.Key).FirstOrDefault();
            if (best is not null && seen.Add(best)) list.Add(new GameInfo(group.Game, group.Source, best));
        }
        return list.OrderBy(g => g.Game, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Letters(string text) => new(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Ranks how likely an executable is the one that owns the game window.</summary>
    public static int Score(string game, string folder, string exe, int bonus)
    {
        var file = Path.GetFileNameWithoutExtension(exe);
        var score = bonus;
        if (Tools.IsMatch(Path.GetFileName(exe))) score -= 400;
        // Unreal Engine: Game.exe is a stub that starts Game-Win64-Shipping.exe, which owns the window.
        if (file.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase)) score += 500;
        var name = Letters(Regex.Replace(file, "-?Win64-?Shipping$", "", RegexOptions.IgnoreCase));
        if (name.Length >= 3 && new[] { Letters(game), Letters(Path.GetFileName(folder)) }
                .Any(t => t.Length >= 3 && (t.Contains(name) || name.Contains(t)))) score += 200;
        try { score += (int)Math.Min(300, new FileInfo(exe).Length / (1024 * 1024)); } catch { }
        return score;
    }

    private static int Score(Group group, string exe, int bonus) => Score(group.Game, group.Folder, exe, bonus);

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

    /// <summary>The file's own description ("Cyberpunk 2077") when it has one, else its file name.</summary>
    public static string FriendlyName(string exe)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
            foreach (var text in new[] { info.FileDescription, info.ProductName })
                if (!string.IsNullOrWhiteSpace(text) && text.Trim().Length > 1) return text.Trim();
        }
        catch { }
        return Regex.Replace(Path.GetFileNameWithoutExtension(exe), "-?Win64-?Shipping$", "", RegexOptions.IgnoreCase);
    }

    // Common places engines keep the real game binary, relative to the install folder or one level below it.
    private static readonly string[] BinarySpots = { "", @"Binaries\Win64", @"bin\x64", @"bin\win64", "bin64", "x64", "Win64", @"Game\Bin64" };

    private static List<string> FindGameExes(string folder)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return found;
        var spots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spot in BinarySpots) spots.Add(Path.Combine(folder, spot));
        try
        {
            foreach (var sub in Directory.GetDirectories(folder))
                foreach (var spot in BinarySpots.Skip(1)) spots.Add(Path.Combine(sub, spot));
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
