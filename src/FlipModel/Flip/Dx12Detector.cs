using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using FlipModel.Core;

namespace FlipModel.Flip;

/// <summary>
/// Guesses whether a game can render with Direct3D 12. DX12 always presents through the flip model and
/// ignores the GameConfigStore flip flag, so FlipModel warns before applying to such a game.
/// </summary>
public static class Dx12Detector
{
    private static readonly ConcurrentDictionary<string, bool> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static string CachePath => Path.Combine(Paths.DataDir, "dx12-cache-v2.json");
    private static bool _loaded;

    /// <summary>True when the exe imports d3d12.dll, ships the DirectX 12 Agility SDK, or is running
    /// with d3d12.dll loaded. Engines that load DirectX 12 at run time are only caught while running.</summary>
    public static bool Uses(string exe)
    {
        Load();
        if (LoadedInRunningProcess(exe)) return true;
        string key;
        try
        {
            var info = new FileInfo(exe);
            key = exe + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
        }
        catch { return false; }
        if (Cache.TryGetValue(key, out var hit)) return hit;

        var dir = Path.GetDirectoryName(exe) ?? "";
        var result = Directory.Exists(Path.Combine(dir, "D3D12")) || File.Exists(Path.Combine(dir, "D3D12Core.dll")) || Contains(exe);
        Cache[key] = result;
        return result;
    }

    public static void Save()
    {
        try { File.WriteAllText(CachePath, JsonSerializer.Serialize(Cache)); } catch { }
    }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try { File.Delete(Path.Combine(Paths.DataDir, "dx12-cache.json")); } catch { } // v1 string-search results
        try
        {
            if (File.Exists(CachePath) && JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(CachePath)) is { } saved)
                foreach (var (k, v) in saved) Cache[k] = v;
        }
        catch { }
    }

    /// <summary>True when the PE import table or delay-load table of the file names d3d12.dll.
    /// A plain string search is not used: Unreal and Rockstar DX11 games carry an unused d3d12.dll string.</summary>
    public static bool Contains(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var r = new BinaryReader(fs);
            if (r.ReadUInt16() != 0x5A4D) return false; // MZ
            fs.Position = 0x3C;
            var pe = r.ReadInt32();
            fs.Position = pe;
            if (r.ReadUInt32() != 0x4550) return false; // PE\0\0
            fs.Position = pe + 6;
            int sections = r.ReadUInt16();
            fs.Position = pe + 20;
            int optionalSize = r.ReadUInt16();
            var optional = pe + 24;
            fs.Position = optional;
            var pe32Plus = r.ReadUInt16() == 0x20B;
            var dirs = optional + (pe32Plus ? 112 : 96);

            var table = new List<(uint Va, uint Size, uint Raw)>();
            fs.Position = optional + optionalSize;
            for (var i = 0; i < sections; i++)
            {
                var start = fs.Position;
                fs.Position = start + 8;
                var vsize = r.ReadUInt32();
                var va = r.ReadUInt32();
                var rawSize = r.ReadUInt32();
                var raw = r.ReadUInt32();
                table.Add((va, Math.Max(vsize, rawSize), raw));
                fs.Position = start + 40;
            }
            long Offset(uint rva)
            {
                foreach (var (va, size, raw) in table)
                    if (rva >= va && rva < va + size) return raw + (rva - va);
                return -1;
            }
            string ReadName(uint rva)
            {
                var at = Offset(rva);
                if (at < 0) return "";
                fs.Position = at;
                var bytes = new List<byte>();
                for (byte b; bytes.Count < 260 && (b = r.ReadByte()) != 0;) bytes.Add(b);
                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            // Data directory 1 = imports (20-byte entries, name at +12); 13 = delay imports (32-byte, name at +4).
            foreach (var (index, entrySize, nameAt) in new[] { (1, 20, 12), (13, 32, 4) })
            {
                fs.Position = dirs + index * 8;
                var at = Offset(r.ReadUInt32());
                if (at < 0) continue;
                for (var n = 0; n < 4096; n++, at += entrySize)
                {
                    fs.Position = at + nameAt;
                    var nameRva = r.ReadUInt32();
                    if (nameRva == 0) break;
                    var save = fs.Position;
                    if (ReadName(nameRva).Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase)) return true;
                    fs.Position = save;
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>True when a running copy of the game has d3d12.dll loaded. Fails quietly for
    /// anti-cheat protected processes.</summary>
    public static bool LoadedInRunningProcess(string exe)
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (p)
            {
                try
                {
                    if (!string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (System.Diagnostics.ProcessModule m in p.Modules)
                        if (m.ModuleName.Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
            }
        }
        return false;
    }
}
