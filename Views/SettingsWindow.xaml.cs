using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CatNook.Core;

namespace CatNook.Views;

/// <summary>Настройки применяются сразу, без кнопки «Сохранить».</summary>
public partial class SettingsWindow : Window
{
    readonly App _app;
    bool _loading = true;

    public SettingsWindow(App app)
    {
        _app = app;
        InitializeComponent();

        var s = app.Settings;
        ThemeBox.SelectedIndex = (int)s.Theme;
        AnimBox.SelectedIndex = (int)s.Animation;
        StageBox.SelectedIndex = (int)s.FirstStage;
        UpdateStorageText();
        UpdateSwatches();
        SpeedSlider.Value = s.AnimationMs;
        SizeBox.SelectedIndex = s.IconSize switch { <= 32 => 0, <= 40 => 1, <= 48 => 2, _ => 3 };
        TileAlphaSlider.Value = Math.Round((1 - s.TileOpacity) * 100);
        PanelAlphaSlider.Value = Math.Round((1 - s.PanelOpacity) * 100);
        LabelAlphaSlider.Value = Math.Round((1 - s.LabelIdleOpacity) * 100);
        ColsSlider.Value = s.Columns;
        SnapBox.IsChecked = s.SnapToGrid;
        GapXSlider.Value = s.GridGapX;
        GapYSlider.Value = s.GridGapY;
        RowsSlider.Value = s.Rows;
        AutoCloseBox.IsChecked = s.AutoClose;
        DelaySlider.Value = s.AutoCloseSeconds;
        SingleClickBox.IsChecked = s.SingleClickOpen;
        AutostartBox.IsChecked = s.StartWithWindows;
        ShellNewBox.IsChecked = s.ShellNewMenu;

        _loading = false;
    }

    void Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _app.Settings;
        int oldIcon = s.IconSize;

