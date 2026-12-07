using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CatNook.Native;

namespace CatNook.Core;

/// <summary>Системные значки и миниатюры файлов (как на рабочем столе), с кешем.</summary>
public static class ShellIcons
{
    static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static void Clear() => Cache.Clear();

    public static ImageSource? Get(string path, int px, long stamp)
    {
        var key = $"{path}|{px}|{stamp}";
        if (Cache.TryGetValue(key, out var c)) return c;
        if (Cache.Count > 4000) Cache.Clear();

        ImageSource? img = null;
        try { img = Load(path, px); } catch { img = null; }
        Cache[key] = img;
        return img;
    }

    static ImageSource? Load(string path, int px)
    {
        var iid = typeof(NativeMethods.IShellItemImageFactory).GUID;
        NativeMethods.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
        try
        {
            int hr = factory.GetImage(new NativeMethods.SIZE { cx = px, cy = px }, 0 /*RESIZETOFIT*/, out var hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            try { return FromHBitmap(hbm); }
            finally { NativeMethods.DeleteObject(hbm); }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>HBITMAP (32bpp, с альфой) → BitmapSource без потери прозрачности.</summary>
    static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        if (NativeMethods.GetObject(hbm, Marshal.SizeOf<NativeMethods.BITMAP>(), out var bm) == 0) return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0) return null;

        var bi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // top-down
            biPlanes = 1,
            biBitCount = 32,
        };
        var buf = new byte[w * h * 4];
        var hdc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        try
        {
            if (NativeMethods.GetDIBits(hdc, hbm, 0, (uint)h, buf, ref bi, 0) == 0) return null;
        }
        finally { NativeMethods.DeleteDC(hdc); }

        // Некоторые значки приходят без альфа-канала — делаем их непрозрачными.
        bool anyAlpha = false;
        for (int i = 3; i < buf.Length; i += 4) if (buf[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < buf.Length; i += 4) buf[i] = 255;

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, buf, w * 4);
        bmp.Freeze();
        return bmp;
    }
}
