using System.IO;
using System.Reflection;
using System.Text;

namespace FlipModel.Core;

public static class Res
{
    private static readonly Assembly Asm = typeof(Res).Assembly;
    private static readonly string[] Names = Asm.GetManifestResourceNames();

    private static string? Find(string relative)
    {
        var slash = relative.Replace('/', '\\');
        var dotted = relative.Replace('/', '.');
        foreach (var name in Names)
        {
            if (name.Equals("FlipModel.Resources." + slash, StringComparison.OrdinalIgnoreCase)) return name;
            if (name.EndsWith(slash, StringComparison.OrdinalIgnoreCase)) return name;
            if (name.EndsWith(dotted, StringComparison.OrdinalIgnoreCase)) return name;
        }
        return null;
    }

    public static Stream? Open(string relative)
    {
        var name = Find(relative);
        return name is null ? null : Asm.GetManifestResourceStream(name);
    }

    public static byte[] LoadBytes(string relative)
    {
        using var stream = Open(relative) ?? throw new FileNotFoundException("Missing embedded resource: " + relative);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    public static string LoadText(string relative)
    {
        using var stream = Open(relative) ?? throw new FileNotFoundException("Missing embedded resource: " + relative);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    public static bool Exists(string relative) => Find(relative) is not null;

    public static string[] List(string prefix)
    {
        var normalized = prefix.Replace('/', '\\');
        return Names.Where(n => n.Contains(normalized, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