        s.Theme = (AppTheme)Math.Max(0, ThemeBox.SelectedIndex);
        s.Animation = (OpenAnimation)Math.Max(0, AnimBox.SelectedIndex);
        s.FirstStage = (FirstStage)Math.Max(0, StageBox.SelectedIndex);
        s.AnimationMs = (int)SpeedSlider.Value;
        if (SizeBox.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var px)) s.IconSize = px;
        s.TileOpacity = 1 - TileAlphaSlider.Value / 100.0;
        s.PanelOpacity = 1 - PanelAlphaSlider.Value / 100.0;
        s.LabelIdleOpacity = 1 - LabelAlphaSlider.Value / 100.0;
        s.Columns = (int)ColsSlider.Value;
        s.SnapToGrid = SnapBox.IsChecked == true;
        s.GridGapX = (int)GapXSlider.Value;
        s.GridGapY = (int)GapYSlider.Value;
        s.Rows = (int)RowsSlider.Value;
        s.AutoClose = AutoCloseBox.IsChecked == true;
        s.AutoCloseSeconds = DelaySlider.Value;
        s.SingleClickOpen = SingleClickBox.IsChecked == true;
        s.StartWithWindows = AutostartBox.IsChecked == true;
        s.ShellNewMenu = ShellNewBox.IsChecked == true;
        s.Normalize();

        _app.ApplySettings(oldIcon != s.IconSize);
    }

    // ------------------------------------------------------------------ цвета

    string GetColor(string key) => key switch
    {
        "Frame" => _app.Settings.FrameColor,
        "TileFrame" => _app.Settings.TileFrameColor,
        "TileOpen" => _app.Settings.TileOpenColor,
        "Band" => _app.Settings.BandColor,
        _ => _app.Settings.SelectedColor,
    };

    void SetColor(string key, string hex)
    {
        switch (key)
        {
            case "Frame": _app.Settings.FrameColor = hex; break;
            case "TileFrame": _app.Settings.TileFrameColor = hex; break;
            case "TileOpen": _app.Settings.TileOpenColor = hex; break;
            case "Band": _app.Settings.BandColor = hex; break;
            default: _app.Settings.SelectedColor = hex; break;
        }
    }

    /// <summary>Цвет, который сейчас реально используется (свой или по умолчанию).</summary>
    Color EffectiveColor(string key)
    {
        if (ThemeManager.TryParse(GetColor(key), out var c)) return c;
        var res = key switch { "Frame" => "PanelBorder", "TileFrame" => "TileBorder", _ => null };
        if (res != null && Application.Current.Resources[res] is SolidColorBrush b)
            return Color.FromRgb(b.Color.R, b.Color.G, b.Color.B);
        return ThemeManager.DefaultAccent;
    }

    void UpdateSwatches()
    {
        FrameSwatch.Content = Swatch("Frame");
        TileFrameSwatch.Content = Swatch("TileFrame");
        TileOpenSwatch.Content = Swatch("TileOpen");
        BandSwatch.Content = Swatch("Band");
        SelectedSwatch.Content = Swatch("Selected");
    }

    object Swatch(string key)
    {
        bool custom = !string.IsNullOrWhiteSpace(GetColor(key));
        var c = EffectiveColor(key);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Width = 36, Height = 16, CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(c),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)),
            BorderThickness = new Thickness(1),
        });
        panel.Children.Add(new TextBlock
        {
            Text = custom ? ThemeManager.ToHex(c) : "по умолчанию",
            Margin = new Thickness(8, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        return panel;
    }

    void PickColor_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string key) return;
        var old = GetColor(key);
        var (title, hint) = key switch
        {
            "Frame" => ("Цвет рамки открытого списка", "Рамка вокруг раскрытого списка файлов."),
            "TileFrame" => ("Цвет рамки значка", "Рамка значка группы на рабочем столе, пока группа закрыта."),
            "TileOpen" => ("Цвет рамки открытого значка", "Рамка значка, пока группа открыта."),
            "Band" => ("Цвет рамки выделения", "Рамка, которой выделяют несколько файлов мышью."),
            _ => ("Цвет выделенных файлов", "Подсветка выделенных файлов в группе."),
        };

        var picker = new ColorPickerWindow(EffectiveColor(key), title, hint) { Owner = this };
        // Живой предпросмотр: и в окне выбора, и на настоящих группах.
        picker.Changed += c =>
        {
            SetColor(key, ThemeManager.ToHex(c));
            _app.ApplyTheme();
        };

        if (picker.ShowDialog() == true) SetColor(key, ThemeManager.ToHex(picker.Result));
        else SetColor(key, old);

        _app.ApplyTheme();
        _app.Save();
        UpdateSwatches();
    }

    void ResetColor_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string key) return;
        SetColor(key, "");
        _app.ApplyTheme();
        _app.Save();
        UpdateSwatches();
    }

    // ------------------------------------------------------------------ папки

    void OpenIcons_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsStore.CustomIconsDir);
        Process.Start("explorer.exe", $"\"{SettingsStore.CustomIconsDir}\"");
    }

    void OpenNooks_Click(object sender, RoutedEventArgs e) => _app.OpenNooksFolder();

    void UpdateStorageText()
    {
        StorageText.Text = _app.Settings.NooksRoot;
        ResetStorageButton.IsEnabled = !string.IsNullOrWhiteSpace(_app.Settings.StorageRoot);
        KnownRootsList.ItemsSource = null;
        KnownRootsList.ItemsSource = _app.Settings.KnownRoots;
    }

    void Rescan_Click(object sender, RoutedEventArgs e)
    {
        _app.RescanGroups(this, null);
        UpdateStorageText();
    }

    void ScanFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Папка, в которой лежат папки групп" };
        if (dlg.ShowDialog(this) != true) return;
        _app.RescanGroups(this, dlg.FolderName);
        UpdateStorageText();
    }

    void ChangeStorage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Где хранить файлы и ярлыки групп",
            InitialDirectory = Directory.Exists(_app.Settings.NooksRoot) ? _app.Settings.NooksRoot : "",
        };
        if (dlg.ShowDialog(this) != true) return;
        _app.ChangeStorageRoot(dlg.FolderName, this);
        UpdateStorageText();
    }

    void ResetStorage_Click(object sender, RoutedEventArgs e)
    {
        _app.ChangeStorageRoot(SettingsStore.DefaultNooksRoot, this);
        UpdateStorageText();
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
