using System.Runtime.InteropServices;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>An app in the Start menu: its name and the shortcut that starts it.</summary>
public sealed record StartMenuApp(string Name, string Path);

/// <summary>
/// Apps' own icons, as pictures a tile or page can use: from the Start menu's shortcuts, or from any
/// program, shortcut or picture file. Windows draws them, through the same shell call Explorer uses,
/// so a shortcut gives its app's icon without the shortcut arrow.
/// </summary>
public static class AppIcons
{
    /// <summary>The size pictures are kept at: plenty for the Show's biggest icon, and small to send.</summary>
    public const int PictureSize = 128;

    /// <summary>
    /// The Start menu's apps, everyone's and this user's, by name; uninstallers, help and web links,
    /// which are shortcuts there too, are left out.
    /// </summary>
    public static IReadOnlyList<StartMenuApp> StartMenu()
    {
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        ];
        string[] skip = ["uninstall", "readme", "read me", "help", "website", "release notes", "documentation", "license"];
        return roots.Where(Directory.Exists)
            .SelectMany(root =>
            {
                try { return Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
            })
            .Select(path => new StartMenuApp(System.IO.Path.GetFileNameWithoutExtension(path), path))
            .Where(app => !skip.Any(word => app.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The file's icon as a <see cref="PictureSize"/> PNG with its transparency: a program's or
    /// shortcut's icon, or a picture file itself shrunk to fit. Null when Windows can't draw it.
    /// </summary>
    public static async Task<byte[]?> PictureOf(string path)
    {
        var picture = image(path);
        if (picture is null) return null;
        var (width, height, pixels) = picture.Value;

        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, 96, 96, pixels);
        if (width > PictureSize || height > PictureSize)
        {
            var scale = Math.Min((double)PictureSize / width, (double)PictureSize / height);
            encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, Math.Round(width * scale));
            encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, Math.Round(height * scale));
            encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        await encoder.FlushAsync();

        var bytes = new byte[stream.Size];
        stream.Seek(0);
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);
        return bytes;

        // Shell extensions may expect a single-threaded apartment, so the drawing is done on one.
        static (int, int, byte[])? image(string path)
        {
            (int, int, byte[])? result = null;
            var thread = new Thread(() => result = Draw(path)) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join(TimeSpan.FromSeconds(10));
            return result;
        }
    }

    static readonly string[] PictureFiles = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico"];

    /// <summary>The file drawn by Windows at <see cref="PictureSize"/>, as top-down premultiplied BGRA pixels.</summary>
    static (int Width, int Height, byte[] Pixels)? Draw(string path)
    {
        IShellItemImageFactory? factory = null;
        var bitmap = IntPtr.Zero;
        try
        {
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out factory) != 0 || factory is null) return null;
            // A program or shortcut: its icon. A picture: the picture itself.
            var picture = PictureFiles.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());
            var flags = picture ? BiggerSizeOk : BiggerSizeOk | IconOnly;
            if (factory.GetImage(new Size { Width = PictureSize, Height = PictureSize }, flags, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;

            if (GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out var info) == 0) return null;
            int width = info.Width, height = Math.Abs(info.Height);
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, // negative: top-down
                Planes = 1, BitCount = 32,
            };
            var pixels = new byte[width * height * 4];
            var screen = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(screen, bitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
            // A bitmap with no transparency at all comes back with every alpha at zero: make it opaque.
            if (!HasAlpha(pixels))
                for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return (width, height, pixels);
        }
        catch (Exception e) when (e is COMException or ArgumentException or IOException)
        {
            return null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (factory is not null) Marshal.ReleaseComObject(factory);
        }
    }

    static bool HasAlpha(byte[] pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 0) return true;
        return false;
    }

    const int BiggerSizeOk = 0x1, IconOnly = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    struct Size { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    struct Bitmap
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);

    [DllImport("gdi32.dll")]
    static extern int GetObject(IntPtr handle, int size, out Bitmap bitmap);

    [DllImport("gdi32.dll")]
    static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);
}
