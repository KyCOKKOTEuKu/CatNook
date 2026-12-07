using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CatNook.Core;

namespace CatNook.Views;

/// <summary>
/// Выбор цвета: спектр (оттенок × насыщенность), полоса яркости, превью,
/// HEX и готовые цвета. Изменения сразу передаются через <see cref="Changed"/> для живого превью.
/// </summary>
public partial class ColorPickerWindow : Window
{
    static readonly string[] PresetColors =
        { "#FFB86B", "#FF5A5F", "#FFD60A", "#34C759", "#30C5D2", "#4C8BF5", "#AF52DE", "#FFFFFF", "#8E8E93" };

    double _h, _s = 1, _v = 1;
    bool _updating, _dragSpectrum, _dragValue;

    public Color Result { get; private set; }
    public event Action<Color>? Changed;

    public ColorPickerWindow(Color initial, string title, string hint)
    {
        InitializeComponent();
        Title = title;
        PvHint.Text = hint + " Группы на рабочем столе тоже перекрашиваются сразу; «Отмена» вернёт прежний цвет.";
        PvTileIcon.Data = BuiltinIcons.Get("gamepad");
        PvI1.Data = BuiltinIcons.Get("gamepad");
        PvI2.Data = BuiltinIcons.Get("music");
        PvI3.Data = BuiltinIcons.Get("camera");
        PvI4.Data = BuiltinIcons.Get("video");
        PvI5.Data = BuiltinIcons.Get("code");
        PvI6.Data = BuiltinIcons.Get("archive");
        foreach (var hex in PresetColors)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new Button
            {
                Width = 22, Height = 22, Margin = new Thickness(2), Padding = new Thickness(0),
                ToolTip = ColorName(c), Background = new SolidColorBrush(c),
                Content = new Border { Background = new SolidColorBrush(c), CornerRadius = new CornerRadius(3), Width = 16, Height = 16 },
            };
            b.Click += (_, _) => SetColor(c);
            Presets.Children.Add(b);
        }
        Loaded += (_, _) => SetColor(initial);
    }

    // ---------------- взаимодействие ----------------

    void Spectrum_Down(object sender, MouseButtonEventArgs e)
    {
        _dragSpectrum = true;
        Spectrum.CaptureMouse();
        PickSpectrum(e.GetPosition(Spectrum));
    }

    void Spectrum_Move(object sender, MouseEventArgs e)
    {
        if (_dragSpectrum) PickSpectrum(e.GetPosition(Spectrum));
    }

    void Spectrum_Up(object sender, MouseButtonEventArgs e)
    {
        _dragSpectrum = false;
        Spectrum.ReleaseMouseCapture();
    }

    void PickSpectrum(Point p)
    {
        double x = Math.Clamp(p.X, 0, Spectrum.ActualWidth), y = Math.Clamp(p.Y, 0, Spectrum.ActualHeight);
        _h = x / Spectrum.ActualWidth * 360.0;
        if (_h >= 360) _h = 359.999;
        _s = 1 - y / Spectrum.ActualHeight;
        if (_v < 0.05) _v = 1; // если цвет был чёрным — сразу делаем его видимым
        Update(true);
    }

    void Value_Down(object sender, MouseButtonEventArgs e)
    {
        _dragValue = true;
        ValueBar.CaptureMouse();
        PickValue(e.GetPosition(ValueBar));
    }

    void Value_Move(object sender, MouseEventArgs e)
    {
        if (_dragValue) PickValue(e.GetPosition(ValueBar));
    }

    void Value_Up(object sender, MouseButtonEventArgs e)
    {
        _dragValue = false;
        ValueBar.ReleaseMouseCapture();
    }

    void PickValue(Point p)
    {
        _v = Math.Clamp(p.X / ValueBar.ActualWidth, 0, 1);
        Update(true);
    }

    void Hex_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        if (HexBox.Text.Trim().TrimStart('#').Length == 6 && ThemeManager.TryParse(HexBox.Text, out var c))
        {
            (_h, _s, _v) = RgbToHsv(c);
            Update(false);
        }
    }

    void SetColor(Color c)
    {
        (_h, _s, _v) = RgbToHsv(c);
        Update(true);
    }

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    // ---------------- отрисовка ----------------

    void Update(bool updateHex)
    {
        _updating = true;
        var c = HsvToRgb(_h, _s, _v);
        Result = c;

        Preview.Background = new SolidColorBrush(c);
        ValueEnd.Color = HsvToRgb(_h, _s, 1);

        double w = Spectrum.ActualWidth, h = Spectrum.ActualHeight;
        double mx = _h / 360.0 * w, my = (1 - _s) * h;
        Canvas.SetLeft(Marker, mx - Marker.Width / 2);
        Canvas.SetTop(Marker, my - Marker.Height / 2);

        NameText.Text = ColorName(c);
        NameTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tip = NameTip.DesiredSize;
        double tx = Math.Clamp(mx - tip.Width / 2, 2, w - tip.Width - 2);
        double ty = my - tip.Height - 14;
        if (ty < 2) ty = my + 14;
        Canvas.SetLeft(NameTip, tx);
        Canvas.SetTop(NameTip, ty);

        Canvas.SetLeft(ValueThumb, Math.Clamp(_v * ValueBar.ActualWidth - ValueThumb.Width / 2, 0, ValueBar.ActualWidth - ValueThumb.Width));

        if (updateHex) HexBox.Text = ThemeManager.ToHex(c);
        _updating = false;

        Changed?.Invoke(c);
    }

    // ---------------- цвет ----------------

    public static Color HsvToRgb(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = (h % 360) switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb(B(r + m), B(g + m), B(b + m));
        static byte B(double d) => (byte)Math.Round(Math.Clamp(d, 0, 1) * 255);
    }

    public static (double h, double s, double v) RgbToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    /// <summary>Примерное русское название цвета (для подсказки над маркером).</summary>
    public static string ColorName(Color c)
    {
        var (h, s, v) = RgbToHsv(c);
        if (v < 0.15) return "Чёрный";
        if (s < 0.12) return v > 0.9 ? "Белый" : v > 0.6 ? "Светло-серый" : v > 0.35 ? "Серый" : "Тёмно-серый";

        string name = h switch
        {
            < 15 => "Красный",
            < 40 => "Оранжевый",
            < 65 => "Жёлтый",
            < 90 => "Салатовый",
            < 150 => "Зелёный",
            < 175 => "Бирюзовый",
            < 200 => "Голубой",
            < 250 => "Синий",
            < 285 => "Фиолетовый",
            < 320 => "Пурпурный",
            < 345 => "Розовый",
            _ => "Красный",
        };
        if (v < 0.45) return "Тёмно-" + name.ToLowerInvariant();
        if (s < 0.4) return "Светло-" + name.ToLowerInvariant();
        return name;
    }
}
