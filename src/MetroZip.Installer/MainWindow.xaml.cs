using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MahApps.Metro.Controls;
using Microsoft.Win32;

namespace MetroZip.Installer;

public partial class MainWindow : MetroWindow
{
    private readonly InstallerCliArgs _cliArgs;
    private bool _isInitializing = true;

    public MainWindow(InstallerCliArgs cliArgs)
    {
        InitializeComponent();
        _cliArgs = cliArgs;

        if (_cliArgs.Uninstall)
        {
            Loaded += async (_, _) => await RunUninstallUiAsync();
            return;
        }

        if (_cliArgs.ScopeExplicitlySet)
        {
            AllUsersModeRadio.IsChecked = _cliArgs.Options.Scope == InstallScope.AllUsers;
            UserModeRadio.IsChecked = _cliArgs.Options.Scope == InstallScope.CurrentUser;
        }
        else if (InstallEngine.IsRunningAsAdministrator())
        {
            AllUsersModeRadio.IsChecked = true;
        }

        InstallDirBox.Text = _cliArgs.ScopeExplicitlySet
            ? _cliArgs.Options.InstallDirectory
            : InstallOptions.GetDefaultInstallDirectory(AllUsersModeRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser);

        ContextMenuCheck.IsChecked = _cliArgs.Options.RegisterContextMenu;
        StartMenuCheck.IsChecked = _cliArgs.Options.CreateStartMenuShortcut;
        DesktopCheck.IsChecked = _cliArgs.Options.CreateDesktopShortcut;
        SendToCheck.IsChecked = _cliArgs.Options.RegisterSendTo;
        AssociateCheck.IsChecked = _cliArgs.Options.AssociateCommonArchives;
        LaunchCheck.IsChecked = _cliArgs.Options.LaunchAfterInstall;

        DepCodecsCheck.IsChecked = _cliArgs.Options.InstallModernCodecsPack;
        DepDotNetCheck.IsChecked = _cliArgs.Options.InstallDotNet10IfMissing;
        DepNanaZipCheck.IsChecked = _cliArgs.Options.InstallNanaZipOptional;

        var (installed, _, _) = InstallEngine.DetectExistingInstallation();
        if (installed)
        {
            UninstallExistingBtn.Visibility = Visibility.Visible;
        }

        _isInitializing = false;
        UpdateScopeUi();
        RefreshDependencyStatuses();

        if (_cliArgs.AutoInstall)
        {
            Loaded += async (_, _) => await BeginInstallAsync(skipConfirmation: true);
        }
    }

