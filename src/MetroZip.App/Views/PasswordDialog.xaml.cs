using System.Windows;
using MahApps.Metro.Controls;

namespace MetroZip.App.Views;

public partial class PasswordDialog : MetroWindow
{
    public string Password { get; private set; } = string.Empty;

    public PasswordDialog(string archiveName)
    {
        InitializeComponent();
        PromptText.Text = $"\"{archiveName}\" requires a password:";
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void ShowPasswordCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (ShowPasswordCheck.IsChecked == true)
        {
            PlainPasswordInput.Text = PasswordInput.Password;
            PasswordInput.Visibility = Visibility.Collapsed;
            PlainPasswordInput.Visibility = Visibility.Visible;
            PlainPasswordInput.Focus();
        }
        else
        {
            PasswordInput.Password = PlainPasswordInput.Text;
            PlainPasswordInput.Visibility = Visibility.Collapsed;
            PasswordInput.Visibility = Visibility.Visible;
            PasswordInput.Focus();
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Password = ShowPasswordCheck.IsChecked == true ? PlainPasswordInput.Text : PasswordInput.Password;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
