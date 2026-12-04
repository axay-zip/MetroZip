using System.Diagnostics;
using System.IO;
using System.Windows;

namespace MetroZip.Installer;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var parsed = InstallerCliArgs.Parse(e.Args);

        if (parsed.Silent)
        {
            try
            {
                if (parsed.Uninstall)
                {
                    if (parsed.Options.Scope == InstallScope.AllUsers && !InstallEngine.IsRunningAsAdministrator())
                    {
                        InstallEngine.RelaunchElevated(string.Join(' ', e.Args));
                        Shutdown();
                        return;
                    }
                    InstallEngine.Uninstall(parsed.Options.Scope, parsed.Options.InstallDirectory);
                }
                else
                {
                    if (parsed.Options.Scope == InstallScope.AllUsers && !InstallEngine.IsRunningAsAdministrator())
                    {
                        InstallEngine.RelaunchElevated(string.Join(' ', e.Args));
                        Shutdown();
                        return;
                    }
                    await InstallEngine.InstallAsync(parsed.Options);
                    if (parsed.Options.LaunchAfterInstall)
                    {
                        string exe = Path.Combine(parsed.Options.InstallDirectory, "MetroZip.exe");
                        if (File.Exists(exe))
                        {
                            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Setup failed: {ex.Message}", "MetroZip Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Shutdown();
            return;
        }

        var win = new MainWindow(parsed);
        MainWindow = win;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        win.Show();
    }
}

public sealed class InstallerCliArgs
{
    public bool Uninstall { get; set; }
    public bool Silent { get; set; }
    public bool AutoInstall { get; set; }
    public bool ScopeExplicitlySet { get; set; }
    public InstallOptions Options { get; set; } = new();

    public static InstallerCliArgs Parse(string[] args)
    {
        var result = new InstallerCliArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].Trim();
            switch (a.ToLowerInvariant())
            {
                case "--uninstall":
                    result.Uninstall = true;
                    break;
                case "--silent":
                case "/s":
                    result.Silent = true;
                    break;
                case "--auto-install":
                    result.AutoInstall = true;
                    break;
                case "--mode":
                case "--scope":
                    if (i + 1 < args.Length)
                    {
                        string val = args[++i].Trim().ToLowerInvariant();
                        result.ScopeExplicitlySet = true;
                        result.Options.Scope = val is "allusers" or "admin" or "machine"
                            ? InstallScope.AllUsers
                            : InstallScope.CurrentUser;
                        result.Options.InstallDirectory = InstallOptions.GetDefaultInstallDirectory(result.Options.Scope);
                    }
                    break;
                case "--dir":
                    if (i + 1 < args.Length)
                    {
                        result.Options.InstallDirectory = args[++i].Trim('"');
                    }
                    break;
                case "--no-context-menu":
                    result.Options.RegisterContextMenu = false;
                    break;
                case "--no-start-menu":
                    result.Options.CreateStartMenuShortcut = false;
                    break;
                case "--no-desktop":
                    result.Options.CreateDesktopShortcut = false;
                    break;
                case "--no-sendto":
                    result.Options.RegisterSendTo = false;
                    break;
                case "--associate-files":
                    result.Options.AssociateCommonArchives = true;
                    break;
                case "--no-launch":
                    result.Options.LaunchAfterInstall = false;
                    break;
                case "--no-codecs":
                    result.Options.InstallModernCodecsPack = false;
                    break;
                case "--install-dotnet":
                    result.Options.InstallDotNet10IfMissing = true;
                    break;
                case "--install-nanazip":
                    result.Options.InstallNanaZipOptional = true;
                    break;
            }
        }
        return result;
    }

    public string ToElevateArguments(bool autoInstall)
    {
        var list = new List<string>();
        if (Uninstall) list.Add("--uninstall");
        list.Add(Options.Scope == InstallScope.AllUsers ? "--mode allusers" : "--mode user");
        list.Add($"--dir \"{Options.InstallDirectory}\"");
        if (autoInstall) list.Add("--auto-install");
        if (!Options.RegisterContextMenu) list.Add("--no-context-menu");
        if (!Options.CreateStartMenuShortcut) list.Add("--no-start-menu");
        if (!Options.CreateDesktopShortcut) list.Add("--no-desktop");
        if (!Options.RegisterSendTo) list.Add("--no-sendto");
        if (Options.AssociateCommonArchives) list.Add("--associate-files");
        if (!Options.LaunchAfterInstall) list.Add("--no-launch");
        if (!Options.InstallModernCodecsPack) list.Add("--no-codecs");
        if (Options.InstallDotNet10IfMissing) list.Add("--install-dotnet");
        if (Options.InstallNanaZipOptional) list.Add("--install-nanazip");
        return string.Join(' ', list);
    }
}