    private void ScopeRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var scope = AllUsersModeRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser;
        InstallDirBox.Text = InstallOptions.GetDefaultInstallDirectory(scope);
        UpdateScopeUi();
        RefreshDependencyStatuses();
    }

    private void InstallDirBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing) return;
        RefreshDependencyStatuses();
    }

    private void UpdateScopeUi()
    {
        bool isUserMode = AllUsersModeRadio.IsChecked != true;
        RestrictionsBanner.Visibility = isUserMode ? Visibility.Visible : Visibility.Collapsed;

        bool needElevation = !isUserMode && !InstallEngine.IsRunningAsAdministrator();
        InstallBtn.Content = needElevation ? "Install for All Users (UAC)" : "Install Now";
    }

    private void RefreshDependencyStatuses()
    {
        var deps = DependencyManager.InspectDependencies(InstallDirBox.Text.Trim());
        var codecs = deps.First(d => d.Id == "7zip-zstd-codecs");
        DepCodecsStatus.Text = codecs.StatusText;
        if (codecs.IsInstalled) DepCodecsCheck.IsChecked = false;

        var dotnet = deps.First(d => d.Id == "dotnet10-desktop");
        DepDotNetStatus.Text = dotnet.StatusText;
        if (dotnet.IsInstalled)
        {
            DepDotNetCheck.IsChecked = false;
            DepDotNetCheck.IsEnabled = false;
        }
        else
        {
            DepDotNetCheck.IsEnabled = DependencyManager.FindWingetPath() is not null;
        }

        var nanazip = deps.First(d => d.Id == "nanazip");
        DepNanaZipStatus.Text = nanazip.StatusText;
        if (nanazip.IsInstalled)
        {
            DepNanaZipCheck.IsChecked = false;
            DepNanaZipCheck.IsEnabled = false;
        }
        else
        {
            DepNanaZipCheck.IsEnabled = DependencyManager.FindWingetPath() is not null;
        }
    }

    private void BrowseDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Choose MetroZip Installation Folder",
            InitialDirectory = Directory.Exists(InstallDirBox.Text) ? InstallDirBox.Text : null
        };
        if (dlg.ShowDialog() == true)
        {
            InstallDirBox.Text = Path.Combine(dlg.FolderName, "MetroZip");
        }
    }

    private InstallOptions ReadOptionsFromUi() => new()
    {
        Scope = AllUsersModeRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser,
        InstallDirectory = InstallDirBox.Text.Trim(),
        RegisterContextMenu = ContextMenuCheck.IsChecked == true,
        CreateStartMenuShortcut = StartMenuCheck.IsChecked == true,
        CreateDesktopShortcut = DesktopCheck.IsChecked == true,
        RegisterSendTo = SendToCheck.IsChecked == true,
        AssociateCommonArchives = AssociateCheck.IsChecked == true,
        LaunchAfterInstall = LaunchCheck.IsChecked == true,
        InstallModernCodecsPack = DepCodecsCheck.IsChecked == true,
        InstallDotNet10IfMissing = DepDotNetCheck.IsChecked == true,
        InstallNanaZipOptional = DepNanaZipCheck.IsChecked == true
    };

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        await BeginInstallAsync(skipConfirmation: false);
    }

    private async Task BeginInstallAsync(bool skipConfirmation)
    {
        var opts = ReadOptionsFromUi();
        if (string.IsNullOrWhiteSpace(opts.InstallDirectory))
        {
            MessageBox.Show(this, "Please enter a valid installation directory.", "MetroZip Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!skipConfirmation)
        {
            var summaryLines = new List<string>
            {
                $"Install Mode: {(opts.Scope == InstallScope.AllUsers ? "All Users (Admin / Program Files)" : "Current User Only (No Admin)")}",
                $"Destination: {opts.InstallDirectory}",
                "",
                "Dependencies & Components to Install:",
                "• MetroZip App + Self-Contained .NET 10 Runtime",
                "• 7-Zip 26.02 Core Engine (7z.exe, 7z.dll, 7z.sfx — bundled)"
            };
            if (opts.InstallModernCodecsPack)
                summaryLines.Add("• 7-Zip-zstd Modern Codec Pack (~763 KB from github.com/mcmilk/7-Zip-zstd: brotli, zstd, lz4, lz5, lizard, flzma2)");
            if (opts.InstallDotNet10IfMissing)
                summaryLines.Add("• .NET 10 Windows Desktop Runtime (via winget: Microsoft.DotNet.DesktopRuntime.10)");
            if (opts.InstallNanaZipOptional)
                summaryLines.Add("• NanaZip Companion (via winget: M2Team.NanaZip)");

            summaryLines.Add("");
            summaryLines.Add("Proceed with installing these components?");

            if (MessageBox.Show(this, string.Join(Environment.NewLine, summaryLines), "Confirm Dependencies & Installation",
                    MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        if (opts.Scope == InstallScope.AllUsers && !InstallEngine.IsRunningAsAdministrator())
        {
            var elevatedArgs = new InstallerCliArgs { Options = opts }.ToElevateArguments(autoInstall: true);
            if (InstallEngine.RelaunchElevated(elevatedArgs))
            {
                Application.Current.Shutdown();
            }
            return;
        }

        ConfigPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        InstallBtn.IsEnabled = false;
        CloseBtn.IsEnabled = false;
        UninstallExistingBtn.IsEnabled = false;

        try
        {
            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                SetupProgressBar.Value = p.Percent;
                ProgressStatusText.Text = p.Status;
                ProgressPercentText.Text = $"{p.Percent:0}%";
            });

            var outcome = await InstallEngine.InstallAsync(opts, progress);

            ProgressStatusText.Text = opts.Scope == InstallScope.AllUsers
                ? $"MetroZip installed for All Users at {opts.InstallDirectory}"
                : $"MetroZip installed for Current User at {opts.InstallDirectory}";

            if (opts.LaunchAfterInstall)
            {
                string exe = Path.Combine(opts.InstallDirectory, "MetroZip.exe");
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
                }
            }
            else
            {
                MessageBox.Show(this,
                    "MetroZip installation completed!\n\n" + string.Join("\n", outcome.Notes),
                    "MetroZip Setup", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Installation failed:\n{ex.Message}", "MetroZip Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            ConfigPanel.Visibility = Visibility.Visible;
            ProgressPanel.Visibility = Visibility.Collapsed;
            InstallBtn.IsEnabled = true;
            CloseBtn.IsEnabled = true;
            UninstallExistingBtn.IsEnabled = true;
        }
    }

    private async void UninstallExisting_Click(object sender, RoutedEventArgs e)
    {
        var (installed, scope, dir) = InstallEngine.DetectExistingInstallation();
        if (!installed) return;

        if (MessageBox.Show(this, $"Uninstall MetroZip ({scope}) from:\n{dir}?", "Uninstall MetroZip", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _cliArgs.Uninstall = true;
        _cliArgs.Options.Scope = scope;
        _cliArgs.Options.InstallDirectory = dir;
        await RunUninstallUiAsync();
    }

    private async Task RunUninstallUiAsync()
    {
        var scope = _cliArgs.ScopeExplicitlySet ? _cliArgs.Options.Scope : InstallScope.CurrentUser;
        string dir = !string.IsNullOrWhiteSpace(_cliArgs.Options.InstallDirectory)
            ? _cliArgs.Options.InstallDirectory
            : InstallOptions.GetDefaultInstallDirectory(scope);

        if (scope == InstallScope.AllUsers && !InstallEngine.IsRunningAsAdministrator())
        {
            var args = new InstallerCliArgs
            {
                Uninstall = true,
                Options = new InstallOptions { Scope = scope, InstallDirectory = dir }
            }.ToElevateArguments(autoInstall: false);

            if (InstallEngine.RelaunchElevated(args))
            {
                Application.Current.Shutdown();
            }
            return;
        }

        HeaderTitle.Text = "Uninstall MetroZip";
        ConfigPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        InstallBtn.Visibility = Visibility.Collapsed;
        UninstallExistingBtn.Visibility = Visibility.Collapsed;
        CloseBtn.IsEnabled = false;
        SetupProgressBar.IsIndeterminate = true;
        ProgressStatusText.Text = $"Removing MetroZip from {dir}...";

        try
        {
            await Task.Run(() => InstallEngine.Uninstall(scope, dir));
            SetupProgressBar.IsIndeterminate = false;
            SetupProgressBar.Value = 100;
            ProgressStatusText.Text = "MetroZip has been uninstalled.";
            MessageBox.Show(this, "MetroZip was uninstalled cleanly.", "MetroZip Setup", MessageBoxButton.OK, MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Uninstall failed:\n{ex.Message}", "MetroZip Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
