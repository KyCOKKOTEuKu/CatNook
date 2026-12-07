using System.Windows;

namespace CatNook.Views;

public partial class InputDialog : Window
{
    InputDialog() => InitializeComponent();

    public static string? Ask(string title, string prompt, string initial)
    {
        var dlg = new InputDialog { Title = title };
        dlg.Prompt.Text = prompt;
        dlg.Input.Text = initial;
        dlg.Loaded += (_, _) => { dlg.Input.Focus(); dlg.Input.SelectAll(); };
        return dlg.ShowDialog() == true ? dlg.Input.Text : null;
    }

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
