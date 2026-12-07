using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CatNook.Core;

/// <summary>Цвета тёмной/светлой темы — кладутся в ресурсы приложения (DynamicResource).</summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; } = true;
    public static event Action? Changed;

    public static readonly Color DefaultAccent = Color.FromRgb(0xFF, 0xB8, 0x6B);

    public static void Apply(AppSettings s)
    {
        var mode = s.Theme;
        IsDark = mode switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => SystemPrefersDark(),
        };

        var r = Application.Current.Resources;
        if (IsDark)
        {
            Set(r, "PanelBg", "#E61E1F24");
            Set(r, "PanelBorder", "#38FFFFFF");
            Set(r, "Fg", "#F3F3F3");
            Set(r, "SubFg", "#A0FFFFFF");
            Set(r, "Hover", "#26FFFFFF");
            Set(r, "IconFg", "#FFFFFF");
            Set(r, "TileBg", "#C81E1F24");
            Set(r, "TileHoverBg", "#E62C2D33");
            Set(r, "LabelBg", "#99000000");
        }
        else
        {
            Set(r, "PanelBg", "#EEF7F7F9");
            Set(r, "PanelBorder", "#26000000");
            Set(r, "Fg", "#1B1B1B");
            Set(r, "SubFg", "#99000000");
            Set(r, "Hover", "#16000000");
            Set(r, "IconFg", "#111111");
            Set(r, "TileBg", "#DDFFFFFF");
            Set(r, "TileHoverBg", "#F5FFFFFF");
            Set(r, "LabelBg", "#B3FFFFFF");
        }
        Set(r, "Accent", "#FFB86B");

        // Прозрачность фона группы и значка на рабочем столе.
        var panelBase = IsDark ? Color.FromRgb(0x1E, 0x1F, 0x24) : Color.FromRgb(0xF7, 0xF7, 0xF9);
        var tileBase = IsDark ? Color.FromRgb(0x2A, 0x2B, 0x31) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        Set(r, "PanelBg", WithAlpha(panelBase, A(s.PanelOpacity)));
        Set(r, "TileBg", WithAlpha(tileBase, A(s.TileOpacity)));
        Set(r, "TileHoverBg", WithAlpha(tileBase, A(Math.Min(1, s.TileOpacity + 0.3))));

        // Пользовательские цвета (пусто — по умолчанию).
        var defaultBorder = (SolidColorBrush)r["PanelBorder"];
        if (TryParse(s.FrameColor, out var frame)) Set(r, "PanelBorder", WithAlpha(frame, 0xCC));
        if (TryParse(s.TileFrameColor, out var tileFrame)) Set(r, "TileBorder", WithAlpha(tileFrame, 0xCC));
        else r["TileBorder"] = defaultBorder;
        Set(r, "TileOpenBorder", TryParse(s.TileOpenColor, out var tileOpen) ? tileOpen : DefaultAccent);

        var sel = TryParse(s.SelectedColor, out var sc) ? sc : DefaultAccent;
        Set(r, "Selected", WithAlpha(sel, (byte)(IsDark ? 0x38 : 0x40)));
        Set(r, "SelectedBorder", WithAlpha(sel, 0xB3));

        var band = TryParse(s.BandColor, out var bc) ? bc : DefaultAccent;
        Set(r, "BandFill", WithAlpha(band, 0x26));
        Set(r, "BandStroke", WithAlpha(band, 0xE6));

        Changed?.Invoke();
    }

    static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    static byte A(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);

    public static bool TryParse(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try
        {
            var t = hex.Trim();
            if (!t.StartsWith('#')) t = "#" + t;
            color = (Color)ColorConverter.ConvertFromString(t);
            color.A = 255;
            return true;
        }
        catch { return false; }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    static void Set(ResourceDictionary r, string key, Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        r[key] = b;
    }

    static void Set(ResourceDictionary r, string key, string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        r[key] = b;
    }

    public static bool SystemPrefersDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }
}
