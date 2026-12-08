using System.Runtime.InteropServices;
using EchoPanel.Core.Pc;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>An app as Start lists it: its name, and the shortcut target that opens it (<see cref="PcApps"/>).</summary>
public sealed record PcApp(string Name, string Target);

/// <summary>
/// Apps' own icons, as pictures a tile or page can use: from the apps Start lists, or from any
/// program, shortcut or picture file; and the list of those apps, which shortcuts can open. Windows draws them, through the same shell call Explorer uses,
/// so a shortcut gives its app's icon without the shortcut arrow.
/// </summary>
public static class AppIcons
{
    /// <summary>The size pictures are kept at: plenty for the Show's biggest icon, and small to send.</summary>
    public const int PictureSize = 128;

    /// <summary>
    /// The apps Windows lists in Start, Store apps among them, by name: the shell's Applications folder,
    /// which is what Start itself shows. Uninstallers, help and web links, which are listed there too,
    /// are left out.
    /// </summary>
    public static IReadOnlyList<PcApp> Apps()
    {
        string[] skip = ["uninstall", "readme", "read me", "help", "website", "release notes", "documentation", "license"];
        return Sta.Run(ListApps, TimeSpan.FromSeconds(20)) is not { } apps ? [] : apps
            .Where(app => !skip.Any(word => app.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static List<PcApp> ListApps()
    {
        var apps = new List<PcApp>();
        IShellItem? folder = null;
        IEnumShellItems? items = null;
        try
        {
            if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, typeof(IShellItem).GUID, out folder) != 0 || folder is null) return apps;
            var enumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");   // BHID_EnumItems
            var enumerator = typeof(IEnumShellItems).GUID;
            if (folder.BindToHandler(IntPtr.Zero, ref enumItems, ref enumerator, out var found) != 0 || found is null) return apps;
            items = (IEnumShellItems)found;
            while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
            {
                try
                {
                    var name = Name(item, NormalDisplay);
                    var id = Name(item, ParentRelativeParsing);
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id)) apps.Add(new PcApp(name, PcApps.TargetOf(id)));
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
        }
        finally
        {
            if (items is not null) Marshal.ReleaseComObject(items);
            if (folder is not null) Marshal.ReleaseComObject(folder);
        }
        return apps;

        static string? Name(IShellItem item, uint how)
        {
            if (item.GetDisplayName(how, out var text) != 0 || text == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(text); }
            finally { Marshal.FreeCoTaskMem(text); }
        }
    }

    const uint NormalDisplay = 0, ParentRelativeParsing = 0x80018001;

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
        static (int, int, byte[])? image(string path) => Sta.Run(() => Draw(path), TimeSpan.FromSeconds(10));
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

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint how, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem? item, out uint fetched);
        [PreserveSig] int Skip(uint count);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems copy);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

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
