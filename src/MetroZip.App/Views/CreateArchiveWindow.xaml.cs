using System.IO;
using System.Windows;
using System.Windows.Controls;
using MahApps.Metro.Controls;
using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using Microsoft.Win32;

namespace MetroZip.App.Views;

public partial class CreateArchiveWindow : MetroWindow
{
    private bool _initializing = true;
    public CreateArchiveOptions? ResultOptions { get; private set; }

    public CreateArchiveWindow(IEnumerable<string>? initialInputs = null, string defaultFormat = "7z", int defaultLevel = 5)
    {
        InitializeComponent();

        FormatCombo.ItemsSource = ArchiveFormatCatalog.CreateFormats;
        LevelCombo.ItemsSource = ArchiveFormatCatalog.CompressionLevels.Select(l => l.Label).ToList();
        SolidCombo.ItemsSource = ArchiveFormatCatalog.SolidBlockSizes;
        VolumeCombo.ItemsSource = ArchiveFormatCatalog.VolumePresets;

        ThreadsSlider.Maximum = Math.Max(1, Environment.ProcessorCount);
        ThreadsSlider.Value = Environment.ProcessorCount;
        ThreadsLabel.Text = Environment.ProcessorCount.ToString();

        var selectedFormat = ArchiveFormatCatalog.GetCreateFormat(defaultFormat);
        FormatCombo.SelectedItem = selectedFormat;

        int levelIdx = ArchiveFormatCatalog.CompressionLevels.ToList().FindIndex(l => l.Level == defaultLevel);
        LevelCombo.SelectedIndex = levelIdx >= 0 ? levelIdx : 2;
        SolidCombo.SelectedIndex = 0;

        if (initialInputs is not null)
        {
            foreach (string path in initialInputs.Where(p => !string.IsNullOrWhiteSpace(p)))
            {
                InputsListBox.Items.Add(path);
            }
        }

        SuggestOutputPath();
        _initializing = false;
        ApplyFormatCapabilities();
        UpdateCompatibilityWarning();
        UpdateCommandPreview();
    }

    private void SuggestOutputPath()
    {
        if (InputsListBox.Items.Count == 0) return;
        string first = InputsListBox.Items[0]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(first)) return;

        var format = FormatCombo.SelectedItem as ArchiveFormatSpec ?? ArchiveFormatCatalog.CreateFormats[0];
        string ext = (CreateSfxCheck.IsChecked == true && format.SupportsSfx) ? ".exe" : format.Extension;

        string dir = Path.GetDirectoryName(first.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                     ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        string baseName = InputsListBox.Items.Count == 1
            ? Path.GetFileNameWithoutExtension(first.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            : (Path.GetFileName(dir) is { Length: > 0 } parentName ? parentName : "Archive");

        if (Directory.Exists(first) && InputsListBox.Items.Count == 1)
        {
            baseName = new DirectoryInfo(first).Name;
        }

        OutputPathTextBox.Text = Path.Combine(dir, baseName + ext);
    }

    private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyFormatCapabilities();
        UpdateOutputExtension();
        UpdateCommandPreview();
    }

    private void SfxCheck_Changed(object sender, RoutedEventArgs e)
    {
        UpdateOutputExtension();
        UpdateCommandPreview();
    }

