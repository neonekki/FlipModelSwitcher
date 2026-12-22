using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using FlipModel.Core;

namespace FlipModel.Flip;

public enum Dx12Support { None, Only, Both }

/// <summary>
/// Guesses whether a game can render with Direct3D 12, and whether it can use Direct3D 11 instead. DX12 always
/// presents through the flip model and ignores the GameConfigStore flip flag, so only the DX11 path can be switched.
/// </summary>
public static class Dx12Detector
{
    private static readonly ConcurrentDictionary<string, Dx12Support> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static string CachePath => Path.Combine(Paths.DataDir, "dx12-cache-v3.json");
    private static bool _loaded;

    /// <summary>DX12 signs: the exe imports d3d12.dll, ships the DirectX 12 Agility SDK, or is running with d3d12.dll
    /// loaded. Engines that load DirectX 12 at run time are only caught while running. RunningNow is about the current
    /// run only and never turns a game with both into a DX12-only one.</summary>
    public static (Dx12Support Support, bool RunningNow) Detect(string exe)
    {
        Load();
        var support = FromFiles(exe);
        var runningNow = LoadedInRunningProcess(exe);
        if (runningNow && support == Dx12Support.None) support = HasDx11(exe) ? Dx12Support.Both : Dx12Support.Only;
        return (support, runningNow);
    }

    private static Dx12Support FromFiles(string exe)
    {
        string key;
        try
        {
            var info = new FileInfo(exe);
            key = exe + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
        }
        catch { return Dx12Support.None; }
        if (Cache.TryGetValue(key, out var hit)) return hit;

        var dir = Path.GetDirectoryName(exe) ?? "";
        var dx12 = Directory.Exists(Path.Combine(dir, "D3D12")) || File.Exists(Path.Combine(dir, "D3D12Core.dll"))
            || Imports(exe).Contains("d3d12.dll", StringComparer.OrdinalIgnoreCase);
        var result = !dx12 ? Dx12Support.None : HasDx11(exe) ? Dx12Support.Both : Dx12Support.Only;
        Cache[key] = result;
        return result;
    }

    /// <summary>True when the game names the function that creates a DirectX 11 device. That covers imports and engines
    /// that load d3d11.dll at run time, and leaves out DX12 games that only use D3D11On12CreateDevice. A DX12 game that
    /// makes a DX11 device just for video still counts, so this means "has DX11 code", not "has a DX11 setting".</summary>
    private static bool HasDx11(string exe)
    {
        if (HasText(exe, "D3D11CreateDevice")) return true;
        if (HasText(exe, "D3D12CreateDevice")) return false;
        // No renderer in the exe itself (Unity): look in the DLLs it imports from its own folder.
        var dir = Path.GetDirectoryName(exe) ?? "";
        return Imports(exe).Select(dll => Path.Combine(dir, dll)).Any(dll => File.Exists(dll) && HasText(dll, "D3D11CreateDevice"));
    }

    private static bool HasText(string path, string text)
    {
        try
        {
            var ascii = Encoding.ASCII.GetBytes(text);
            var wide = Encoding.Unicode.GetBytes(text);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[1024 * 1024];
            var kept = 0;
            for (int read; (read = fs.Read(buffer, kept, buffer.Length - kept)) > 0;)
            {
                var block = buffer.AsSpan(0, kept + read);
                if (block.IndexOf(ascii) >= 0 || block.IndexOf(wide) >= 0) return true;
                kept = Math.Min(block.Length, wide.Length); // a match can straddle two reads
                block[^kept..].CopyTo(buffer);
            }
        }
        catch { }
        return false;
    }

    public static void Save()
    {
        try { File.WriteAllText(CachePath, JsonSerializer.Serialize(Cache)); } catch { }
    }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        // v1 string-search results, v2 without the DX11 check
        foreach (var old in new[] { "dx12-cache.json", "dx12-cache-v2.json" })
            try { File.Delete(Path.Combine(Paths.DataDir, old)); } catch { }
        try
        {
            if (File.Exists(CachePath) && JsonSerializer.Deserialize<Dictionary<string, Dx12Support>>(File.ReadAllText(CachePath)) is { } saved)
                foreach (var (k, v) in saved) Cache[k] = v;
        }
        catch { }
    }
    /// <summary>The DLLs named in the PE import table and delay-load table of the file.
    /// For DX12 a plain string search is not used: Unreal and Rockstar DX11 games carry an unused d3d12.dll string.</summary>
    private static List<string> Imports(string path)
    {
        var names = new List<string>();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var r = new BinaryReader(fs);
            if (r.ReadUInt16() != 0x5A4D) return names; // MZ
            fs.Position = 0x3C;
            var pe = r.ReadInt32();
            fs.Position = pe;
            if (r.ReadUInt32() != 0x4550) return names; // PE\0\0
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
                    names.Add(ReadName(nameRva));
                    fs.Position = save;
                }
            }
        }
        catch { }
        return names;
    }

    /// <summary>True when a running copy of the game has d3d12.dll loaded. Fails quietly for
    /// anti-cheat protected processes.</summary>
    private static bool LoadedInRunningProcess(string exe)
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
