using Microsoft.Win32;
using System.Globalization;

namespace FlipModel.Core;

public enum RegKind { DWord, String, Binary, Delete }

public sealed record RegValue(string Hive, string Path, string Name, RegKind Kind, object? Data, string Label = "")
{
    public string FullPath => Hive + "\\" + Path + (string.IsNullOrEmpty(Name) ? "" : "\\" + Name);
}

public sealed record RegState(bool Exists, string Kind, string? Data)
{
    public string Display => Exists ? Kind + " " + Data : "not set";
}

public sealed class SnapshotEntry
{
    public string H { get; set; } = "HKCU";
    public string P { get; set; } = "";
    public string N { get; set; } = "";
    public bool Exists { get; set; }
    public string K { get; set; } = "";
    public string? D { get; set; }
}

public static class RegistryUtil
{
    /// <summary>The signed-in user's hive. The elevated child points this at HKEY_USERS\&lt;sid&gt;, because its own
    /// HKCU belongs to whichever account approved the UAC prompt.</summary>
    public static RegistryKey CurrentUser { get; set; } = Registry.CurrentUser;

    /// <summary>False when <see cref="CurrentUser"/> belongs to another account than this process, so
    /// per-user encryption (DPAPI) would produce data that account cannot read.</summary>
    public static bool CurrentUserIsCaller { get; set; } = true;

    public static RegistryKey Root(string hive) => hive.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? Registry.LocalMachine : CurrentUser;

    public static RegState Read(RegValue v) => Read(v.Hive, v.Path, v.Name);

    public static RegState Read(string hive, string path, string name)
    {
        try
        {
            using var key = Root(hive).OpenSubKey(path, false);
            if (key is null) return new RegState(false, "", null);
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value is null) return new RegState(false, "", null);
            var kind = key.GetValueKind(name);
            return kind switch
            {
                RegistryValueKind.DWord => new RegState(true, "DWord", Convert.ToInt32(value).ToString(CultureInfo.InvariantCulture)),
                RegistryValueKind.Binary => new RegState(true, "Binary", Convert.ToHexString((byte[])value).ToLowerInvariant()),
                RegistryValueKind.QWord => new RegState(true, "QWord", Convert.ToInt64(value).ToString(CultureInfo.InvariantCulture)),
                _ => new RegState(true, "String", Convert.ToString(value) ?? "")
            };
        }
        catch { return new RegState(false, "", null); }
    }

    public static void Write(RegValue v)
    {
        if (v.Kind == RegKind.Delete) { Delete(v.Hive, v.Path, v.Name); return; }
        using var key = Root(v.Hive).CreateSubKey(v.Path, true) ?? throw new InvalidOperationException("Could not open " + v.Hive + "\\" + v.Path);
        switch (v.Kind)
        {
            case RegKind.DWord: key.SetValue(v.Name, Convert.ToInt32(v.Data), RegistryValueKind.DWord); break;
            case RegKind.Binary: key.SetValue(v.Name, ParseHex(v.Data), RegistryValueKind.Binary); break;
            default: key.SetValue(v.Name, Convert.ToString(v.Data) ?? "", RegistryValueKind.String); break;
        }
    }

    public static void Delete(string hive, string path, string name)
    {
        using var key = Root(hive).OpenSubKey(path, true);
        if (key is null) return;
        try { key.DeleteValue(name, false); } catch { }
    }

    public static byte[] ParseHex(object? data)
    {
        var text = Convert.ToString(data) ?? "";
        text = text.Replace(" ", "").Replace("-", "");
        if (text.Length % 2 != 0) text = "0" + text;
        var bytes = new byte[text.Length / 2];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = byte.Parse(text.Substring(i * 2, 2), NumberStyles.HexNumber);
        return bytes;
    }

    public static string HexBytes(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    public static bool Matches(RegState state, RegValue wanted)
    {
        if (wanted.Kind == RegKind.Delete) return !state.Exists;
        if (!state.Exists) return false;
        var data = wanted.Kind == RegKind.Binary ? HexBytes(ParseHex(wanted.Data)) : Convert.ToString(wanted.Data) ?? "";
        return state.Kind == wanted.Kind.ToString() && string.Equals(state.Data, data, StringComparison.OrdinalIgnoreCase);
    }

    public static string Friendly(RegValue v)
    {
        var name = string.IsNullOrEmpty(v.Name) ? "(Default)" : v.Name;
        return v.Kind == RegKind.Delete ? name + " removed" : name + " = " + (v.Kind == RegKind.Binary ? "binary" : Convert.ToString(v.Data));
    }
}