    private void UpdateOutputExtension()
    {
        if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text)) return;
        var format = FormatCombo.SelectedItem as ArchiveFormatSpec ?? ArchiveFormatCatalog.CreateFormats[0];
        string targetExt = (CreateSfxCheck.IsChecked == true && format.SupportsSfx) ? ".exe" : format.Extension;
        string dir = Path.GetDirectoryName(OutputPathTextBox.Text) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(OutputPathTextBox.Text);
        if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            OutputPathTextBox.Text = Path.Combine(dir, name + targetExt);
        }
    }

    private void ApplyFormatCapabilities()
    {
        if (FormatCombo.SelectedItem is not ArchiveFormatSpec spec) return;

        MethodCombo.ItemsSource = spec.SupportedMethods;
        MethodCombo.SelectedIndex = 0;

        DictionaryCombo.ItemsSource = spec.DictionarySizes;
        DictionaryCombo.SelectedIndex = 0;
        DictionaryCombo.IsEnabled = spec.DictionarySizes.Length > 1;

        WordSizeCombo.ItemsSource = spec.WordSizes;
        WordSizeCombo.SelectedIndex = 0;
        WordSizeCombo.IsEnabled = spec.WordSizes.Length > 1;

        SolidCombo.IsEnabled = spec.SupportsSolid;
        PasswordBox.IsEnabled = spec.SupportsEncryption;
        ConfirmPasswordBox.IsEnabled = spec.SupportsEncryption;
        EncryptionMethodCombo.IsEnabled = spec.SupportsEncryption && spec.Id == "zip";
        EncryptHeadersCheck.IsEnabled = spec.SupportsHeaderEncryption;
        if (!spec.SupportsHeaderEncryption) EncryptHeadersCheck.IsChecked = false;
        CreateSfxCheck.IsEnabled = spec.SupportsSfx;
        if (!spec.SupportsSfx) CreateSfxCheck.IsChecked = false;
    }

    private void OptionChanged(object sender, EventArgs e)
    {
        if (_initializing) return;
        ThreadsLabel.Text = ((int)ThreadsSlider.Value).ToString();
        UpdateCompatibilityWarning();
        UpdateCommandPreview();
    }

    private static readonly HashSet<string> Portable7zMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "Default", "LZMA2", "LZMA", "PPMd", "BZip2", "Deflate", "Copy"
    };

    private void UpdateCompatibilityWarning()
    {
        if (CompatibilityWarning is null || FormatCombo.SelectedItem is not ArchiveFormatSpec spec)
        {
            return;
        }

        string method = MethodCombo.SelectedItem?.ToString() ?? "Default";
        bool exotic7z = string.Equals(spec.Id, "7z", StringComparison.OrdinalIgnoreCase) &&
                        !Portable7zMethods.Contains(method);
        bool zipCrypto = string.Equals(spec.Id, "zip", StringComparison.OrdinalIgnoreCase) &&
                         EncryptionMethodCombo.SelectedIndex == 1 &&
                         !string.IsNullOrEmpty(PasswordBox.Password);

        if (exotic7z)
        {
            CompatibilityWarning.Text = $"{method} inside a .7z file will not open in stock 7-Zip. Use LZMA2 when someone else has to open the archive.";
            CompatibilityWarning.Visibility = Visibility.Visible;
        }
        else if (zipCrypto)
        {
            CompatibilityWarning.Text = "ZipCrypto is an old ZIP password scheme. AES-256 is the method other current tools expect.";
            CompatibilityWarning.Visibility = Visibility.Visible;
        }
        else
        {
            CompatibilityWarning.Visibility = Visibility.Collapsed;
        }
    }

    private CreateArchiveOptions BuildOptions()
    {
        var spec = FormatCombo.SelectedItem as ArchiveFormatSpec ?? ArchiveFormatCatalog.CreateFormats[0];
        int levelIdx = Math.Clamp(LevelCombo.SelectedIndex, 0, ArchiveFormatCatalog.CompressionLevels.Count - 1);
        int compLevel = ArchiveFormatCatalog.CompressionLevels[levelIdx].Level;

        return new CreateArchiveOptions
        {
            OutputPath = OutputPathTextBox.Text.Trim(),
            InputPaths = InputsListBox.Items.Cast<object>().Select(x => x.ToString() ?? string.Empty).Where(s => !string.IsNullOrEmpty(s)).ToList(),
            Format = spec.Id,
            CompressionLevel = compLevel,
            Method = MethodCombo.SelectedItem?.ToString() ?? "Default",
            DictionarySize = DictionaryCombo.SelectedItem?.ToString() ?? "Default",
            WordSize = WordSizeCombo.SelectedItem?.ToString() ?? "Default",
            SolidBlockSize = SolidCombo.SelectedItem?.ToString() ?? "Default",
            Threads = (int)ThreadsSlider.Value,
            VolumeSize = VolumeCombo.Text.Trim(),
            Password = PasswordBox.Password,
            EncryptionMethod = EncryptionMethodCombo.SelectedIndex == 1 ? EncryptionAlgorithm.ZipCrypto : EncryptionAlgorithm.Aes256,
            EncryptHeaders = EncryptHeadersCheck.IsChecked == true,
            CreateSfx = CreateSfxCheck.IsChecked == true,
            DeleteSourceFiles = DeleteSourceCheck.IsChecked == true,
            UpdateMode = UpdateModeCombo.SelectedIndex switch
            {
                1 => ArchiveUpdateMode.UpdateAndAdd,
                2 => ArchiveUpdateMode.FreshenExisting,
                3 => ArchiveUpdateMode.Synchronize,
                _ => ArchiveUpdateMode.AddAndReplace
            },
            StoreSymLinks = StoreSymLinksCheck.IsChecked == true,
            StoreNtfsStreams = StoreNtfsStreamsCheck.IsChecked == true,
            PreserveFullPaths = PreserveFullPathsCheck.IsChecked == true,
            ExtraCliArguments = ExtraCliTextBox.Text.Trim()
        };
    }

    private void UpdateCommandPreview()
    {
        if (_initializing || CommandPreviewBox is null) return;
        var opts = BuildOptions();
        if (string.Equals(opts.Format, "iso", StringComparison.OrdinalIgnoreCase))
        {
            CommandPreviewBox.Text = $"[MetroZip ISO-9660 / Joliet Builder] -> \"{opts.OutputPath}\" ({opts.InputPaths.Count} input(s))";
        }
        else if (ModernCodecService.IsHandledNativelyForCreate(opts.Format))
        {
            CommandPreviewBox.Text = $"[MetroZip Managed Codec] {opts.Format.ToUpperInvariant()} (level {opts.CompressionLevel}) -> \"{opts.OutputPath}\" ({opts.InputPaths.Count} input(s))";
        }
        else
        {
            CommandPreviewBox.Text = "7z " + SevenZipCliBuilder.BuildCreateArguments(opts, maskPassword: true);
        }
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = "Select files to archive" };
        if (dlg.ShowDialog() == true)
        {
            foreach (string file in dlg.FileNames)
            {
                if (!InputsListBox.Items.Contains(file)) InputsListBox.Items.Add(file);
            }
            if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text)) SuggestOutputPath();
            UpdateCommandPreview();
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Multiselect = true, Title = "Select folder(s) to archive" };
        if (dlg.ShowDialog() == true)
        {
            foreach (string folder in dlg.FolderNames)
            {
                if (!InputsListBox.Items.Contains(folder)) InputsListBox.Items.Add(folder);
            }
            if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text)) SuggestOutputPath();
            UpdateCommandPreview();
        }
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = InputsListBox.SelectedItems.Cast<object>().ToList();
        foreach (var item in selected) InputsListBox.Items.Remove(item);
        UpdateCommandPreview();
    }

    private void ClearInputs_Click(object sender, RoutedEventArgs e)
    {
        InputsListBox.Items.Clear();
        UpdateCommandPreview();
    }

    private void InputsListBox_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (string f in files)
                {
                    if (!InputsListBox.Items.Contains(f)) InputsListBox.Items.Add(f);
                }
                if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text)) SuggestOutputPath();
                UpdateCommandPreview();
            }
        }
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var spec = FormatCombo.SelectedItem as ArchiveFormatSpec ?? ArchiveFormatCatalog.CreateFormats[0];
        var dlg = new SaveFileDialog
        {
            FileName = Path.GetFileName(OutputPathTextBox.Text),
            InitialDirectory = Path.GetDirectoryName(OutputPathTextBox.Text),
            Filter = $"{spec.DisplayName}|*{spec.Extension}|Self-Extracting Executable|*.exe|All Files|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            OutputPathTextBox.Text = dlg.FileName;
            UpdateCommandPreview();
        }
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (InputsListBox.Items.Count == 0)
        {
            MessageBox.Show(this, "Please add at least one file or folder to archive.", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text))
        {
            MessageBox.Show(this, "Please specify an output archive path.", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (PasswordBox.Password != ConfirmPasswordBox.Password)
        {
            MessageBox.Show(this, "Passwords do not match.", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var spec = FormatCombo.SelectedItem as ArchiveFormatSpec ?? ArchiveFormatCatalog.CreateFormats[0];
        if (spec.SingleFileOnly && (InputsListBox.Items.Count > 1 || Directory.Exists(InputsListBox.Items[0]?.ToString())))
        {
            MessageBox.Show(this,
                $"{spec.DisplayName} only compresses a single file stream. Use TAR, 7z, or ZIP for multiple files or folders.",
                "MetroZip", MessageBoxButton.OK, MessageBoxImage.Warning);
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
