using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ControlzEx.Theming;
using MahApps.Metro.Controls;
using MahApps.Metro.IconPacks;
using MetroZip.App.Services;
using MetroZip.App.Views;
using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using MetroZip.Core.Services;
using Microsoft.Win32;
using SystemEvents = Microsoft.Win32.SystemEvents;
using ShellContextMenu = MetroZip.Core.Services.ContextMenuService;

namespace MetroZip.App;

public partial class MainWindow : MetroWindow
{
    private readonly AppSettingsService _settingsService;
    private readonly ArchiveService _archiveService;
    private AppSettings _settings;

    private ArchiveInfo? _currentArchive;
    private ZipBombReport? _currentBombReport;
    private string _currentArchivePassword = string.Empty;
    private string _currentDirectory = string.Empty;
    private bool _loadingSettingsUi;

    public MainWindow(AppSettingsService settingsService, ArchiveService archiveService, AppSettings settings)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _archiveService = archiveService;
        _settings = settings;

        SyncSettingsToUi();
        ApplyTheme();
        RefreshShellStatus();
        RefreshEngineStatus();
        RefreshRecentArchives();
        UpdateGuardVisuals();
        SourceInitialized += (_, _) => ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (string.Equals(_settings.ThemeBase, "Dark", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_settings.ThemeBase, "Light", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            ApplyTheme();
            SyncSettingsToUi();
        });
    }

    public async Task OpenArchiveAsync(string archivePath)
    {
        if (!File.Exists(archivePath))
        {
            MessageBox.Show(this, $"Archive not found:\n{archivePath}", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StatusLeftText.Text = $"Inspecting {Path.GetFileName(archivePath)}...";
        string? password = null;

        while (true)
        {
            var (info, pwdRequired, error) = await _archiveService.InspectArchiveAsync(archivePath, password);
            if (pwdRequired)
            {
                var pwdDlg = new PasswordDialog(Path.GetFileName(archivePath)) { Owner = this };
                if (pwdDlg.ShowDialog() == true)
                {
                    password = pwdDlg.Password;
                    continue;
                }
                StatusLeftText.Text = "Ready";
                return;
            }

            if (info is null)
            {
                StatusLeftText.Text = "Failed to open archive";
                MessageBox.Show(this, error, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _currentArchive = info;
            _currentArchivePassword = password ?? string.Empty;
            _currentDirectory = string.Empty;
            _currentBombReport = await _archiveService.AnalyzeZipBombWithNestedAsync(info, password, _settings.ZipBomb);
            string safety = !_settings.ZipBomb.Enabled
                ? "Off"
                : _currentBombReport.IsSuspicious ? "Warning" : "Safe";
            _settingsService.RecordRecentArchive(_settings, archivePath, safety);
            RefreshRecentArchives();
            RenderArchiveView();
            return;
        }
    }

    public void OpenCreateDialog(IEnumerable<string>? inputs = null)
    {
        var dlg = new CreateArchiveWindow(inputs, _settings.DefaultCreateFormat, _settings.DefaultCompressionLevel)
        {
            Owner = IsLoaded ? this : null
        };
        if (dlg.ShowDialog() == true && dlg.ResultOptions is not null)
        {
            _ = ExecuteCreateAsync(dlg.ResultOptions);
        }
    }

    private async Task ExecuteCreateAsync(CreateArchiveOptions options)
    {
        var result = await ShellExecutionHelper.RunCreateWithUiAsync(_archiveService, options, this);
        StatusLeftText.Text = result.Message;
        if (!result.Success && !result.AbortedByUser)
        {
            MessageBox.Show(this, result.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        else if (result.Success && File.Exists(options.OutputPath))
        {
            await OpenArchiveAsync(options.OutputPath);
        }
    }

    private void RenderArchiveView()
    {
        if (_currentArchive is null) return;

        Title = $"MetroZip — {_currentArchive.FileName}";
        HomeView.Visibility = Visibility.Collapsed;
        ExplorerView.Visibility = Visibility.Visible;
        SetArchiveCommandsVisible(true);

        bool writable = string.Equals(_currentArchive.ArchiveType, "7z", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(_currentArchive.ArchiveType, "zip", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(_currentArchive.ArchiveType, "tar", StringComparison.OrdinalIgnoreCase);
        DeleteEntryButton.IsEnabled = writable;

        BuildFolderTree(_currentArchive);
        RefreshEntriesGrid();

        ArchiveStatsText.Text =
            $"Type: {(_currentArchive.ArchiveType is { Length: > 0 } t ? t : "Archive")}\n" +
            $"Packed: {ArchiveEntry.FormatBytes(_currentArchive.PhysicalSize)}\n" +
            $"Uncompressed: {ArchiveEntry.FormatBytes(_currentArchive.TotalUncompressedSize)}\n" +
            $"Ratio: {(_currentArchive.OverallRatio > 0 ? $"{_currentArchive.OverallRatio:N2}x" : "-")}\n" +
            $"Items: {_currentArchive.FileCount:N0} files, {_currentArchive.FolderCount:N0} folders" +
            (_currentArchive.IsEncrypted ? "\nEncrypted: Yes" : string.Empty) +
            (_currentArchive.IsSolid ? "\nSolid: Yes" : string.Empty);

        if (_currentBombReport is { IsSuspicious: true })
        {
            SafetyScanBadgeButton.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C50F1F"));
            SafetyScanBadgeText.Text = "Ask before extracting";
        }
        else if (!_settings.ZipBomb.Enabled)
        {
            SafetyScanBadgeButton.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7A7574"));
            SafetyScanBadgeText.Text = "Bomb guard is off";
        }
        else
        {
            SafetyScanBadgeButton.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#107C10"));
            SafetyScanBadgeText.Text = "Safe to extract";
        }
        SelectionDetailText.Text = "Select a file to see packed size, ratio, and method.";

        StatusLeftText.Text = $"{_currentArchive.FileName} — {_currentArchive.FileCount:N0} files ({ArchiveEntry.FormatBytes(_currentArchive.TotalUncompressedSize)})";
    }

    private void BuildFolderTree(ArchiveInfo archive)
    {
        var root = new ArchiveFolderNode { Name = archive.FileName, Path = string.Empty };
        var nodeMap = new Dictionary<string, ArchiveFolderNode>(StringComparer.OrdinalIgnoreCase)
        {
            [string.Empty] = root
        };

        var allFolderPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            string folderPart = entry.IsDirectory ? entry.FullPath.TrimEnd('/') : entry.DirectoryPath;
            if (string.IsNullOrEmpty(folderPart)) continue;

            string[] parts = folderPart.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string accum = string.Empty;
            foreach (string part in parts)
            {
                accum = string.IsNullOrEmpty(accum) ? part : $"{accum}/{part}";
                allFolderPaths.Add(accum);
            }
        }

        foreach (string folderPath in allFolderPaths.OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            int slash = folderPath.LastIndexOf('/');
            string parentPath = slash >= 0 ? folderPath[..slash] : string.Empty;
            string name = slash >= 0 ? folderPath[(slash + 1)..] : folderPath;

            if (!nodeMap.TryGetValue(parentPath, out var parentNode))
            {
                parentNode = root;
            }

            if (!nodeMap.ContainsKey(folderPath))
            {
                var child = new ArchiveFolderNode { Name = name, Path = folderPath };
                parentNode.Children.Add(child);
                nodeMap[folderPath] = child;
            }
        }

        FolderTree.ItemsSource = new[] { root };
    }

    private void RefreshEntriesGrid()
    {
        if (_currentArchive is null) return;

        BreadcrumbBox.Text = string.IsNullOrEmpty(_currentDirectory)
            ? $"\\{_currentArchive.FileName}"
            : $"\\{_currentArchive.FileName}\\{_currentDirectory.Replace('/', '\\')}";

        string filter = SearchBox.Text.Trim();
        var rows = new List<EntryViewRow>();

        if (!string.IsNullOrEmpty(filter))
        {
            // Flat search across the entire archive
            foreach (var entry in _currentArchive.Entries)
            {
                if (entry.FullPath.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    rows.Add(EntryViewRow.FromEntry(entry, showFullPath: true));
                }
            }
        }
        else
        {
            // Show immediate children (files & synthesized subfolders) of _currentDirectory
            var seenSubfolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in _currentArchive.Entries)
            {
                string clean = entry.FullPath.TrimEnd('/');
                if (string.IsNullOrEmpty(clean)) continue;

                string relative = clean;
                if (!string.IsNullOrEmpty(_currentDirectory))
                {
                    string prefix = _currentDirectory + "/";
                    if (!clean.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    relative = clean[prefix.Length..];
                }

                if (string.IsNullOrEmpty(relative)) continue;

                int slash = relative.IndexOf('/');
                if (slash >= 0)
                {
                    string subName = relative[..slash];
                    if (seenSubfolders.Add(subName))
                    {
                        string subFullPath = string.IsNullOrEmpty(_currentDirectory) ? subName : $"{_currentDirectory}/{subName}";
                        rows.Add(EntryViewRow.CreateSyntheticFolder(subName, subFullPath));
                    }
                }
                else if (entry.IsDirectory)
                {
                    if (seenSubfolders.Add(relative))
                    {
                        rows.Add(EntryViewRow.FromEntry(entry, showFullPath: false));
                    }
                }
                else
                {
                    rows.Add(EntryViewRow.FromEntry(entry, showFullPath: false));
                }
            }
        }

        var ordered = rows
            .OrderByDescending(r => r.IsDirectory)
            .ThenBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        const int cap = 4000;
        if (ordered.Count > cap)
        {
            EntryCapText.Visibility = Visibility.Visible;
            EntryCapText.Text = $"Showing the first {cap:N0} of {ordered.Count:N0} entries. Filter the name to narrow this folder.";
            ordered = ordered.Take(cap).ToList();
        }
        else
        {
            EntryCapText.Visibility = Visibility.Collapsed;
        }

        EntriesDataGrid.ItemsSource = ordered;
    }

    private void SetArchiveCommandsVisible(bool visible)
    {
        var state = visible ? Visibility.Visible : Visibility.Collapsed;
        HomeBarButton.Visibility = state;
        ExtractTileBtn.Visibility = state;
        QuickExtractTileBtn.Visibility = state;
        TestTileBtn.Visibility = state;
        HashTileBtn.Visibility = state;
    }

    private void SyncSettingsToUi()
    {
        _loadingSettingsUi = true;
        bool followSystem = !string.Equals(_settings.ThemeBase, "Dark", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(_settings.ThemeBase, "Light", StringComparison.OrdinalIgnoreCase);
        MatchWindowsSwitch.IsOn = followSystem;
        DarkThemeSwitch.IsEnabled = !followSystem;
        DarkThemeSwitch.IsOn = followSystem ? !WindowsUsesLightTheme() : string.Equals(_settings.ThemeBase, "Dark", StringComparison.OrdinalIgnoreCase);
        ThemeButtonText.Text = DarkThemeSwitch.IsOn ? "LIGHT" : "DARK";

        BombGuardEnabledSwitch.IsOn = _settings.ZipBomb.Enabled;
        MaxSizeMbBox.Text = _settings.ZipBomb.MaxUncompressedSizeMb.ToString();
        MaxRatioBox.Text = _settings.ZipBomb.MaxCompressionRatio.ToString("0.##");
        NoiseFloorMbBox.Text = _settings.ZipBomb.MinUncompressedSizeForRatioCheckMb.ToString("0.##");
        MaxEntriesBox.Text = _settings.ZipBomb.MaxEntryCount.ToString();
        MaxNestedBox.Text = _settings.ZipBomb.MaxNestedArchives.ToString();
        BlockZipSlipSwitch.IsOn = _settings.ZipBomb.BlockPathTraversal;
        RuntimeGuardSwitch.IsOn = _settings.ZipBomb.RuntimeSizeGuardEnabled;
        CustomEngineBox.Text = _settings.CustomSevenZipPath;
        _loadingSettingsUi = false;
    }

    private void UpdateGuardVisuals()
    {
        bool on = _settings.ZipBomb.Enabled;
        TitleGuardText.Text = on ? "BOMB GUARD: ON" : "BOMB GUARD: OFF";
        TitleGuardIcon.Kind = on ? PackIconModernKind.ShieldAlert : PackIconModernKind.Warning;
        GuardTileTitle.Text = on ? "Guard on" : "Guard off";
        GuardTileBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(on ? "#107C10" : "#C50F1F"));
        GuardTileBtn.Foreground = Brushes.White;
    }

    private void RefreshShellStatus()
    {
        var (userReg, machineReg) = ShellContextMenu.GetRegistrationScope();
        bool reg = userReg || machineReg;
        bool sendTo = ShellContextMenu.IsSendToRegistered();
        string scopeNote = (userReg, machineReg) switch
        {
            (true, true) => "REGISTERED (All Users + Current User)",
            (false, true) => "REGISTERED (All Users / HKLM)",
            (true, false) => "REGISTERED (Current User / HKCU)",
            _ => "Not registered in Explorer yet"
        };
        ContextMenuStatusText.Text = $"Status: {scopeNote}";
        SendToToggleBtn.Content = sendTo ? "Remove SendTo Shortcut" : "Add SendTo Shortcut";
        HomeShellStatusText.Text = reg
            ? $"Explorer Context Menu is active ({(machineReg ? "System-wide HKLM" : "Current User HKCU")}). Right-click any file or folder (Show more options in Windows 11) -> MetroZip."
            : "Explorer Context Menu is not yet registered. Click below to add MetroZip right-click extraction & archiving.";
    }

    private void RefreshEngineStatus()
    {
        var eng = _archiveService.GetEngineInfo();
        string codecsInfo = eng.HasModernCodecsPlugin
            ? $"Modern 7z Codecs: {string.Join(", ", eng.DetectedCodecDlls)}"
            : "Modern 7z Codecs plugin not in Engine\\Codecs (managed Brotli/Zstd/LZ4/LZip streams remain active)";
        EngineStatusText.Text = eng.Found
            ? $"Active Engine: {eng.EngineName} ({eng.Version})\nPath: {eng.ExecutablePath}\n{codecsInfo}"
            : "7-Zip executable not found — using Managed Codecs (SharpCompress + Brotli + Zstd + LZ4).";
        string engineLine = eng.Found
            ? (eng.HasModernCodecsPlugin ? $"Engine: {eng.EngineName} + Modern Codecs" : $"Engine: {eng.EngineName} {eng.Version}")
            : "Engine: Managed Codecs";
        if (!string.IsNullOrWhiteSpace(eng.TrustNote))
        {
            engineLine += "\n" + eng.TrustNote;
        }
        StatusRightText.Text = engineLine.Replace('\n', ' ');
        InspectorEngineText.Text = eng.Found
            ? $"{eng.EngineName} {eng.Version}" + (string.IsNullOrWhiteSpace(eng.TrustNote) ? "" : "\n" + eng.TrustNote)
            : "Managed codecs";
    }

    private void RefreshRecentArchives()
    {
        var cards = new List<RecentArchiveCard>();
        foreach (string path in _settings.RecentArchives.Where(File.Exists))
        {
            long length = new FileInfo(path).Length;
            _settings.RecentSafety.TryGetValue(path, out string? safety);
            cards.Add(new RecentArchiveCard
            {
                Path = path,
                Name = System.IO.Path.GetFileName(path),
                Detail = ArchiveEntry.FormatBytes(length),
                SafetyLabel = safety switch
                {
                    "Safe" => "Safe to extract",
                    "Warning" => "Ask before extracting",
                    "Off" => "Guard was off",
                    _ => "Not scanned this session"
                }
            });
        }
        RecentShelf.ItemsSource = cards;
        NoRecentText.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RecentShelf_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            await OpenArchiveAsync(path);
        }
    }

    private async void OpenArchive_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open Archive",
            Filter = ArchiveFormatCatalog.BuildOpenFileFilter()
        };
        if (dlg.ShowDialog() == true)
        {
            await OpenArchiveAsync(dlg.FileName);
        }
    }

    private async void ExtractDialog_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive is null) return;
        var selected = GetSelectedEntryPaths();
        var dlg = new ExtractArchiveWindow(
            _currentArchive.FilePath,
            selected,
            _currentArchivePassword,
            _settings.ZipBomb.Enabled,
            _settings.DefaultExtractPathMode,
            _settings.DefaultOverwriteMode,
            _settings.OpenFolderAfterExtract)
        {
            Owner = this
        };

        if (dlg.ShowDialog() == true && dlg.ResultOptions is not null)
        {
            var res = await ShellExecutionHelper.RunExtractWithUiAsync(_archiveService, dlg.ResultOptions, _settings.ZipBomb, this);
            StatusLeftText.Text = res.Message;
            if (!res.Success && !res.AbortedByUser && !res.AbortedByZipBombGuard)
            {
                MessageBox.Show(this, res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void QuickExtract_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive is null) return;
        var opts = ShellExecutionHelper.BuildQuickExtractOptions(_currentArchive.FilePath, smartSubfolder: true, _settings);
        opts.Password = _currentArchivePassword;
        var res = await ShellExecutionHelper.RunExtractWithUiAsync(_archiveService, opts, _settings.ZipBomb, this);
        StatusLeftText.Text = res.Message;
        if (!res.Success && !res.AbortedByUser && !res.AbortedByZipBombGuard)
        {
            MessageBox.Show(this, res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CreateArchive_Click(object sender, RoutedEventArgs e)
    {
        OpenCreateDialog();
    }

    private async void TestArchive_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive is null) return;
        var res = await ShellExecutionHelper.RunTestWithUiAsync(_archiveService, _currentArchive.FilePath, _currentArchivePassword, this);
        StatusLeftText.Text = res.Message;
        if (!res.AbortedByUser)
        {
            MessageBox.Show(this, res.Message, "Archive Integrity Test", MessageBoxButton.OK,
                res.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
        }
    }

    private async void HashInfo_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive is null) return;
        StatusLeftText.Text = "Computing cryptographic checksums...";
        var hashes = await _archiveService.ComputeHashesAsync(_currentArchive.FilePath);
        StatusLeftText.Text = "Checksums computed";
        var win = new HashInfoWindow(_currentArchive, hashes) { Owner = this };
        win.ShowDialog();
    }

    private void GuardTile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ZipBomb.Enabled = !_settings.ZipBomb.Enabled;
        _settingsService.Save(_settings);
        SyncSettingsToUi();
        UpdateGuardVisuals();
        if (_currentArchive is not null)
        {
            _currentBombReport = ZipBombAnalyzer.AnalyzeStatic(_currentArchive, _settings.ZipBomb);
            RenderArchiveView();
        }
    }

    private void SafetyScanBadge_Click(object sender, RoutedEventArgs e)
    {
        if (_currentBombReport is null) return;
        if (_currentBombReport.IsSuspicious)
        {
            var dlg = new ZipBombDialog(_currentBombReport) { Owner = this };
            dlg.ShowDialog();
        }
        else
        {
            MessageBox.Show(this,
                $"Zip Bomb Guard Result: SAFE\n\n" +
                $"Physical Size: {ArchiveEntry.FormatBytes(_currentBombReport.PhysicalArchiveBytes)}\n" +
                $"Declared Uncompressed: {ArchiveEntry.FormatBytes(_currentBombReport.DeclaredUncompressedBytes)}\n" +
                $"Compression Ratio: {_currentBombReport.OverallCompressionRatio:N2} : 1\n" +
                $"Total Entries: {_currentBombReport.TotalEntryCount:N0}\n" +
                $"Nested Archives: {_currentBombReport.NestedArchiveCount:N0}",
                "Zip Bomb Guard",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void OpenSettingsFlyout_Click(object sender, RoutedEventArgs e)
    {
        RefreshShellStatus();
        RefreshEngineStatus();
        SettingsFlyout.IsOpen = !SettingsFlyout.IsOpen;
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        bool darkNow = string.Equals(ResolveThemeBase(), "Dark", StringComparison.OrdinalIgnoreCase);
        _settings.ThemeBase = darkNow ? "Light" : "Dark";
        ApplyTheme();
        SyncSettingsToUi();
        _settingsService.Save(_settings);
    }

    private void MatchWindowsSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        _settings.ThemeBase = MatchWindowsSwitch.IsOn ? "System" : (DarkThemeSwitch.IsOn ? "Dark" : "Light");
        DarkThemeSwitch.IsEnabled = !MatchWindowsSwitch.IsOn;
        ApplyTheme();
        SyncSettingsToUi();
        _settingsService.Save(_settings);
    }

    private void DarkThemeSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        _settings.ThemeBase = DarkThemeSwitch.IsOn ? "Dark" : "Light";
        ThemeButtonText.Text = DarkThemeSwitch.IsOn ? "LIGHT" : "DARK";
        ApplyTheme();
        _settingsService.Save(_settings);
    }

    private void AccentTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string accent)
        {
            _settings.AccentColor = accent;
            ApplyTheme();
            _settingsService.Save(_settings);
        }
    }

    private void ApplyTheme()
    {
        string theme = $"{ResolveThemeBase()}.{_settings.AccentColor}";
        ThemeManager.Current.ChangeTheme(Application.Current, theme);
        WindowBackdrop.Apply(this, string.Equals(ResolveThemeBase(), "Dark", StringComparison.OrdinalIgnoreCase));
    }

    private string ResolveThemeBase()
    {
        if (string.Equals(_settings.ThemeBase, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
        if (string.Equals(_settings.ThemeBase, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
        return WindowsUsesLightTheme() ? "Light" : "Dark";
    }

    private static bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 1;
        }
        catch
        {
            return false;
        }
    }

    private void BombSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        _settings.ZipBomb.Enabled = BombGuardEnabledSwitch.IsOn;
        _settings.ZipBomb.BlockPathTraversal = BlockZipSlipSwitch.IsOn;
        _settings.ZipBomb.RuntimeSizeGuardEnabled = RuntimeGuardSwitch.IsOn;
        _settingsService.Save(_settings);
        UpdateGuardVisuals();
        if (_currentArchive is not null)
        {
            _currentBombReport = ZipBombAnalyzer.AnalyzeStatic(_currentArchive, _settings.ZipBomb);
            RenderArchiveView();
        }
    }

    private void BombSettingTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        if (long.TryParse(MaxSizeMbBox.Text, out long maxMb) && maxMb > 0) _settings.ZipBomb.MaxUncompressedSizeMb = maxMb;
        if (double.TryParse(MaxRatioBox.Text, out double maxRatio) && maxRatio > 1) _settings.ZipBomb.MaxCompressionRatio = maxRatio;
        if (double.TryParse(NoiseFloorMbBox.Text, out double floorMb) && floorMb >= 0) _settings.ZipBomb.MinUncompressedSizeForRatioCheckMb = floorMb;
        if (int.TryParse(MaxEntriesBox.Text, out int maxEntries) && maxEntries > 0) _settings.ZipBomb.MaxEntryCount = maxEntries;
        if (int.TryParse(MaxNestedBox.Text, out int maxNested) && maxNested >= 0) _settings.ZipBomb.MaxNestedArchives = maxNested;
        _settingsService.Save(_settings);
    }

    private void RegisterContextMenu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
            ShellContextMenu.Register(exePath);
            RefreshShellStatus();
            MessageBox.Show(this,
                "MetroZip Explorer context menu has been registered for files, folders, and directory backgrounds!\n\n" +
                "Right-click any file or folder in Windows Explorer (under 'Show more options' / Shift+F10 on Windows 11) to see the MetroZip menu.",
                "Context Menu Registered",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to register context menu: {ex.Message}", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UnregisterContextMenu_Click(object sender, RoutedEventArgs e)
    {
        ShellContextMenu.Unregister(allUsers: false);
        try { ShellContextMenu.Unregister(allUsers: true); } catch { /* requires admin if HKLM exists */ }
        RefreshShellStatus();
        MessageBox.Show(this, "MetroZip context menu entries removed from Windows Explorer.", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ToggleSendTo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ShellContextMenu.IsSendToRegistered())
            {
                ShellContextMenu.UnregisterSendTo();
            }
            else
            {
                string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
                ShellContextMenu.RegisterSendTo(exePath);
            }
            RefreshShellStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to update SendTo shortcut: {ex.Message}", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AssociateFiles_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
            string[] commonExts = [".7z", ".zip", ".rar", ".tar", ".br", ".tbr", ".zst", ".tzst", ".lz4", ".lz", ".gz", ".tgz", ".bz2", ".xz", ".wim", ".cab"];
            ShellContextMenu.RegisterFileAssociations(exePath, commonExts);
            MessageBox.Show(this,
                "Registered HKCU file associations for: " + string.Join(", ", commonExts) +
                "\n\nNote: Windows 10/11 may still ask you to confirm default app selection in 'Open with' for .zip files.",
                "File Associations",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to register file associations: {ex.Message}", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BrowseCustomEngine_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Locate 7z.exe or NanaZipC.exe",
            Filter = "Executable (*.exe)|*.exe|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            CustomEngineBox.Text = dlg.FileName;
        }
    }

    private void ApplyCustomEngine_Click(object sender, RoutedEventArgs e)
    {
        _settings.CustomSevenZipPath = CustomEngineBox.Text.Trim();
        _archiveService.SetCustomEnginePath(_settings.CustomSevenZipPath);
        _settingsService.Save(_settings);
        RefreshEngineStatus();
    }

    private void GoHome_Click(object sender, RoutedEventArgs e)
    {
        _currentArchive = null;
        _currentBombReport = null;
        Title = "MetroZip";
        ExplorerView.Visibility = Visibility.Collapsed;
        HomeView.Visibility = Visibility.Visible;
        SetArchiveCommandsVisible(false);
        StatusLeftText.Text = "Ready";
    }

    private void NavigateUp_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentDirectory)) return;
        int slash = _currentDirectory.LastIndexOf('/');
        _currentDirectory = slash >= 0 ? _currentDirectory[..slash] : string.Empty;
        RefreshEntriesGrid();
    }

    private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ArchiveFolderNode node)
        {
            _currentDirectory = node.Path;
            RefreshEntriesGrid();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshEntriesGrid();

    private async void EntriesDataGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntriesDataGrid.SelectedItem is not EntryViewRow row) return;
        if (row.IsDirectory)
        {
            _currentDirectory = row.FullPath.TrimEnd('/');
            RefreshEntriesGrid();
            return;
        }

        await PreviewEntryAsync(row);
    }

    private async void PreviewSelected_Click(object sender, RoutedEventArgs e)
    {
        if (EntriesDataGrid.SelectedItem is EntryViewRow row && !row.IsDirectory)
        {
            await PreviewEntryAsync(row);
        }
    }

    private async Task PreviewEntryAsync(EntryViewRow row)
    {
        if (_currentArchive is null) return;
        if (!PreviewSafety.OpensWithoutWarning(row.FullPath))
        {
            var answer = MessageBox.Show(
                this,
                $"\"{Path.GetFileName(row.FullPath)}\" can run code or change settings when it is opened.\n\nOpen it only if you trust where this archive came from. Open it now?",
                "MetroZip",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "MetroZip_Preview_" + Guid.NewGuid().ToString("N")[..8]);
        var opts = new ExtractOptions
        {
            ArchivePath = _currentArchive.FilePath,
            DestinationDirectory = tempDir,
            SelectedPaths = [row.FullPath],
            PathMode = ExtractPathMode.FlattenPaths,
            OverwriteMode = OverwriteMode.OverwriteAll,
            Password = _currentArchivePassword
        };

        var res = await ShellExecutionHelper.RunExtractWithUiAsync(_archiveService, opts, _settings.ZipBomb, this);
        if (res.Success)
        {
            string extractedFile = Path.Combine(tempDir, Path.GetFileName(row.FullPath));
            if (File.Exists(extractedFile))
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = extractedFile, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Extracted to {extractedFile}, could not launch viewer: {ex.Message}", "MetroZip");
                }
            }
        }
    }

    private void ExtractSelected_Click(object sender, RoutedEventArgs e) => ExtractDialog_Click(sender, e);

    private void CopyEntryPath_Click(object sender, RoutedEventArgs e)
    {
        var paths = GetSelectedEntryPaths();
        if (paths.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, paths));
    }

    private async void DeleteSelectedEntries_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive is null) return;
        var paths = GetSelectedEntryPaths();
        if (paths.Count == 0) return;

        if (MessageBox.Show(this,
                $"Permanently delete {paths.Count} selected item(s) from {_currentArchive.FileName}?",
                "Confirm Delete",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        var res = await _archiveService.DeleteEntriesAsync(_currentArchive.FilePath, paths, _currentArchivePassword);
        StatusLeftText.Text = res.Message;
        if (res.Success)
        {
            await OpenArchiveAsync(_currentArchive.FilePath);
        }
        else
        {
            MessageBox.Show(this, res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private List<string> GetSelectedEntryPaths()
    {
        return EntriesDataGrid.SelectedItems
            .OfType<EntryViewRow>()
            .Select(r => r.FullPath)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();
    }

    private void EntriesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesDataGrid.SelectedItem is not EntryViewRow row)
        {
            SelectionDetailText.Text = "Select a file to see packed size, ratio, and method.";
            return;
        }

        SelectionDetailText.Text = row.IsDirectory
            ? row.DisplayName + "\nFolder"
            : $"{row.DisplayName}\nPacked {row.PackedText}\nRatio {row.RatioText}\nMethod {(string.IsNullOrWhiteSpace(row.Method) ? "—" : row.Method)}"
              + (string.IsNullOrWhiteSpace(row.EncryptedText) ? "" : "\nEncrypted")
              + (string.IsNullOrWhiteSpace(row.Attributes) ? "" : $"\n{row.Attributes}");
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped || dropped.Length == 0) return;

        if (dropped.Length == 1 && File.Exists(dropped[0]) && ArchiveFormatCatalog.IsArchiveFile(dropped[0]))
        {
            await OpenArchiveAsync(dropped[0]);
        }
        else
        {
            OpenCreateDialog(dropped);
        }
    }

    public sealed class ArchiveFolderNode
    {
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public List<ArchiveFolderNode> Children { get; set; } = [];
    }

    public sealed class RecentArchiveCard
    {
        public string Path { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
        public string SafetyLabel { get; init; } = string.Empty;
    }

    public sealed class EntryViewRow
    {
        public PackIconModernKind IconKind { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public bool IsDirectory { get; set; }
        public string SizeText { get; set; } = string.Empty;
        public string PackedText { get; set; } = string.Empty;
        public string RatioText { get; set; } = string.Empty;
        public string ModifiedText { get; set; } = string.Empty;
        public string Method { get; set; } = string.Empty;
        public string Attributes { get; set; } = string.Empty;
        public string EncryptedText { get; set; } = string.Empty;

        private static PackIconModernKind IconFor(ArchiveEntry entry)
        {
            if (entry.IsDirectory) return PackIconModernKind.Folder;
            if (entry.IsEncrypted) return PackIconModernKind.Lock;
            if (ArchiveFormatCatalog.IsArchiveFile(entry.Name)) return PackIconModernKind.Box;
            return PackIconModernKind.Page;
        }

        public static EntryViewRow FromEntry(ArchiveEntry entry, bool showFullPath) => new()
        {
            IconKind = IconFor(entry),
            DisplayName = showFullPath ? entry.FullPath : entry.Name,
            FullPath = entry.FullPath,
            IsDirectory = entry.IsDirectory,
            SizeText = entry.FormattedSize,
            PackedText = entry.FormattedPackedSize,
            RatioText = entry.FormattedRatio,
            ModifiedText = entry.FormattedModified,
            Method = entry.Method,
            Attributes = entry.Attributes,
            EncryptedText = entry.IsEncrypted ? "Yes" : ""
        };

        public static EntryViewRow CreateSyntheticFolder(string name, string fullPath) => new()
        {
            IconKind = PackIconModernKind.Folder,
            DisplayName = name,
            FullPath = fullPath,
            IsDirectory = true,
            SizeText = "<DIR>",
            PackedText = "-",
            RatioText = "-",
            ModifiedText = "-"
        };
    }
}
