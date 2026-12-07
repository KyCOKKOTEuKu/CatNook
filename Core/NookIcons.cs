using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CatNook.Native;
using IOPath = System.IO.Path;
using ShapePath = System.Windows.Shapes.Path;

namespace CatNook.Core;

/// <summary>Значки самих групп: встроенные векторные или свои файлы.</summary>
public static class NookIcons
{
    public const string BuiltinPrefix = "builtin:";
    public const string FilePrefix = "file:";

    static readonly Dictionary<string, BitmapSource?> Images = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Создаёт визуал значка. Свой файл можно перекрасить в цвет темы (подходит для
    /// одноцветных PNG, например с iconsdb). Если рядом лежат варианты
    /// <c>имя.dark.png</c> / <c>имя.light.png</c>, берётся вариант под текущую тему.
    /// </summary>
    public static FrameworkElement Create(string spec, bool recolor)
    {
        if (spec.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var img = LoadImage(ResolveThemeVariant(spec[FilePrefix.Length..]));
            if (img != null)
            {
                if (recolor)
                {
                    var rect = new Rectangle { OpacityMask = new ImageBrush(img) { Stretch = Stretch.Uniform } };
                    rect.SetResourceReference(Shape.FillProperty, "IconFg");
                    return rect;
                }
                var image = new System.Windows.Controls.Image { Source = img, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                return image;
            }
            spec = BuiltinPrefix + "folder";
        }

        var key = spec.StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase) ? spec[BuiltinPrefix.Length..] : spec;
        var path = new ShapePath { Data = BuiltinIcons.Get(key), Stretch = Stretch.Uniform };
        path.SetResourceReference(Shape.FillProperty, "IconFg");
        return path;
    }

    public static string ResolveThemeVariant(string path)
    {
        try
        {
            var dir = IOPath.GetDirectoryName(path) ?? "";
            var ext = IOPath.GetExtension(path);
            var name = IOPath.GetFileNameWithoutExtension(path);
            if (name.EndsWith(".dark", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
            else if (name.EndsWith(".light", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
            var candidate = IOPath.Combine(dir, name + (ThemeManager.IsDark ? ".dark" : ".light") + ext);
            if (File.Exists(candidate)) return candidate;
        }
        catch { }
        return path;
    }

    public static BitmapSource? LoadImage(string path)
    {
        if (Images.TryGetValue(path, out var cached)) return cached;
        BitmapSource? result = null;
        try
        {
            if (File.Exists(path))
            {
                using var fs = File.OpenRead(path);
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame? best = null;
                foreach (var f in dec.Frames)
                    if (best == null || f.PixelWidth > best.PixelWidth) best = f;
                if (best != null)
                {
                    best.Freeze();
                    result = best;
                }
            }
        }
        catch { result = null; }
        Images[path] = result;
        return result;
    }

    /// <summary>Значок приложения (кот на оранжевом фоне) — для трея.</summary>
    public static IntPtr CreateAppHIcon(int size)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var accent = new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x6B));
            dc.DrawRoundedRectangle(accent, null, new Rect(0, 0, size, size), size * 0.22, size * 0.22);
            double pad = size * 0.14, k = (size - 2 * pad) / 24.0;
            dc.PushTransform(new TranslateTransform(pad, pad));
            dc.PushTransform(new ScaleTransform(k, k));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x26, 0x22, 0x1E)), null, BuiltinIcons.Get("cat"));
            dc.Pop(); dc.Pop();
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var straight = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[size * size * 4];
        straight.CopyPixels(pixels, size * 4, 0);

        var bi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
        };
        var hbmColor = NativeMethods.CreateDIBSection(IntPtr.Zero, ref bi, 0, out var bits, IntPtr.Zero, 0);
        Marshal.Copy(pixels, 0, bits, pixels.Length);
        var hbmMask = NativeMethods.CreateBitmap(size, size, 1, 1, IntPtr.Zero);
        var ii = new NativeMethods.ICONINFO { fIcon = true, hbmColor = hbmColor, hbmMask = hbmMask };
        var hIcon = NativeMethods.CreateIconIndirect(ref ii);
        NativeMethods.DeleteObject(hbmColor);
        NativeMethods.DeleteObject(hbmMask);
        return hIcon;
    }

    /// <summary>Значок приложения как картинка нужного размера (для .ico).</summary>
    public static BitmapSource RenderAppIcon(int size)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var accent = new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x6B));
            dc.DrawRoundedRectangle(accent, null, new Rect(0, 0, size, size), size * 0.22, size * 0.22);
            double pad = size * 0.14, k = (size - 2 * pad) / 24.0;
            dc.PushTransform(new TranslateTransform(pad, pad));
            dc.PushTransform(new ScaleTransform(k, k));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x26, 0x22, 0x1E)), null, BuiltinIcons.Get("cat"));
            dc.Pop(); dc.Pop();
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Собирает многоразмерный .ico (кадры в PNG — так умеет Windows Vista+).</summary>
    public static void WriteIco(string path, params int[] sizes)
    {
        var frames = new List<byte[]>();
        foreach (var s in sizes)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(RenderAppIcon(s)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            frames.Add(ms.ToArray());
        }

        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
            w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(frames[i].Length); w.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var f in frames) w.Write(f);
    }
}
