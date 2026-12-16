using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace FlipModel.Core;

public static class IconCache
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiLargeIcon = 0x0;

    public static string? PathFor(string exePath)
    {
        try
        {
            if (!File.Exists(exePath)) return null;
            var stamp = File.GetLastWriteTimeUtc(exePath).Ticks;
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(exePath.ToLowerInvariant() + "|" + stamp)))[..16];
            var dir = Path.Combine(Paths.DataDir, "icons");
            var file = Path.Combine(dir, hash + ".png");
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(dir);

            var info = new SHFILEINFO();
            var result = SHGetFileInfo(exePath, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), ShgfiIcon | ShgfiLargeIcon);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
            try
            {
                using var icon = Icon.FromHandle(info.hIcon);
                using var source = icon.ToBitmap();
                using var target = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
                using (var graphics = Graphics.FromImage(target))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(source, 0, 0, 32, 32);
                }
                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                target.Save(temp, ImageFormat.Png);
                File.Move(temp, file, true);
            }
            finally { DestroyIcon(info.hIcon); }
            return file;
        }
        catch { return null; }
    }

    /// <summary>Deletes cached icons no listed game uses, such as icons of updated or uninstalled games.</summary>
    public static void Prune(IEnumerable<string?> keep)
    {
        try
        {
            var used = keep.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(Path.Combine(Paths.DataDir, "icons")))
                if (!used.Contains(file)) { try { File.Delete(file); } catch { } }
        }
        catch { }
    }

    public static async Task<ImageSource?> LoadAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var image = new BitmapImage { DecodePixelWidth = 32 };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch { return null; }
    }
}
