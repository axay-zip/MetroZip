using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Windows;
using ControlzEx.Theming;
using MetroZip.App.Services;
using MetroZip.App.Views;
using MetroZip.Core.Engine;
using MetroZip.Core.Services;

namespace MetroZip.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            MessageBox.Show($"MetroZip encountered an unexpected error:\n{args.Exception.Message}\n\nDetails saved to %LocalAppData%\\MetroZip\\crash.log",
                "MetroZip Error", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogCrash(ex);
        };
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var settingsService = new AppSettingsService();
        var settings = settingsService.Load();

        try
        {
            ThemeManager.Current.ChangeTheme(this, $"{settings.ThemeBase}.{settings.AccentColor}");
        }
        catch
        {
            ThemeManager.Current.ChangeTheme(this, "Dark.Cobalt");
        }

        var archiveService = new ArchiveService(settings.CustomSevenZipPath);
        var cli = CommandLineOptions.Parse(e.Args);

        switch (cli.Action)
        {
            case ShellAction.RegisterContextMenu:
                try
                {
                    string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
                    ContextMenuService.Register(exe);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to register context menu: {ex.Message}", "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                Shutdown();
                return;

            case ShellAction.UnregisterContextMenu:
                ContextMenuService.Unregister();
                Shutdown();
                return;

            case ShellAction.CompressZip:
            case ShellAction.Compress7z:
            case ShellAction.CompressIso:
            case ShellAction.CreateDialog:
                {
                    var paths = await CollectMultiSelectPathsAsync(cli.Action, cli.TargetPaths);
                    if (paths is null)
                    {
                        // Forwarded to primary instance
                        Shutdown();
                        return;
                    }

                    if (cli.Action == ShellAction.CreateDialog)
                    {
                        var dlg = new CreateArchiveWindow(paths, settings.DefaultCreateFormat, settings.DefaultCompressionLevel);
                        if (dlg.ShowDialog() == true && dlg.ResultOptions is not null)
                        {
                            var res = await ShellExecutionHelper.RunCreateWithUiAsync(archiveService, dlg.ResultOptions);
                            if (!res.Success && !res.AbortedByUser)
                            {
                                MessageBox.Show(res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
                            }
                        }
                    }
                    else
                    {
                        string fmt = cli.Action switch
                        {
                            ShellAction.Compress7z => "7z",
                            ShellAction.CompressIso => "iso",
                            _ => "zip"
                        };
                        var opts = ShellExecutionHelper.BuildQuickCompressOptions(paths, fmt, settings);
                        var res = await ShellExecutionHelper.RunCreateWithUiAsync(archiveService, opts);
                        if (!res.Success && !res.AbortedByUser)
                        {
                            MessageBox.Show(res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }

                    Shutdown();
                    return;
                }

            case ShellAction.ExtractHere:
            case ShellAction.ExtractSmart:
                if (cli.TargetPaths.Count > 0)
                {
                    foreach (string archivePath in cli.TargetPaths)
                    {
                        var opts = ShellExecutionHelper.BuildQuickExtractOptions(
                            archivePath,
                            smartSubfolder: cli.Action == ShellAction.ExtractSmart,
                            settings);
                        var res = await ShellExecutionHelper.RunExtractWithUiAsync(archiveService, opts, settings.ZipBomb);
                        if (!res.Success && !res.AbortedByUser && !res.AbortedByZipBombGuard)
                        {
                            MessageBox.Show(res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }
                }
                Shutdown();
                return;

            case ShellAction.ExtractDialog:
                if (cli.TargetPaths.Count > 0)
                {
                    var dlg = new ExtractArchiveWindow(
                        cli.TargetPaths[0],
                        zipBombGuardEnabled: settings.ZipBomb.Enabled,
                        defaultPathMode: settings.DefaultExtractPathMode,
                        defaultOverwrite: settings.DefaultOverwriteMode,
                        openAfter: settings.OpenFolderAfterExtract);

                    if (dlg.ShowDialog() == true && dlg.ResultOptions is not null)
                    {
                        var res = await ShellExecutionHelper.RunExtractWithUiAsync(archiveService, dlg.ResultOptions, settings.ZipBomb);
                        if (!res.Success && !res.AbortedByUser && !res.AbortedByZipBombGuard)
                        {
                            MessageBox.Show(res.Message, "MetroZip", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }
                }
                Shutdown();
                return;

            case ShellAction.TestArchive:
                if (cli.TargetPaths.Count > 0)
                {
                    var res = await ShellExecutionHelper.RunTestWithUiAsync(archiveService, cli.TargetPaths[0]);
                    if (!res.AbortedByUser)
                    {
                        MessageBox.Show(res.Message, "Archive Integrity Test", MessageBoxButton.OK,
                            res.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
                    }
                }
                Shutdown();
                return;

            default:
                {
                    var mainWindow = new MainWindow(settingsService, archiveService, settings);
                    MainWindow = mainWindow;
                    ShutdownMode = ShutdownMode.OnMainWindowClose;
                    mainWindow.Show();

                    if (cli.Action == ShellAction.OpenArchive && cli.TargetPaths.Count > 0)
                    {
                        await mainWindow.OpenArchiveAsync(cli.TargetPaths[0]);
                    }
                    return;
                }
        }
    }

    private static async Task<List<string>?> CollectMultiSelectPathsAsync(ShellAction action, List<string> initialPaths)
    {
        if (initialPaths.Count == 0) return [];

        string pipeName = $"MetroZip_Batch_{action}";
        string mutexName = $@"Local\MetroZip_Mutex_{action}";

        using var mutex = new Mutex(true, mutexName, out bool isPrimary);
        if (!isPrimary)
        {
            // Forward paths to the primary process handling this Explorer multi-select burst
            try
            {
                using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
                await client.ConnectAsync(800);
                using var writer = new StreamWriter(client) { AutoFlush = true };
                foreach (string p in initialPaths)
                {
                    await writer.WriteLineAsync(p);
                }
            }
            catch
            {
                // Fallback if pipe already closed: handle independently
                return initialPaths;
            }
            return null;
        }

        var collected = new List<string>(initialPaths);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(240));

        _ = Task.Run(async () =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(cts.Token);
                    using var reader = new StreamReader(server);
                    while (await reader.ReadLineAsync(cts.Token) is { } line)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            lock (collected)
                            {
                                if (!collected.Contains(line, StringComparer.OrdinalIgnoreCase))
                                {
                                    collected.Add(line);
                                }
                            }
                        }
                    }
                }
                catch
                {
                    break;
                }
            }
        });

        await Task.Delay(250);
        return collected;
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetroZip");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { /* ignore */ }
    }
}
