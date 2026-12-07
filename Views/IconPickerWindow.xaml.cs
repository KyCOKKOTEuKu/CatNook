using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CatNook.Core;
using Microsoft.Win32;

namespace CatNook.Views;

public partial class IconPickerWindow : Window
{
    static readonly string[] ImageExts = { ".png", ".ico", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

    public string? ResultSpec { get; private set; }
    public bool ResultRecolor { get; private set; }

    public IconPickerWindow(string currentSpec, bool recolor)
    {
        InitializeComponent();
        RecolorBox.IsChecked = recolor;

        foreach (var e in BuiltinIcons.All)
            BuiltinPanel.Children.Add(MakeButton(NookIcons.BuiltinPrefix + e.Key, e.Title, recolorPreview: true,
                selected: string.Equals(currentSpec, NookIcons.BuiltinPrefix + e.Key, StringComparison.OrdinalIgnoreCase)));

        Directory.CreateDirectory(SettingsStore.CustomIconsDir);
        var custom = Directory.EnumerateFiles(SettingsStore.CustomIconsDir)
            .Where(f => ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !Path.GetFileNameWithoutExtension(f).EndsWith(".light", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var f in custom)
            CustomPanel.Children.Add(MakeButton(NookIcons.FilePrefix + f, Path.GetFileNameWithoutExtension(f), recolorPreview: false,
                selected: string.Equals(currentSpec, NookIcons.FilePrefix + f, StringComparison.OrdinalIgnoreCase)));
        if (custom.Count == 0)
        {
            CustomPanel.Children.Add(new TextBlock
            {
                Text = "Пока пусто. Нажмите «Свой файл…» или положите картинки в папку\n" + SettingsStore.CustomIconsDir,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 0, 0),
            });
        }
    }

    Button MakeButton(string spec, string title, bool recolorPreview, bool selected)
    {
        var visual = NookIcons.Create(spec, recolorPreview);
        visual.Width = visual.Height = 28;
        var btn = new Button
        {
            Width = 64,
            Height = 64,
            Margin = new Thickness(3),
            ToolTip = title,
            Content = visual,
            BorderThickness = new Thickness(selected ? 2 : 1),
        };
        if (selected) btn.SetResourceReference(BorderBrushProperty, "Accent");
        btn.Click += (_, _) => Pick(spec);
        return btn;
    }

    void Pick(string spec)
    {
        ResultSpec = spec;
        ResultRecolor = RecolorBox.IsChecked == true;
        DialogResult = true;
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выберите картинку для значка",
            Filter = "Изображения|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|Все файлы|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        if (NookIcons.LoadImage(dlg.FileName) == null)
        {
            MessageBox.Show(this, "Не получилось прочитать картинку. Поддерживаются PNG, ICO, JPG, BMP, GIF, TIFF.", "CatNook");
            return;
        }
        // Копируем к себе, чтобы значок не пропал, если исходный файл удалят.
        Directory.CreateDirectory(SettingsStore.CustomIconsDir);
        var target = FileOps.UniquePath(SettingsStore.CustomIconsDir, Path.GetFileName(dlg.FileName));
        File.Copy(dlg.FileName, target);
        Pick(NookIcons.FilePrefix + target);
    }
}
