using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IconForge.App.Core;

public static class IcoConverter
{
    private static readonly int[] IconSizes = [16, 32, 48, 64, 128, 256];

    public static string ImportAsCachedIco(string sourcePath)
    {
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("找不到指定的图标或图片文件", sourcePath);

        string hashName = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}.ico";
        string outputPath = Path.Combine(IconForgePaths.IconsCacheDir, hashName);

        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (ext == ".ico")
        {
            File.Copy(sourcePath, outputPath, overwrite: true);
            return outputPath;
        }

        BitmapSource source = LoadBitmapUncached(sourcePath);
        SaveBitmapSourceAsIco(source, outputPath);
        return outputPath;
    }

    public static void SaveBitmapSourceAsIco(BitmapSource source, string outputIcoPath)
    {
        var frames = new List<(int Size, byte[] PngBytes)>();
        foreach (int size in IconSizes)
        {
            BitmapSource resized = RenderCenteredSquare(source, size);
            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(resized));
            encoder.Save(ms);
            frames.Add((size, ms.ToArray()));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputIcoPath)!);
        using var fs = new FileStream(outputIcoPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)1); // Type: 1 = ICO
        bw.Write((ushort)frames.Count);

        int offset = 6 + (frames.Count * 16);
        foreach (var (size, pngBytes) in frames)
        {
            bw.Write((byte)(size >= 256 ? 0 : size)); // Width (0 = 256)
            bw.Write((byte)(size >= 256 ? 0 : size)); // Height (0 = 256)
            bw.Write((byte)0); // Color count
            bw.Write((byte)0); // Reserved
            bw.Write((ushort)1); // Planes
            bw.Write((ushort)32); // BitCount
            bw.Write((uint)pngBytes.Length); // BytesInRes
            bw.Write((uint)offset); // ImageOffset
            offset += pngBytes.Length;
        }

        foreach (var (_, pngBytes) in frames)
        {
            bw.Write(pngBytes);
        }
    }

    public static BitmapSource LoadBitmapUncached(string imagePath)
    {
        using var fs = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapFrame best = decoder.Frames[0];
        foreach (var frame in decoder.Frames)
        {
            if (frame.PixelWidth > best.PixelWidth)
                best = frame;
        }
        best.Freeze();
        return best;
    }

    public static BitmapSource? TryLoadPreview(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            return LoadBitmapUncached(path);
        }
        catch
        {
            return null;
        }
    }

    public static BitmapSource? ExtractCurrentSystemIcon(string targetPath)
    {
        try
        {
            var shinfo = new SHFILEINFOW();
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            IntPtr res = SHGetFileInfoW(targetPath, 0, ref shinfo, (uint)Marshal.SizeOf<SHFILEINFOW>(), flags);
            if (res == IntPtr.Zero || shinfo.hIcon == IntPtr.Zero)
                return null;

            try
            {
                BitmapSource bmp = Imaging.CreateBitmapSourceFromHIcon(
                    shinfo.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                return bmp;
            }
            finally
            {
                DestroyIcon(shinfo.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource RenderCenteredSquare(BitmapSource source, int size)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);

        using (DrawingContext dc = visual.RenderOpen())
        {
            double sw = source.PixelWidth;
            double sh = source.PixelHeight;
            double scale = Math.Min(size / sw, size / sh);
            double w = sw * scale;
            double h = sh * scale;
            double x = (size - w) / 2.0;
            double y = (size - h) / 2.0;
            dc.DrawImage(source, new Rect(x, y, w, h));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFOW psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
