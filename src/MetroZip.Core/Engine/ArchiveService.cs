using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MetroZip.Core.Models;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace MetroZip.Core.Engine;

public sealed class ArchiveService
{
    private string? _customEnginePath;

    public ArchiveService(string? customEnginePath = null)
    {
        _customEnginePath = customEnginePath;
    }

    public void SetCustomEnginePath(string? customEnginePath)
    {
        _customEnginePath = customEnginePath;
    }

    public ResolvedEngineInfo GetEngineInfo() => SevenZipPathResolver.Resolve(_customEnginePath);

    public async Task<(ArchiveInfo? Info, bool PasswordRequired, string ErrorMessage)> InspectArchiveAsync(
        string archivePath,
        string? password = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
        {
            return (null, false, $"Archive file not found: {archivePath}");
        }

        if (ModernCodecService.IsHandledNativelyForRead(archivePath))
        {
            try
            {
                var modernInfo = await ModernCodecService.InspectAsync(archivePath, ct);
                return (modernInfo, false, string.Empty);
            }
            catch (Exception ex)
            {
                return (null, false, $"Failed to inspect modern archive: {ex.Message}");
            }
        }

        var engine = GetEngineInfo();
        if (engine.Found)
        {
            string args = SevenZipCliBuilder.BuildListArguments(archivePath, password);
            var (exitCode, stdout, stderr) = await RunProcessCaptureAsync(engine.ExecutablePath, args, null, ct);

            string combined = stdout + "\n" + stderr;
            if (exitCode != 0)
            {
                if (SevenZipCliParser.IsPasswordError(combined))
                {
                    return (null, true, "This archive has encrypted headers and requires a password.");
                }

                // Fallback to SharpCompress if 7z rejected an edge case
                var fallback = TryInspectWithSharpCompress(archivePath, password);
                if (fallback.Info is not null)
                {
                    return fallback;
                }

                string msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                return (null, false, string.IsNullOrWhiteSpace(msg) ? $"7-Zip exited with code {exitCode}." : msg.Trim());
            }

            var info = SevenZipCliParser.ParseListOutput(archivePath, stdout, $"{engine.EngineName} {engine.Version}".Trim());
            return (info, false, string.Empty);
        }

        return TryInspectWithSharpCompress(archivePath, password);
    }

