using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using MetroZip.Core.Services;
using Microsoft.Win32;

namespace MetroZip.Installer;

public enum InstallScope
{
    CurrentUser,
    AllUsers
}

public sealed class InstallOptions
{
    public InstallScope Scope { get; set; } = InstallScope.CurrentUser;
    public string InstallDirectory { get; set; } = GetDefaultInstallDirectory(InstallScope.CurrentUser);
    public bool RegisterContextMenu { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool RegisterSendTo { get; set; } = true;
    public bool AssociateCommonArchives { get; set; }
    public bool LaunchAfterInstall { get; set; } = true;

    // Dependency installation options (disclosed to user before installing)
    public bool InstallModernCodecsPack { get; set; } = true;
    public bool InstallDotNet10IfMissing { get; set; }
    public bool InstallNanaZipOptional { get; set; }

    public static string GetDefaultInstallDirectory(InstallScope scope)
    {
        return scope == InstallScope.AllUsers
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MetroZip")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MetroZip");
    }
}

public sealed class InstallOutcome
{
    public List<string> Notes { get; } = [];
}

public static class InstallEngine
{
    public static readonly string[] CommonArchiveExtensions =
        [".7z", ".zip", ".rar", ".tar", ".br", ".tbr", ".zst", ".tzst", ".lz4", ".lz", ".gz", ".tgz", ".bz2", ".xz", ".wim", ".cab"];

    private const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MetroZip";

    public static bool IsRunningAsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RelaunchElevated(string arguments)
    {
        try
        {
            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<InstallOutcome> InstallAsync(InstallOptions options, IProgress<(double Percent, string Status)>? progress = null)
    {
        bool allUsers = options.Scope == InstallScope.AllUsers;
        if (allUsers && !IsRunningAsAdministrator())
        {
            throw new UnauthorizedAccessException("Administrator privileges are required for All Users installation.");
        }

        var outcome = new InstallOutcome();
        string targetDir = Path.GetFullPath(options.InstallDirectory);
        Directory.CreateDirectory(targetDir);

        progress?.Report((4, "Preparing installation directory..."));
        KillExistingMetroZipInDir(targetDir);

        await Task.Run(() =>
        {
            using Stream? payloadStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MetroZip.Installer.payload.zip")
                ?? throw new InvalidOperationException("Embedded installer payload.zip was not found.");

            using var zip = new ZipArchive(payloadStream, ZipArchiveMode.Read);
            int total = zip.Entries.Count;
            int done = 0;

            foreach (var entry in zip.Entries)
            {
                done++;
                string destPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                if (!destPath.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase)) continue;

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destPath);
                    continue;
                }

                string? parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                entry.ExtractToFile(destPath, overwrite: true);

                if (done % 10 == 0 || done == total)
                {
                    double pct = 8.0 + (58.0 * done / Math.Max(1, total));
                    progress?.Report((pct, $"Extracting MetroZip & 7-Zip Engine ({done}/{total})..."));
                }
            }
        });

        outcome.Notes.Add("Installed MetroZip + bundled 7-Zip 26.02 core engine.");

        // Install approved external dependencies
        if (options.InstallModernCodecsPack)
        {
            progress?.Report((70, "Downloading & installing 7-Zip-zstd modern codecs (Brotli, Zstd, LZ4, LZ5, Lizard)..."));
            var (ok, msg) = await DependencyManager.InstallSevenZipZstdCodecsAsync(targetDir);
            outcome.Notes.Add(ok ? msg : $"Notice: {msg}");
        }

        if (options.InstallDotNet10IfMissing && !DependencyManager.IsDotNet10DesktopInstalled())
        {
            progress?.Report((78, "Installing .NET 10 Windows Desktop Runtime via winget..."));
            var (ok, msg) = await DependencyManager.InstallViaWingetAsync("Microsoft.DotNet.DesktopRuntime.10");
            outcome.Notes.Add(ok ? msg : $"Notice: {msg}");
        }

        if (options.InstallNanaZipOptional && !DependencyManager.IsNanaZipInstalled())
        {
            progress?.Report((82, "Installing optional companion NanaZip via winget..."));
            var (ok, msg) = await DependencyManager.InstallViaWingetAsync("M2Team.NanaZip");
            outcome.Notes.Add(ok ? msg : $"Notice: {msg}");
        }

        string mainExe = Path.Combine(targetDir, "MetroZip.exe");
        string uninstallerExe = Path.Combine(targetDir, "Uninstall.exe");

