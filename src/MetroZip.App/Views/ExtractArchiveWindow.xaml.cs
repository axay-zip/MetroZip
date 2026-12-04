using System.IO;
using System.Windows;
using MahApps.Metro.Controls;
using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using Microsoft.Win32;

namespace MetroZip.App.Views;

public partial class ExtractArchiveWindow : MetroWindow
{
    private readonly string _archivePath;
    private readonly List<string> _selectedPaths;
    private readonly bool _initializing = true;

    public ExtractOptions? ResultOptions { get; private set; }

    public ExtractArchiveWindow(
        string archivePath,
        List<string>? selectedPaths = null,
        string? initialPassword = null,
        bool zipBombGuardEnabled = true,
        ExtractPathMode defaultPathMode = ExtractPathMode.SmartRootStrip,
        OverwriteMode defaultOverwrite = OverwriteMode.OverwriteAll,
        bool openAfter = true)
    {
        InitializeComponent();
        _archivePath = archivePath;
        _selectedPaths = selectedPaths ?? [];

        ArchivePathLabel.Text = archivePath;
        DestinationTextBox.Text = SuggestSubfolderPath(archivePath);

        if (_selectedPaths.Count > 0)
        {
            SelectedScopeItem.Content = $"Selected items only ({_selectedPaths.Count})";
            ScopeCombo.SelectedIndex = 1;
        }
        else
        {
            SelectedScopeItem.IsEnabled = false;
            ScopeCombo.SelectedIndex = 0;
        }

        PathModeCombo.SelectedIndex = defaultPathMode switch
        {
            ExtractPathMode.SmartRootStrip => 0,
            ExtractPathMode.FullPaths => 1,
            ExtractPathMode.FlattenPaths => 2,
            _ => 0
        };

        OverwriteCombo.SelectedIndex = defaultOverwrite switch
        {
            OverwriteMode.OverwriteAll => 0,
            OverwriteMode.SkipExisting => 1,
            OverwriteMode.RenameExtracted => 2,
            OverwriteMode.RenameExisting => 3,
            _ => 0
        };

        if (!string.IsNullOrEmpty(initialPassword))
        {
            PasswordBox.Password = initialPassword;
        }

        ZipBombGuardCheck.IsChecked = zipBombGuardEnabled;
        OpenDestCheck.IsChecked = openAfter;

        _initializing = false;
        UpdatePreview();
    }

    private static string SuggestSubfolderPath(string archivePath)
    {
        string dir = Path.GetDirectoryName(archivePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string name = Path.GetFileNameWithoutExtension(archivePath);
        if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }
        return Path.Combine(dir, name);
    }

    private ExtractOptions BuildOptions()
    {
        return new ExtractOptions
        {
            ArchivePath = _archivePath,
            DestinationDirectory = DestinationTextBox.Text.Trim(),
            SelectedPaths = ScopeCombo.SelectedIndex == 1 ? _selectedPaths : [],
            PathMode = PathModeCombo.SelectedIndex switch
            {
                0 => ExtractPathMode.SmartRootStrip,
                1 => ExtractPathMode.FullPaths,
                2 => ExtractPathMode.FlattenPaths,
                _ => ExtractPathMode.SmartRootStrip
            },
            OverwriteMode = OverwriteCombo.SelectedIndex switch
            {
                0 => OverwriteMode.OverwriteAll,
                1 => OverwriteMode.SkipExisting,
                2 => OverwriteMode.RenameExtracted,
                3 => OverwriteMode.RenameExisting,
                _ => OverwriteMode.OverwriteAll
            },
            Password = PasswordBox.Password,
            BypassZipBombGuard = ZipBombGuardCheck.IsChecked != true,
            OpenDestinationAfterExtract = OpenDestCheck.IsChecked == true,
            DeleteArchiveAfterExtract = DeleteArchiveCheck.IsChecked == true,
            ExtraCliArguments = ExtraCliTextBox.Text.Trim()
        };
    }

    private void UpdatePreview()
    {
        if (_initializing || CommandPreviewBox is null) return;
        var opts = BuildOptions();
        CommandPreviewBox.Text = "7z " + SevenZipCliBuilder.BuildExtractArguments(opts, opts.DestinationDirectory, maskPassword: true);
    }

    private void OptionChanged(object sender, EventArgs e) => UpdatePreview();

    private void BrowseDest_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Choose extraction destination folder",
            InitialDirectory = Directory.Exists(DestinationTextBox.Text) ? DestinationTextBox.Text : Path.GetDirectoryName(_archivePath)
        };
        if (dlg.ShowDialog() == true)
        {
            DestinationTextBox.Text = dlg.FolderName;
            UpdatePreview();
        }
    }

    private void PresetSubfolder_Click(object sender, RoutedEventArgs e) => DestinationTextBox.Text = SuggestSubfolderPath(_archivePath);
    private void PresetHere_Click(object sender, RoutedEventArgs e) => DestinationTextBox.Text = Path.GetDirectoryName(_archivePath) ?? string.Empty;
    private void PresetDesktop_Click(object sender, RoutedEventArgs e) => DestinationTextBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private void PresetDownloads_Click(object sender, RoutedEventArgs e) => DestinationTextBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private void Extract_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DestinationTextBox.Text))
        {
            MessageBox.Show(this, "Please specify a destination folder.", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ResultOptions = BuildOptions();
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