    public async Task<ZipBombReport> AnalyzeZipBombWithNestedAsync(
        ArchiveInfo archive,
        string? password,
        ZipBombSettings settings,
        CancellationToken ct = default)
    {
        var report = ZipBombAnalyzer.AnalyzeStatic(archive, settings);
        if (!settings.Enabled || settings.InspectNestedArchivesDepth <= 0)
        {
            return report;
        }

        // Peek inside nested archives when the outer archive is reasonably small (<= 32 MB)
        if (report.NestedArchiveCount > 0 &&
            report.NestedArchiveCount <= 25 &&
            archive.PhysicalSize <= 32L * 1024 * 1024)
        {
            var engine = GetEngineInfo();
            if (engine.Found)
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "MetroZip_Inspect_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tempDir);
                    long accumulatedNestedBytes = 0;
                    int layersChecked = 0;
                    string? deepestExample = null;

                    await InspectNestedRecursiveAsync(
                        engine.ExecutablePath,
                        archive.FilePath,
                        password,
                        tempDir,
                        currentDepth: 1,
                        maxDepth: Math.Min(settings.InspectNestedArchivesDepth, 3),
                        ct,
                        onLayer: (bytes, layer, example) =>
                        {
                            accumulatedNestedBytes += bytes;
                            layersChecked = Math.Max(layersChecked, layer);
                            deepestExample ??= example;
                        });

                    ZipBombAnalyzer.MergeNestedFindings(report, accumulatedNestedBytes, layersChecked, deepestExample);
                }
                catch
                {
                    // Best-effort nested inspection should never crash primary inspection
                }
                finally
                {
                    TryDeleteDirectory(tempDir);
                }
            }
        }

        return report;
    }

    private async Task InspectNestedRecursiveAsync(
        string sevenZipExe,
        string archivePath,
        string? password,
        string scratchRoot,
        int currentDepth,
        int maxDepth,
        CancellationToken ct,
        Action<long, int, string?> onLayer)
    {
        if (currentDepth > maxDepth || ct.IsCancellationRequested) return;

        var listArgs = SevenZipCliBuilder.BuildListArguments(archivePath, password);
        var (code, stdout, _) = await RunProcessCaptureAsync(sevenZipExe, listArgs, null, ct);
        if (code != 0) return;

        var info = SevenZipCliParser.ParseListOutput(archivePath, stdout);
        if (currentDepth > 1)
        {
            onLayer(info.TotalUncompressedSize, currentDepth, info.FileName);
        }

        if (currentDepth >= maxDepth) return;

        var nestedEntries = info.Entries
            .Where(e => !e.IsDirectory && ArchiveFormatCatalog.IsArchiveFile(e.FullPath) && e.Size is > 0 and <= 16 * 1024 * 1024)
            .Take(5)
            .ToList();

        if (nestedEntries.Count == 0) return;

        string subTemp = Path.Combine(scratchRoot, $"d{currentDepth}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(subTemp);

        var extractOpts = new ExtractOptions
        {
            ArchivePath = archivePath,
            DestinationDirectory = subTemp,
            SelectedPaths = nestedEntries.Select(e => e.FullPath).ToList(),
            PathMode = ExtractPathMode.FlattenPaths,
            OverwriteMode = OverwriteMode.RenameExtracted,
            Password = password ?? string.Empty
        };

        string extractArgs = SevenZipCliBuilder.BuildExtractArguments(extractOpts, subTemp);
        var (exCode, _, _) = await RunProcessCaptureAsync(sevenZipExe, extractArgs, null, ct);
        if (exCode != 0) return;

        foreach (string childArchive in Directory.EnumerateFiles(subTemp))
        {
            if (ArchiveFormatCatalog.IsArchiveFile(childArchive))
            {
                await InspectNestedRecursiveAsync(sevenZipExe, childArchive, password, scratchRoot, currentDepth + 1, maxDepth, ct, onLayer);
            }
        }
    }

    public async Task<OperationResult> ExtractAsync(
        ExtractOptions options,
        ZipBombSettings bombSettings,
        Func<ZipBombReport, Task<ZipBombDecision>>? onZipBombDetected,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(options.ArchivePath))
        {
            return new OperationResult { Success = false, Message = $"Archive not found: {options.ArchivePath}" };
        }

        if (ModernCodecService.IsHandledNativelyForRead(options.ArchivePath))
        {
            return await ModernCodecService.ExtractAsync(options, bombSettings, onZipBombDetected, progress, ct);
        }

        progress?.Report(new OperationProgress
        {
            IsIndeterminate = true,
            StatusText = "Inspecting archive & scanning for Zip Bombs..."
        });

        var (info, pwdRequired, inspectErr) = await InspectArchiveAsync(options.ArchivePath, options.Password, ct);
        if (pwdRequired)
        {
            return new OperationResult { Success = false, PasswordRequired = true, Message = inspectErr };
        }

        ZipBombReport? report = null;
        bool bypassRuntime = options.BypassZipBombGuard || options.BypassRuntimeSizeLimit;

        if (info is not null && bombSettings.Enabled && !options.BypassZipBombGuard)
        {
            report = await AnalyzeZipBombWithNestedAsync(info, options.Password, bombSettings, ct);
            if (report.IsSuspicious)
            {
                if (onZipBombDetected is null)
                {
                    return new OperationResult
                    {
                        Success = false,
                        AbortedByZipBombGuard = true,
                        ZipBombReport = report,
                        Message = report.Summary
                    };
                }

                var decision = await onZipBombDetected(report);
                if (decision == ZipBombDecision.Abort)
                {
                    return new OperationResult
                    {
                        Success = false,
                        AbortedByZipBombGuard = true,
                        ZipBombReport = report,
                        Message = "Extraction cancelled by user via Zip Bomb Guard."
                    };
                }

                if (decision == ZipBombDecision.ContinueBypassAllLimits)
                {
                    bypassRuntime = true;
                }
            }
        }

        Directory.CreateDirectory(options.DestinationDirectory);

        // Determine if SmartRootStrip should stage in a temp subfolder inside DestinationDirectory
        bool useSmartStaging = options.PathMode == ExtractPathMode.SmartRootStrip && ShouldUseSmartStaging(info);
        string effectiveOutputDir = useSmartStaging
            ? Path.Combine(options.DestinationDirectory, ".metrozip_stage_" + Guid.NewGuid().ToString("N")[..8])
            : options.DestinationDirectory;

        if (useSmartStaging)
        {
            Directory.CreateDirectory(effectiveOutputDir);
        }

        var engine = GetEngineInfo();
        long archivePhysicalBytes = info?.PhysicalSize > 0
            ? info.PhysicalSize
            : new FileInfo(options.ArchivePath).Length;

        try
        {
            if (engine.Found)
            {
                var result = await ExtractWithSevenZipAsync(
                    engine.ExecutablePath,
                    options,
                    effectiveOutputDir,
                    archivePhysicalBytes,
                    bombSettings,
                    bypassRuntime,
                    onZipBombDetected,
                    progress,
                    ct);

                if (result.Success && useSmartStaging)
                {
                    CommitSmartStaging(effectiveOutputDir, options.DestinationDirectory, options.OverwriteMode);
                }
                else if (!result.Success && useSmartStaging)
                {
                    TryDeleteDirectory(effectiveOutputDir);
                }

                if (result.Success && options.DeleteArchiveAfterExtract)
                {
                    TryDeleteFile(options.ArchivePath);
                }

                result.OutputPath = options.DestinationDirectory;
                result.ZipBombReport ??= report;
                return result;
            }

            // SharpCompress fallback
            var scResult = await ExtractWithSharpCompressAsync(options, effectiveOutputDir, progress, ct);
            if (scResult.Success && useSmartStaging)
            {
                CommitSmartStaging(effectiveOutputDir, options.DestinationDirectory, options.OverwriteMode);
            }
            else if (!scResult.Success && useSmartStaging)
            {
                TryDeleteDirectory(effectiveOutputDir);
            }

            if (scResult.Success && options.DeleteArchiveAfterExtract)
            {
                TryDeleteFile(options.ArchivePath);
            }

            scResult.OutputPath = options.DestinationDirectory;
            scResult.ZipBombReport ??= report;
            return scResult;
        }
        catch (OperationCanceledException)
        {
            if (useSmartStaging) TryDeleteDirectory(effectiveOutputDir);
            return new OperationResult { Success = false, AbortedByUser = true, Message = "Extraction cancelled." };
        }
    }

    private async Task<OperationResult> ExtractWithSevenZipAsync(
        string sevenZipExe,
        ExtractOptions options,
        string effectiveOutputDir,
        long archivePhysicalBytes,
        ZipBombSettings bombSettings,
        bool bypassRuntime,
        Func<ZipBombReport, Task<ZipBombDecision>>? onZipBombDetected,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        string args = SevenZipCliBuilder.BuildExtractArguments(options, effectiveOutputDir);
        long baselineDirBytes = GetDirectorySizeSafe(effectiveOutputDir);
        ZipBombReport? runtimeTriggerReport = null;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        Task? monitorTask = null;
        if (bombSettings.Enabled && bombSettings.RuntimeSizeGuardEnabled && !bypassRuntime)
        {
            monitorTask = Task.Run(async () =>
            {
                while (!linkedCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(150, linkedCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    long currentSize = GetDirectorySizeSafe(effectiveOutputDir);
                    long written = Math.Max(0, currentSize - baselineDirBytes);
                    var eval = ZipBombAnalyzer.EvaluateRuntimeExpansion(
                        options.ArchivePath,
                        archivePhysicalBytes,
                        written,
                        bombSettings);

                    if (eval is not null)
                    {
                        runtimeTriggerReport = eval;
                        linkedCts.Cancel();
                        break;
                    }
                }
            }, CancellationToken.None);
        }

        progress?.Report(new OperationProgress
        {
            Percentage = 0,
            StatusText = "Extracting archive..."
        });

        var (exitCode, stdout, stderr) = await RunProcessWithProgressAsync(sevenZipExe, args, progress, linkedCts.Token);

        await linkedCts.CancelAsync();
        if (monitorTask is not null)
        {
            try { await monitorTask; } catch { /* ignore */ }
        }

        if (runtimeTriggerReport is not null)
        {
            if (onZipBombDetected is not null)
            {
                var decision = await onZipBombDetected(runtimeTriggerReport);
                if (decision != ZipBombDecision.Abort)
                {
                    // Re-run with runtime limit bypassed
                    var retryOpts = new ExtractOptions
                    {
                        ArchivePath = options.ArchivePath,
                        DestinationDirectory = options.DestinationDirectory,
                        SelectedPaths = options.SelectedPaths,
                        PathMode = ExtractPathMode.FullPaths, // effectiveOutputDir already set
                        OverwriteMode = OverwriteMode.OverwriteAll,
                        Password = options.Password,
                        PreserveTimestamps = options.PreserveTimestamps,
                        BypassZipBombGuard = true,
                        BypassRuntimeSizeLimit = true,
                        ExtraCliArguments = options.ExtraCliArguments
                    };
                    string retryArgs = SevenZipCliBuilder.BuildExtractArguments(retryOpts, effectiveOutputDir);
                    var (rCode, rOut, rErr) = await RunProcessWithProgressAsync(sevenZipExe, retryArgs, progress, ct);
                    return new OperationResult
                    {
                        Success = rCode == 0,
                        ExitCode = rCode,
                        Message = rCode == 0 ? "Extraction completed (Zip Bomb Guard overridden)." : $"7-Zip failed ({rCode}): {rErr}",
                        StandardOutput = rOut,
                        StandardError = rErr,
                        ZipBombReport = runtimeTriggerReport
                    };
                }
            }

            return new OperationResult
            {
                Success = false,
                AbortedByZipBombGuard = true,
                ZipBombReport = runtimeTriggerReport,
                Message = runtimeTriggerReport.Summary
            };
        }

        if (ct.IsCancellationRequested)
        {
            return new OperationResult { Success = false, AbortedByUser = true, Message = "Extraction cancelled by user." };
        }

        string combined = stdout + "\n" + stderr;
        if (exitCode != 0 && SevenZipCliParser.IsPasswordError(combined))
        {
            return new OperationResult
            {
                Success = false,
                ExitCode = exitCode,
                PasswordRequired = true,
                Message = "Incorrect or missing password for encrypted archive.",
                StandardOutput = stdout,
                StandardError = stderr
            };
        }

        bool ok = exitCode == 0 || exitCode == 1; // 7-Zip exit code 1 = non-fatal warnings
        return new OperationResult
        {
            Success = ok,
            ExitCode = exitCode,
            Message = exitCode == 0
                ? "Extraction completed successfully."
                : exitCode == 1
                    ? "Extraction completed with minor warnings."
                    : $"Extraction failed (exit code {exitCode}): {(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim()}",
            StandardOutput = stdout,
            StandardError = stderr
        };
    }

    public async Task<OperationResult> CreateArchiveAsync(
        CreateArchiveOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (options.InputPaths.Count == 0)
        {
            return new OperationResult { Success = false, Message = "No input files or folders specified." };
        }

        if (string.IsNullOrWhiteSpace(options.OutputPath))
        {
            return new OperationResult { Success = false, Message = "Output archive path is required." };
        }

        string? outDir = Path.GetDirectoryName(options.OutputPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        if (string.Equals(options.Format, "iso", StringComparison.OrdinalIgnoreCase))
        {
            return await IsoImageService.CreateIsoAsync(options, progress, ct);
        }

        if (ModernCodecService.IsHandledNativelyForCreate(options.Format))
        {
            return await ModernCodecService.CreateAsync(options, progress, ct);
        }

        var engine = GetEngineInfo();
        if (engine.Found)
        {
            string? tempListFile = null;
            try
            {
                if (options.InputPaths.Count > 3)
                {
                    tempListFile = Path.Combine(Path.GetTempPath(), $"metrozip_files_{Guid.NewGuid():N}.txt");
                    await File.WriteAllLinesAsync(tempListFile, options.InputPaths, new UTF8Encoding(false), ct);
                }

                string args = SevenZipCliBuilder.BuildCreateArguments(options, engine.SfxPath, maskPassword: false, listFilePath: tempListFile);
                progress?.Report(new OperationProgress { Percentage = 0, StatusText = $"Creating {Path.GetFileName(options.OutputPath)}..." });

                var (exitCode, stdout, stderr) = await RunProcessWithProgressAsync(engine.ExecutablePath, args, progress, ct);
                if (ct.IsCancellationRequested)
                {
                    return new OperationResult { Success = false, AbortedByUser = true, Message = "Archive creation cancelled." };
                }

                bool ok = exitCode == 0 || exitCode == 1;
                return new OperationResult
                {
                    Success = ok,
                    ExitCode = exitCode,
                    OutputPath = options.OutputPath,
                    Message = exitCode == 0
                        ? $"Created {Path.GetFileName(options.OutputPath)} successfully."
                        : exitCode == 1
                            ? $"Created {Path.GetFileName(options.OutputPath)} with warnings."
                            : $"Archive creation failed (exit code {exitCode}): {(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim()}",
                    StandardOutput = stdout,
                    StandardError = stderr
                };
            }
            finally
            {
                if (tempListFile is not null) TryDeleteFile(tempListFile);
            }
        }

        return await CreateZipWithDotNetFallbackAsync(options, progress, ct);
    }

    public async Task<OperationResult> TestArchiveAsync(
        string archivePath,
        string? password = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (ModernCodecService.IsHandledNativelyForRead(archivePath))
        {
            return await ModernCodecService.TestAsync(archivePath, progress, ct);
        }

        var engine = GetEngineInfo();
        if (!engine.Found)
        {
            return new OperationResult { Success = false, Message = "7-Zip engine is required for full archive integrity testing." };
        }

        string args = SevenZipCliBuilder.BuildTestArguments(archivePath, password);
        progress?.Report(new OperationProgress { Percentage = 0, StatusText = "Testing archive integrity..." });

        var (exitCode, stdout, stderr) = await RunProcessWithProgressAsync(engine.ExecutablePath, args, progress, ct);
        string combined = stdout + "\n" + stderr;

        if (exitCode != 0 && SevenZipCliParser.IsPasswordError(combined))
        {
            return new OperationResult
            {
                Success = false,
                ExitCode = exitCode,
                PasswordRequired = true,
                Message = "Password required or incorrect password.",
                StandardOutput = stdout,
                StandardError = stderr
            };
        }

        return new OperationResult
        {
            Success = exitCode == 0,
            ExitCode = exitCode,
            OutputPath = archivePath,
            Message = exitCode == 0
                ? "Everything is OK — archive integrity verified with 0 errors."
                : $"Integrity check failed (exit code {exitCode}): {(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim()}",
            StandardOutput = stdout,
            StandardError = stderr
        };
    }

    public async Task<OperationResult> DeleteEntriesAsync(
        string archivePath,
        IEnumerable<string> entryPaths,
        string? password = null,
        CancellationToken ct = default)
    {
        var engine = GetEngineInfo();
        if (!engine.Found)
        {
            return new OperationResult { Success = false, Message = "7-Zip engine is required to modify existing archives." };
        }

        string args = SevenZipCliBuilder.BuildDeleteEntriesArguments(archivePath, entryPaths, password);
        var (exitCode, stdout, stderr) = await RunProcessCaptureAsync(engine.ExecutablePath, args, null, ct);

        return new OperationResult
        {
            Success = exitCode == 0,
            ExitCode = exitCode,
            Message = exitCode == 0 ? "Selected entries deleted from archive." : $"Delete failed: {(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim()}",
            StandardOutput = stdout,
            StandardError = stderr
        };
    }

    public async Task<ArchiveHashEntry> ComputeHashesAsync(string filePath, CancellationToken ct = default)
    {
        var result = new ArchiveHashEntry
        {
            FileName = Path.GetFileName(filePath),
            Size = File.Exists(filePath) ? new FileInfo(filePath).Length : 0
        };

        if (!File.Exists(filePath)) return result;

        await Task.Run(() =>
        {
            using var stream = File.OpenRead(filePath);
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            uint crc = 0xFFFFFFFFu;
            byte[] buffer = new byte[1024 * 128];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha256.AppendData(buffer, 0, read);
                sha1.AppendData(buffer, 0, read);
                md5.AppendData(buffer, 0, read);
                crc = UpdateCrc32(crc, buffer, read);
            }

            result.Crc32 = (crc ^ 0xFFFFFFFFu).ToString("X8", CultureInfo.InvariantCulture);
            result.Sha256 = Convert.ToHexString(sha256.GetHashAndReset());
            result.Sha1 = Convert.ToHexString(sha1.GetHashAndReset());
            result.Md5 = Convert.ToHexString(md5.GetHashAndReset());
        }, ct);

        return result;
    }

    private static (ArchiveInfo? Info, bool PasswordRequired, string ErrorMessage) TryInspectWithSharpCompress(
        string archivePath,
        string? password)
    {
        try
        {
            var readerOpts = new SharpCompress.Readers.ReaderOptions { Password = password };
            using var archive = ArchiveFactory.Open(archivePath, readerOpts);
            var info = new ArchiveInfo
            {
                FilePath = archivePath,
                ArchiveType = archive.Type.ToString(),
                PhysicalSize = new FileInfo(archivePath).Length,
                IsSolid = archive.IsSolid,
                EngineUsed = "SharpCompress (Managed)"
            };

            foreach (var entry in archive.Entries)
            {
                string key = (entry.Key ?? string.Empty).Replace('\\', '/');
                if (string.IsNullOrEmpty(key)) continue;

                string clean = key.TrimEnd('/');
                int slash = clean.LastIndexOf('/');
                var model = new ArchiveEntry
                {
                    FullPath = key,
                    Name = slash >= 0 ? clean[(slash + 1)..] : clean,
                    DirectoryPath = slash >= 0 ? clean[..slash] : string.Empty,
                    Size = entry.Size,
                    PackedSize = entry.CompressedSize,
                    IsDirectory = entry.IsDirectory,
                    LastModified = entry.LastModifiedTime,
                    IsEncrypted = entry.IsEncrypted
                };

                if (entry.IsEncrypted) info.IsEncrypted = true;
                info.Entries.Add(model);
                if (entry.IsDirectory) info.FolderCount++;
                else
                {
                    info.FileCount++;
                    info.TotalUncompressedSize += entry.Size;
                    info.TotalPackedSize += entry.CompressedSize;
                }
            }

            return (info, false, string.Empty);
        }
        catch (SharpCompress.Common.CryptographicException)
        {
            return (null, true, "Archive is encrypted and requires a valid password.");
        }
        catch (Exception ex)
        {
            return (null, false, $"Failed to open archive: {ex.Message}");
        }
    }

    private static async Task<OperationResult> ExtractWithSharpCompressAsync(
        ExtractOptions options,
        string effectiveOutputDir,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                var readerOpts = new SharpCompress.Readers.ReaderOptions
                {
                    Password = string.IsNullOrEmpty(options.Password) ? null : options.Password
                };
                using var archive = ArchiveFactory.Open(options.ArchivePath, readerOpts);
                var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
                var selectedSet = options.SelectedPaths.Count > 0
                    ? new HashSet<string>(options.SelectedPaths.Select(p => p.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase)
                    : null;

                int total = entries.Count;
                int index = 0;

                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string key = (entry.Key ?? string.Empty).Replace('\\', '/');
                    if (selectedSet is not null && !selectedSet.Contains(key)) continue;

                    string relativePath = options.PathMode == ExtractPathMode.FlattenPaths
                        ? Path.GetFileName(key)
                        : key.TrimStart('/');

                    string destPath = Path.GetFullPath(Path.Combine(effectiveOutputDir, relativePath));
                    string rootFull = Path.GetFullPath(effectiveOutputDir);
                    if (!destPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // Never allow Zip-Slip in managed fallback
                    }

                    string? parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    if (File.Exists(destPath) && options.OverwriteMode == OverwriteMode.SkipExisting)
                    {
                        continue;
                    }

                    entry.WriteToFile(destPath, new ExtractionOptions
                    {
                        ExtractFullPath = false,
                        Overwrite = options.OverwriteMode == OverwriteMode.OverwriteAll
                    });

                    index++;
                    progress?.Report(new OperationProgress
                    {
                        Percentage = total > 0 ? (double)index / total * 100.0 : 100,
                        CurrentFile = key,
                        StatusText = $"Extracting {index}/{total}: {Path.GetFileName(key)}"
                    });
                }

                return new OperationResult { Success = true, Message = "Extraction completed (SharpCompress)." };
            }
            catch (Exception ex)
            {
                return new OperationResult { Success = false, Message = $"Extraction failed: {ex.Message}" };
            }
        }, ct);
    }

    private static async Task<OperationResult> CreateZipWithDotNetFallbackAsync(
        CreateArchiveOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (File.Exists(options.OutputPath)) File.Delete(options.OutputPath);
                using var zip = ZipFile.Open(options.OutputPath, ZipArchiveMode.Create);
                var level = options.CompressionLevel switch
                {
                    0 => CompressionLevel.NoCompression,
                    <= 3 => CompressionLevel.Fastest,
                    >= 7 => CompressionLevel.SmallestSize,
                    _ => CompressionLevel.Optimal
                };

                foreach (string input in options.InputPaths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (File.Exists(input))
                    {
                        zip.CreateEntryFromFile(input, Path.GetFileName(input), level);
                    }
                    else if (Directory.Exists(input))
                    {
                        string rootName = Path.GetFileName(input.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        foreach (string file in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories))
                        {
                            ct.ThrowIfCancellationRequested();
                            string rel = Path.Combine(rootName, Path.GetRelativePath(input, file)).Replace('\\', '/');
                            zip.CreateEntryFromFile(file, rel, level);
                            progress?.Report(new OperationProgress { IsIndeterminate = true, CurrentFile = rel, StatusText = $"Adding {rel}" });
                        }
                    }
                }

                return new OperationResult { Success = true, OutputPath = options.OutputPath, Message = "ZIP archive created (managed fallback)." };
            }
            catch (Exception ex)
            {
                return new OperationResult { Success = false, Message = $"Failed to create archive: {ex.Message}" };
            }
        }, ct);
    }

    private static bool ShouldUseSmartStaging(ArchiveInfo? info)
    {
        if (info is null || info.Entries.Count == 0) return false;
        var topLevels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in info.Entries)
        {
            string clean = entry.FullPath.TrimStart('/');
            int slash = clean.IndexOf('/');
            string top = slash >= 0 ? clean[..slash] : clean;
            if (!string.IsNullOrEmpty(top)) topLevels.Add(top);
            if (topLevels.Count > 1) return false;
        }
        return topLevels.Count == 1;
    }

    private static void CommitSmartStaging(string stagingDir, string destinationDir, OverwriteMode overwriteMode)
    {
        if (!Directory.Exists(stagingDir)) return;

        var topDirs = Directory.GetDirectories(stagingDir);
        var topFiles = Directory.GetFiles(stagingDir);

        string sourceRoot = (topDirs.Length == 1 && topFiles.Length == 0)
            ? topDirs[0]
            : stagingDir;

        foreach (string dir in Directory.GetDirectories(sourceRoot, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceRoot, dir);
            Directory.CreateDirectory(Path.Combine(destinationDir, rel));
        }

        foreach (string file in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceRoot, file);
            string target = Path.Combine(destinationDir, rel);
            string? targetDir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);

            if (File.Exists(target))
            {
                if (overwriteMode == OverwriteMode.SkipExisting) continue;
                if (overwriteMode == OverwriteMode.OverwriteAll)
                {
                    File.Move(file, target, overwrite: true);
                    continue;
                }
                string unique = GenerateUniquePath(target);
                File.Move(file, unique);
            }
            else
            {
                File.Move(file, target);
            }
        }

        TryDeleteDirectory(stagingDir);
    }

    private static string GenerateUniquePath(string path)
    {
        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        int i = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, $"{name}_{i}{ext}");
            i++;
        } while (File.Exists(candidate));
        return candidate;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessCaptureAsync(
        string exePath,
        string arguments,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        int exitCode = process.HasExited ? process.ExitCode : -1;
        return (exitCode, stdout, stderr);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessWithProgressAsync(
        string exePath,
        string arguments,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi };
        var stdoutBuilder = new StringBuilder();
        var stderrBuilder = new StringBuilder();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stdoutBuilder) stdoutBuilder.AppendLine(e.Data);
            if (progress is not null && SevenZipCliParser.TryParseProgressLine(e.Data, out double pct, out string file))
            {
                progress.Report(new OperationProgress
                {
                    Percentage = pct,
                    CurrentFile = file,
                    StatusText = string.IsNullOrEmpty(file) ? $"{pct:0}% completed" : $"{pct:0}% - {file}"
                });
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stderrBuilder) stderrBuilder.AppendLine(e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
        }

        int exitCode = process.HasExited ? process.ExitCode : -1;
        string stdout;
        string stderr;
        lock (stdoutBuilder) stdout = stdoutBuilder.ToString();
        lock (stderrBuilder) stderr = stderrBuilder.ToString();
        return (exitCode, stdout, stderr);
    }

    private static long GetDirectorySizeSafe(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long total = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { /* ignore locked/vanished */ }
            }
        }
        catch
        {
            // Ignore race conditions while 7z writes subdirectories
        }
        return total;
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { /* ignore */ }
    }

    private static void TryDeleteFile(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
        }
        catch { /* ignore */ }
    }

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[i] = c;
        }
        return table;
    }

    private static uint UpdateCrc32(uint crc, byte[] buffer, int count)
    {
        for (int i = 0; i < count; i++)
        {
            crc = Crc32Table[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }
}