        progress?.Report((86, "Installing uninstaller..."));
        string selfExe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
        if (!string.Equals(selfExe, uninstallerExe, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(selfExe, uninstallerExe, overwrite: true);
        }

        if (options.RegisterContextMenu)
        {
            progress?.Report((90, allUsers ? "Registering system-wide Explorer context menu (HKLM)..." : "Registering per-user Explorer context menu (HKCU)..."));
            ContextMenuService.Register(mainExe, allUsers);
        }

        if (options.AssociateCommonArchives)
        {
            progress?.Report((93, "Registering archive file associations..."));
            ContextMenuService.RegisterFileAssociations(mainExe, CommonArchiveExtensions, allUsers);
        }

        if (options.RegisterSendTo)
        {
            ContextMenuService.RegisterSendTo(mainExe);
        }

        if (options.CreateStartMenuShortcut)
        {
            progress?.Report((95, "Creating Start Menu shortcut..."));
            string startMenu = allUsers
                ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
                : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Directory.CreateDirectory(startMenu);
            ContextMenuService.CreateShortcut(
                Path.Combine(startMenu, "MetroZip.lnk"),
                mainExe,
                "MetroZip Archive Manager with Zip Bomb Guard");
        }

        if (options.CreateDesktopShortcut)
        {
            progress?.Report((97, "Creating Desktop shortcut..."));
            string desktop = allUsers
                ? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            Directory.CreateDirectory(desktop);
            ContextMenuService.CreateShortcut(
                Path.Combine(desktop, "MetroZip.lnk"),
                mainExe,
                "MetroZip Archive Manager");
        }

        progress?.Report((99, "Registering Windows Installed Apps entry..."));
        WriteUninstallRegistryEntry(options, targetDir, mainExe, uninstallerExe);

        progress?.Report((100, "Installation complete!"));
        return outcome;
    }

    public static void Uninstall(InstallScope scope, string installDir)
    {
        bool allUsers = scope == InstallScope.AllUsers;
        if (allUsers && !IsRunningAsAdministrator())
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to uninstall an All Users installation.");
        }

        KillExistingMetroZipInDir(installDir);

        ContextMenuService.Unregister(allUsers);
        ContextMenuService.UnregisterFileAssociations(CommonArchiveExtensions, allUsers);
        if (!allUsers)
        {
            ContextMenuService.UnregisterSendTo();
        }

        string startMenu = allUsers
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        TryDeleteFile(Path.Combine(startMenu, "MetroZip.lnk"));

        string desktop = allUsers
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        TryDeleteFile(Path.Combine(desktop, "MetroZip.lnk"));

        RegistryKey regRoot = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
        regRoot.DeleteSubKeyTree(UninstallSubKey, throwOnMissingSubKey: false);

        if (Directory.Exists(installDir))
        {
            string selfExe = Environment.ProcessPath ?? string.Empty;
            bool runningInsideInstallDir = !string.IsNullOrEmpty(selfExe) &&
                                           Path.GetFullPath(selfExe).StartsWith(Path.GetFullPath(installDir), StringComparison.OrdinalIgnoreCase);
            if (runningInsideInstallDir)
            {
                foreach (string file in Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories))
                {
                    if (!string.Equals(file, selfExe, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(file);
                    }
                }
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c ping 127.0.0.1 -n 2 > nul & rmdir /s /q \"{installDir}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
            else
            {
                Directory.Delete(installDir, recursive: true);
            }
        }
    }

    public static (bool Installed, InstallScope Scope, string InstallDir) DetectExistingInstallation()
    {
        using (var machineKey = Registry.LocalMachine.OpenSubKey(UninstallSubKey))
        {
            if (machineKey?.GetValue("InstallLocation") is string loc && !string.IsNullOrWhiteSpace(loc))
            {
                return (true, InstallScope.AllUsers, loc);
            }
        }

        using (var userKey = Registry.CurrentUser.OpenSubKey(UninstallSubKey))
        {
            if (userKey?.GetValue("InstallLocation") is string loc && !string.IsNullOrWhiteSpace(loc))
            {
                return (true, InstallScope.CurrentUser, loc);
            }
        }

        return (false, InstallScope.CurrentUser, string.Empty);
    }

    private static void WriteUninstallRegistryEntry(InstallOptions options, string targetDir, string mainExe, string uninstallerExe)
    {
        bool allUsers = options.Scope == InstallScope.AllUsers;
        RegistryKey regRoot = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
        string scopeToken = allUsers ? "allusers" : "user";

        long totalBytes = 0;
        try
        {
            foreach (string f in Directory.EnumerateFiles(targetDir, "*", SearchOption.AllDirectories))
            {
                totalBytes += new FileInfo(f).Length;
            }
        }
        catch { /* ignore */ }

        using var key = regRoot.CreateSubKey(UninstallSubKey, writable: true);
        key.SetValue("DisplayName", allUsers ? "MetroZip (All Users)" : "MetroZip (Current User)", RegistryValueKind.String);
        key.SetValue("DisplayVersion", "1.1.0", RegistryValueKind.String);
        key.SetValue("Publisher", "MetroZip Open-Source Archive Manager", RegistryValueKind.String);
        key.SetValue("DisplayIcon", $"\"{mainExe}\",0", RegistryValueKind.String);
        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
        key.SetValue("UninstallString", $"\"{uninstallerExe}\" --uninstall --scope {scopeToken} --dir \"{targetDir}\"", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{uninstallerExe}\" --uninstall --silent --scope {scopeToken} --dir \"{targetDir}\"", RegistryValueKind.String);
        key.SetValue("EstimatedSize", (int)(totalBytes / 1024L), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void KillExistingMetroZipInDir(string dir)
    {
        try
        {
            string fullDir = Path.GetFullPath(dir);
            foreach (var proc in Process.GetProcessesByName("MetroZip"))
            {
                try
                {
                    string? path = proc.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) && path.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(1500);
                    }
                }
                catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
