using System;
using System.IO;
using System.Windows;
using CatNook.Core;
using Microsoft.Win32;

namespace CatNook.Views;

/// <summary>Первый запуск: пользователь сам выбирает папку хранения групп.</summary>
public partial class WelcomeWindow : Window
{
    readonly App _app;

    public WelcomeWindow(App app)
    {
        _app = app;
        InitializeComponent();
        Logo.Data = BuiltinIcons.Get("cat");
        PathBox.Text = app.Settings.NooksRoot;
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var current = PathBox.Text.Trim();
        var dlg = new OpenFolderDialog
        {
            Title = "Где хранить файлы и ярлыки групп",
            InitialDirectory = Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (dlg.ShowDialog(this) != true) return;
        // Если выбрана «голая» папка (например, D:\), кладём группы в подпапку CatNook.
        var chosen = dlg.FolderName;
        PathBox.Text = Path.GetPathRoot(chosen) == chosen ? Path.Combine(chosen, "CatNook") : chosen;
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        var path = PathBox.Text.Trim().Trim('"');
        if (path.Length == 0 || !Path.IsPathFullyQualified(path))
        {
            ShowError("Укажите полный путь к папке, например C:\\Users\\Имя\\CatNook.");
            return;
        }
        if (!_app.ChangeStorageRoot(path, this))
        {
            ShowError("Не получилось использовать эту папку. Выберите другую.");
            return;
        }
        DialogResult = true;
    }

    void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
