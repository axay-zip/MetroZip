using System.Diagnostics;
using System.IO;
using System.Windows;
using MetroZip.App.Views;
using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using MetroZip.Core.Services;

namespace MetroZip.App.Services;

public static class ShellExecutionHelper
{
    public static async Task<OperationResult> RunExtractWithUiAsync(
        ArchiveService archiveService,
        ExtractOptions options,
        ZipBombSettings bombSettings,
        Window? owner = null)
    {
        while (true)
        {
            var progressWin = new OperationProgressWindow($"Extracting {Path.GetFileName(options.ArchivePath)}")
            {
                Owner = owner
            };
            if (owner is null) progressWin.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var progress = progressWin.CreateProgressReporter();
            OperationResult? result = null;

            progressWin.Loaded += async (_, _) =>
            {
                result = await archiveService.ExtractAsync(
                    options,
                    bombSettings,
                    onZipBombDetected: async report =>
                    {
                        return await progressWin.Dispatcher.InvokeAsync(() =>
                        {
                            var dlg = new ZipBombDialog(report) { Owner = progressWin };
                            dlg.ShowDialog();
                            return dlg.Decision;
                        });
                    },
                    progress: progress,
                    ct: progressWin.Token);

                progressWin.CompleteAndClose();
            };

            progressWin.ShowDialog();
            result ??= new OperationResult { Success = false, AbortedByUser = true, Message = "Operation did not complete." };

            if (result.PasswordRequired)
            {
                var pwdDlg = new PasswordDialog(Path.GetFileName(options.ArchivePath)) { Owner = owner };
                if (pwdDlg.ShowDialog() == true)
                {
                    options.Password = pwdDlg.Password;
                    continue;
                }
                return new OperationResult { Success = false, AbortedByUser = true, Message = "Password prompt cancelled." };
            }

            if (result.Success && options.OpenDestinationAfterExtract && Directory.Exists(options.DestinationDirectory))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = options.DestinationDirectory,
                        UseShellExecute = true
                    });
                }
                catch { /* ignore */ }
            }

            return result;
        }
    }

    public static async Task<OperationResult> RunCreateWithUiAsync(
        ArchiveService archiveService,
        CreateArchiveOptions options,
        Window? owner = null)
    {
        var progressWin = new OperationProgressWindow($"Creating {Path.GetFileName(options.OutputPath)}")
        {
            Owner = owner
        };
        if (owner is null) progressWin.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var progress = progressWin.CreateProgressReporter();
        OperationResult? result = null;

        progressWin.Loaded += async (_, _) =>
        {
            result = await archiveService.CreateArchiveAsync(options, progress, progressWin.Token);
            progressWin.CompleteAndClose();
        };

        progressWin.ShowDialog();
        return result ?? new OperationResult { Success = false, AbortedByUser = true, Message = "Creation cancelled." };
    }

    public static async Task<OperationResult> RunTestWithUiAsync(
        ArchiveService archiveService,
        string archivePath,
        string? password = null,
        Window? owner = null)
    {
        string? currentPwd = password;
        while (true)
        {
            var progressWin = new OperationProgressWindow($"Testing {Path.GetFileName(archivePath)}")
            {
                Owner = owner
            };
            if (owner is null) progressWin.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var progress = progressWin.CreateProgressReporter();
            OperationResult? result = null;

            progressWin.Loaded += async (_, _) =>
            {
                result = await archiveService.TestArchiveAsync(archivePath, currentPwd, progress, progressWin.Token);
                progressWin.CompleteAndClose();
            };

            progressWin.ShowDialog();
            result ??= new OperationResult { Success = false, AbortedByUser = true, Message = "Test cancelled." };

            if (result.PasswordRequired)
            {
                var pwdDlg = new PasswordDialog(Path.GetFileName(archivePath)) { Owner = owner };
                if (pwdDlg.ShowDialog() == true)
                {
                    currentPwd = pwdDlg.Password;
                    continue;
                }
                return new OperationResult { Success = false, AbortedByUser = true, Message = "Test cancelled." };
            }

            return result;
        }
    }

    public static ExtractOptions BuildQuickExtractOptions(
        string archivePath,
        bool smartSubfolder,
        AppSettings settings)
    {
        string parent = Path.GetDirectoryName(archivePath)
                        ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string dest = parent;
        if (smartSubfolder)
        {
            string folderName = Path.GetFileNameWithoutExtension(archivePath);
            if (folderName.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                folderName = Path.GetFileNameWithoutExtension(folderName);
            }
            dest = Path.Combine(parent, folderName);
        }

        return new ExtractOptions
        {
            ArchivePath = archivePath,
            DestinationDirectory = dest,
            PathMode = smartSubfolder ? ExtractPathMode.SmartRootStrip : ExtractPathMode.FullPaths,
            OverwriteMode = settings.DefaultOverwriteMode,
            OpenDestinationAfterExtract = settings.OpenFolderAfterExtract
        };
    }

    public static CreateArchiveOptions BuildQuickCompressOptions(List<string> inputPaths, string formatId, AppSettings settings)
    {
        string first = inputPaths[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string parent = Path.GetDirectoryName(first) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string baseName = inputPaths.Count == 1
            ? (Directory.Exists(first) ? new DirectoryInfo(first).Name : Path.GetFileNameWithoutExtension(first))
            : (Path.GetFileName(parent) is { Length: > 0 } p ? p : "Archive");

        var spec = ArchiveFormatCatalog.GetCreateFormat(formatId);
        string outPath = Path.Combine(parent, baseName + spec.Extension);

        // Avoid overwriting existing file silently on quick-compress
        if (File.Exists(outPath))
        {
            int idx = 1;
            string candidate;
            do
            {
                candidate = Path.Combine(parent, $"{baseName}_{idx}{spec.Extension}");
                idx++;
            } while (File.Exists(candidate));
            outPath = candidate;
        }

        return new CreateArchiveOptions
        {
            InputPaths = inputPaths,
            OutputPath = outPath,
            Format = spec.Id,
            CompressionLevel = settings.DefaultCompressionLevel,
            Threads = Environment.ProcessorCount
        };
    }
}
