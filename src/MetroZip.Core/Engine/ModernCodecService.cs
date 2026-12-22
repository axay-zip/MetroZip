using System.Formats.Tar;
using System.IO.Compression;
using K4os.Compression.LZ4;
using K4os.Compression.LZ4.Streams;
using MetroZip.Core.Models;
using SharpCompress.Compressors.LZMA;
using ZstdSharp;

namespace MetroZip.Core.Engine;

public enum ModernStreamKind
{
    None,
    Brotli,
    TarBrotli,
    Zstd,
    TarZstd,
    Lz4,
    TarLz4,
    LZip,
    TarLZip,
    TarGzip
}

public static class ModernCodecService
{
    public static ModernStreamKind DetectKind(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return ModernStreamKind.None;
        string lower = filePath.ToLowerInvariant();

        if (lower.EndsWith(".tar.br") || lower.EndsWith(".tbr")) return ModernStreamKind.TarBrotli;
        if (lower.EndsWith(".br") || lower.EndsWith(".brotli")) return ModernStreamKind.Brotli;

        if (lower.EndsWith(".tar.zst") || lower.EndsWith(".tar.zstd") || lower.EndsWith(".tzst")) return ModernStreamKind.TarZstd;
        if (lower.EndsWith(".zst") || lower.EndsWith(".zstd")) return ModernStreamKind.Zstd;

        if (lower.EndsWith(".tar.lz4") || lower.EndsWith(".tlz4")) return ModernStreamKind.TarLz4;
        if (lower.EndsWith(".lz4")) return ModernStreamKind.Lz4;

        if (lower.EndsWith(".tar.lz") || lower.EndsWith(".tlz")) return ModernStreamKind.TarLZip;
        if (lower.EndsWith(".lz")) return ModernStreamKind.LZip;

        if (lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz")) return ModernStreamKind.TarGzip;

        return ModernStreamKind.None;
    }

    public static bool IsHandledNativelyForRead(string filePath)
    {
        return DetectKind(filePath) is
            ModernStreamKind.Brotli or
            ModernStreamKind.TarBrotli or
            ModernStreamKind.Zstd or
            ModernStreamKind.TarZstd or
            ModernStreamKind.Lz4 or
            ModernStreamKind.TarLz4 or
            ModernStreamKind.LZip or
            ModernStreamKind.TarLZip or
            ModernStreamKind.TarGzip;
    }

    public static bool IsHandledNativelyForCreate(string formatId)
    {
        return formatId.ToLowerInvariant() is
            "brotli" or "br" or
            "tar.br" or "tbr" or
            "zstd" or "zst" or
            "tar.zst" or "tzst" or
            "lz4" or
            "tar.lz4" or "tlz4" or
            "tar.gz" or "tgz";
    }

    public static async Task<ArchiveInfo> InspectAsync(string archivePath, CancellationToken ct = default)
    {
        var kind = DetectKind(archivePath);
        var fileInfo = new FileInfo(archivePath);
        string methodLabel = kind switch
        {
            ModernStreamKind.Brotli or ModernStreamKind.TarBrotli => "Brotli",
            ModernStreamKind.Zstd or ModernStreamKind.TarZstd => "Zstandard",
            ModernStreamKind.Lz4 or ModernStreamKind.TarLz4 => "LZ4",
            ModernStreamKind.LZip or ModernStreamKind.TarLZip => "LZip",
            ModernStreamKind.TarGzip => "GZIP",
            _ => "Modern"
        };

        var info = new ArchiveInfo
        {
            FilePath = archivePath,
            ArchiveType = kind.ToString(),
            PhysicalSize = fileInfo.Length,
            EngineUsed = $"MetroZip Managed ({methodLabel})"
        };

        bool isTarWrapped = kind is
            ModernStreamKind.TarBrotli or
            ModernStreamKind.TarZstd or
            ModernStreamKind.TarLz4 or
            ModernStreamKind.TarLZip or
            ModernStreamKind.TarGzip;

        if (isTarWrapped)
        {
            await using var raw = File.OpenRead(archivePath);
            await using var decomp = CreateDecompressionStream(raw, kind);
            using var tarReader = new TarReader(decomp, leaveOpen: false);

            while (await tarReader.GetNextEntryAsync(copyData: false, ct) is { } entry)
            {
                ct.ThrowIfCancellationRequested();
                string normalized = (entry.Name ?? string.Empty).Replace('\\', '/');
                bool isDir = entry.EntryType is TarEntryType.Directory;
                string clean = normalized.TrimEnd('/');
                int slash = clean.LastIndexOf('/');

                var item = new ArchiveEntry
                {
                    FullPath = normalized,
                    Name = slash >= 0 ? clean[(slash + 1)..] : clean,
                    DirectoryPath = slash >= 0 ? clean[..slash] : string.Empty,
                    Size = entry.Length,
                    PackedSize = 0,
                    IsDirectory = isDir,
                    LastModified = entry.ModificationTime.LocalDateTime,
                    Method = methodLabel,
                    Attributes = isDir ? "D" : "A"
                };

                info.Entries.Add(item);
                if (isDir) info.FolderCount++;
                else
                {
                    info.FileCount++;
                    info.TotalUncompressedSize += entry.Length;
                }
            }

            info.TotalPackedSize = fileInfo.Length;
            return info;
        }

        // Single-file stream (.br, .zst, .lz4, .lz): probe uncompressed size safely up to 64 MB
        long probedSize = 0;
        const long probeCap = 64L * 1024 * 1024;
        await using (var raw = File.OpenRead(archivePath))
        await using (var decomp = CreateDecompressionStream(raw, kind))
        {
            byte[] buf = new byte[64 * 1024];
            int read;
            while ((read = await decomp.ReadAsync(buf, ct)) > 0)
            {
                probedSize += read;
                if (probedSize > probeCap)
                {
                    break;
                }
            }
        }

        string innerName = StripStreamExtension(Path.GetFileName(archivePath));
        info.Entries.Add(new ArchiveEntry
        {
            FullPath = innerName,
            Name = innerName,
            Size = probedSize,
            PackedSize = fileInfo.Length,
            IsDirectory = false,
            LastModified = fileInfo.LastWriteTime,
            Method = methodLabel,
            Attributes = "A"
        });
        info.FileCount = 1;
        info.TotalUncompressedSize = probedSize;
        info.TotalPackedSize = fileInfo.Length;
        return info;
    }

    public static async Task<OperationResult> ExtractAsync(
        ExtractOptions options,
        ZipBombSettings bombSettings,
        Func<ZipBombReport, Task<ZipBombDecision>>? onZipBombDetected,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        var kind = DetectKind(options.ArchivePath);
        if (kind == ModernStreamKind.None)
        {
            return new OperationResult { Success = false, Message = "Unsupported modern stream format." };
        }

        progress?.Report(new OperationProgress { IsIndeterminate = true, StatusText = $"Scanning {Path.GetFileName(options.ArchivePath)}..." });
        var info = await InspectAsync(options.ArchivePath, ct);

        bool bypassRuntime = options.BypassZipBombGuard || options.BypassRuntimeSizeLimit;
        ZipBombReport? staticReport = null;

        if (bombSettings.Enabled && !options.BypassZipBombGuard)
        {
            staticReport = ZipBombAnalyzer.AnalyzeStatic(info, bombSettings);
            if (staticReport.IsSuspicious)
            {
                if (onZipBombDetected is null)
                {
                    return new OperationResult { Success = false, AbortedByZipBombGuard = true, ZipBombReport = staticReport, Message = staticReport.Summary };
                }

                var decision = await onZipBombDetected(staticReport);
                if (decision == ZipBombDecision.Abort)
                {
                    return new OperationResult { Success = false, AbortedByZipBombGuard = true, ZipBombReport = staticReport, Message = "Extraction cancelled by Zip Bomb Guard." };
                }
                if (decision == ZipBombDecision.ContinueBypassAllLimits)
                {
                    bypassRuntime = true;
                }
            }
        }

        Directory.CreateDirectory(options.DestinationDirectory);
        long physicalBytes = new FileInfo(options.ArchivePath).Length;
        long totalWritten = 0;
        string? zone = MarkOfTheWeb.Read(options.ArchivePath);

        bool isTarWrapped = kind is
            ModernStreamKind.TarBrotli or
            ModernStreamKind.TarZstd or
            ModernStreamKind.TarLz4 or
            ModernStreamKind.TarLZip or
            ModernStreamKind.TarGzip;

        if (isTarWrapped)
        {
            var selectedSet = options.SelectedPaths.Count > 0
                ? new HashSet<string>(options.SelectedPaths.Select(p => p.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase)
                : null;

            string rootFull = Path.GetFullPath(options.DestinationDirectory);
            await using var raw = File.OpenRead(options.ArchivePath);
            await using var decomp = CreateDecompressionStream(raw, kind);
            using var tarReader = new TarReader(decomp, leaveOpen: false);

            int count = 0;
            while (await tarReader.GetNextEntryAsync(copyData: true, ct) is { } entry)
            {
                ct.ThrowIfCancellationRequested();
                string normalized = (entry.Name ?? string.Empty).Replace('\\', '/');
                if (selectedSet is not null && !selectedSet.Contains(normalized)) continue;

                if (entry.EntryType is TarEntryType.Directory)
                {
                    if (options.PathMode != ExtractPathMode.FlattenPaths)
                    {
                        string? dirDest = ExtractionPathGuard.CombineContained(rootFull, normalized.TrimStart('/'));
                        if (dirDest is not null)
                        {
                            Directory.CreateDirectory(dirDest);
                        }
                    }
                    continue;
                }

                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    continue;
                }

                string relPath = options.PathMode == ExtractPathMode.FlattenPaths
                    ? Path.GetFileName(normalized)
                    : normalized.TrimStart('/');

                string? destPath = ExtractionPathGuard.CombineContained(rootFull, relPath);
                if (destPath is null)
                {
                    continue;
                }

                string? parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                if (File.Exists(destPath) && options.OverwriteMode == OverwriteMode.SkipExisting)
                {
                    continue;
                }
                if (File.Exists(destPath) && options.OverwriteMode == OverwriteMode.RenameExtracted)
                {
                    destPath = GenerateUniquePath(destPath);
                }

                if (entry.DataStream is not null)
                {
                    await using var outStream = File.Create(destPath);
                    byte[] buffer = new byte[64 * 1024];
                    int read;
                    while ((read = await entry.DataStream.ReadAsync(buffer, ct)) > 0)
                    {
                        totalWritten += read;
                        if (bombSettings.Enabled && bombSettings.RuntimeSizeGuardEnabled && !bypassRuntime)
                        {
                            var rtReport = ZipBombAnalyzer.EvaluateRuntimeExpansion(options.ArchivePath, physicalBytes, totalWritten, bombSettings);
                            if (rtReport is not null)
                            {
                                if (onZipBombDetected is null || await onZipBombDetected(rtReport) == ZipBombDecision.Abort)
                                {
                                    outStream.Close();
                                    try { File.Delete(destPath); } catch { /* ignore */ }
                                    return new OperationResult { Success = false, AbortedByZipBombGuard = true, ZipBombReport = rtReport, Message = rtReport.Summary };
                                }
                                bypassRuntime = true;
                            }
                        }
                        await outStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    }
                }

                MarkOfTheWeb.Apply(destPath, zone);
                count++;
                progress?.Report(new OperationProgress
                {
                    Percentage = info.FileCount > 0 ? Math.Clamp(count * 100.0 / info.FileCount, 0, 100) : 100,
                    CurrentFile = normalized,
                    StatusText = $"Extracted {count}: {Path.GetFileName(normalized)}"
                });
            }
        }
        else
        {
            // Single-file stream (.br, .zst, .lz4, .lz)
            string targetFile = Path.Combine(options.DestinationDirectory, StripStreamExtension(Path.GetFileName(options.ArchivePath)));
            if (File.Exists(targetFile) && options.OverwriteMode == OverwriteMode.SkipExisting)
            {
                return new OperationResult { Success = true, OutputPath = options.DestinationDirectory, Message = "Skipped existing file." };
            }
            if (File.Exists(targetFile) && options.OverwriteMode == OverwriteMode.RenameExtracted)
            {
                targetFile = GenerateUniquePath(targetFile);
            }

            await using var raw = File.OpenRead(options.ArchivePath);
            await using var decomp = CreateDecompressionStream(raw, kind);
            await using var outStream = File.Create(targetFile);
            byte[] buffer = new byte[64 * 1024];
            int read;
            while ((read = await decomp.ReadAsync(buffer, ct)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                totalWritten += read;
                if (bombSettings.Enabled && bombSettings.RuntimeSizeGuardEnabled && !bypassRuntime)
                {
                    var rtReport = ZipBombAnalyzer.EvaluateRuntimeExpansion(options.ArchivePath, physicalBytes, totalWritten, bombSettings);
                    if (rtReport is not null)
                    {
                        if (onZipBombDetected is null || await onZipBombDetected(rtReport) == ZipBombDecision.Abort)
                        {
                            outStream.Close();
                            try { File.Delete(targetFile); } catch { /* ignore */ }
                            return new OperationResult { Success = false, AbortedByZipBombGuard = true, ZipBombReport = rtReport, Message = rtReport.Summary };
                        }
                        bypassRuntime = true;
                    }
                }
                await outStream.WriteAsync(buffer.AsMemory(0, read), ct);
                progress?.Report(new OperationProgress
                {
                    IsIndeterminate = true,
                    CurrentFile = Path.GetFileName(targetFile),
                    StatusText = $"Decompressing {ArchiveEntry.FormatBytes(totalWritten)}..."
                });
            }
            await outStream.DisposeAsync();
            MarkOfTheWeb.Apply(targetFile, zone);
        }

        if (options.DeleteArchiveAfterExtract)
        {
            try { File.Delete(options.ArchivePath); } catch { /* ignore */ }
        }

        return new OperationResult
        {
            Success = true,
            OutputPath = options.DestinationDirectory,
            Message = $"Extracted {Path.GetFileName(options.ArchivePath)} ({ArchiveEntry.FormatBytes(totalWritten)}).",
            ZipBombReport = staticReport
        };
    }

    public static async Task<OperationResult> CreateAsync(
        CreateArchiveOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (options.InputPaths.Count == 0)
        {
            return new OperationResult { Success = false, Message = "No input files or folders specified." };
        }

        string? outDir = Path.GetDirectoryName(options.OutputPath);
        if (!string.IsNullOrWhiteSpace(outDir)) Directory.CreateDirectory(outDir);

        string fmt = options.Format.ToLowerInvariant();
        bool isTar = fmt is "tar.br" or "tbr" or "tar.zst" or "tzst" or "tar.lz4" or "tlz4" or "tar.gz" or "tgz";

        if (!isTar)
        {
            string sourceFile = options.InputPaths[0];
            if (!File.Exists(sourceFile))
            {
                return new OperationResult { Success = false, Message = $"{fmt.ToUpperInvariant()} single-stream format requires a single input file. Use tar.br / tar.zst / tar.lz4 for folders or multiple files." };
            }

            await using var inFile = File.OpenRead(sourceFile);
            await using var outFile = File.Create(options.OutputPath);
            await using var compStream = CreateCompressionStream(outFile, fmt, options.CompressionLevel);

            byte[] buffer = new byte[64 * 1024];
            long totalLen = inFile.Length;
            long written = 0;
            int read;
            while ((read = await inFile.ReadAsync(buffer, ct)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                await compStream.WriteAsync(buffer.AsMemory(0, read), ct);
                written += read;
                progress?.Report(new OperationProgress
                {
                    Percentage = totalLen > 0 ? Math.Clamp(written * 100.0 / totalLen, 0, 100) : 100,
                    CurrentFile = Path.GetFileName(sourceFile),
                    StatusText = $"Compressing {Path.GetFileName(sourceFile)}..."
                });
            }

            await compStream.FlushAsync(ct);
            return new OperationResult
            {
                Success = true,
                OutputPath = options.OutputPath,
                Message = $"Created {Path.GetFileName(options.OutputPath)} successfully."
            };
        }

        // Collect all files for TAR wrapping
        var itemsToPack = new List<(string FullPath, string EntryName)>();
        foreach (string input in options.InputPaths)
        {
            if (File.Exists(input))
            {
                itemsToPack.Add((input, Path.GetFileName(input)));
            }
            else if (Directory.Exists(input))
            {
                string rootName = new DirectoryInfo(input).Name;
                foreach (string f in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.Combine(rootName, Path.GetRelativePath(input, f)).Replace('\\', '/');
                    itemsToPack.Add((f, rel));
                }
            }
        }

        await using (var outFile = File.Create(options.OutputPath))
        await using (var compStream = CreateCompressionStream(outFile, fmt, options.CompressionLevel))
        await using (var tarWriter = new TarWriter(compStream, TarEntryFormat.Pax, leaveOpen: false))
        {
            int idx = 0;
            foreach (var (fullPath, entryName) in itemsToPack)
            {
                ct.ThrowIfCancellationRequested();
                await tarWriter.WriteEntryAsync(fullPath, entryName, ct);
                idx++;
                progress?.Report(new OperationProgress
                {
                    Percentage = itemsToPack.Count > 0 ? Math.Clamp(idx * 100.0 / itemsToPack.Count, 0, 100) : 100,
                    CurrentFile = entryName,
                    StatusText = $"Packing {idx}/{itemsToPack.Count}: {entryName}"
                });
            }
        }

        if (options.DeleteSourceFiles)
        {
            foreach (string input in options.InputPaths)
            {
                try
                {
                    if (File.Exists(input)) File.Delete(input);
                    else if (Directory.Exists(input)) Directory.Delete(input, recursive: true);
                }
                catch { /* ignore */ }
            }
        }

        return new OperationResult
        {
            Success = true,
            OutputPath = options.OutputPath,
            Message = $"Created {Path.GetFileName(options.OutputPath)} ({itemsToPack.Count} files) successfully."
        };
    }

    public static async Task<OperationResult> TestAsync(string archivePath, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var kind = DetectKind(archivePath);
        try
        {
            long bytes = 0;
            await using var raw = File.OpenRead(archivePath);
            await using var decomp = CreateDecompressionStream(raw, kind);
            byte[] buf = new byte[64 * 1024];
            int read;
            while ((read = await decomp.ReadAsync(buf, ct)) > 0)
            {
                bytes += read;
                progress?.Report(new OperationProgress
                {
                    IsIndeterminate = true,
                    StatusText = $"Verified {ArchiveEntry.FormatBytes(bytes)}..."
                });
            }

            return new OperationResult
            {
                Success = true,
                OutputPath = archivePath,
                Message = $"Everything is OK — verified stream ({ArchiveEntry.FormatBytes(bytes)})."
            };
        }
        catch (Exception ex)
        {
            return new OperationResult
            {
                Success = false,
                Message = $"Stream verification failed: {ex.Message}"
            };
        }
    }

    private static Stream CreateDecompressionStream(Stream input, ModernStreamKind kind)
    {
        return kind switch
        {
            ModernStreamKind.Brotli or ModernStreamKind.TarBrotli => new BrotliStream(input, CompressionMode.Decompress, leaveOpen: false),
            ModernStreamKind.Zstd or ModernStreamKind.TarZstd => new DecompressionStream(input),
            ModernStreamKind.Lz4 or ModernStreamKind.TarLz4 => LZ4Stream.Decode(input, leaveOpen: false),
            ModernStreamKind.LZip or ModernStreamKind.TarLZip => new LZipStream(input, SharpCompress.Compressors.CompressionMode.Decompress),
            ModernStreamKind.TarGzip => new GZipStream(input, CompressionMode.Decompress, leaveOpen: false),
            _ => throw new NotSupportedException($"Unsupported stream kind: {kind}")
        };
    }

    private static Stream CreateCompressionStream(Stream output, string formatId, int level)
    {
        return formatId.ToLowerInvariant() switch
        {
            "brotli" or "br" or "tar.br" or "tbr" => new BrotliStream(output, MapBrotliLevel(level), leaveOpen: false),
            "zstd" or "zst" or "tar.zst" or "tzst" => new CompressionStream(output, MapZstdLevel(level)),
            "lz4" or "tar.lz4" or "tlz4" => LZ4Stream.Encode(output, MapLz4Level(level), leaveOpen: false),
            "tar.gz" or "tgz" => new GZipStream(output, MapBrotliLevel(level), leaveOpen: false),
            _ => throw new NotSupportedException($"Unsupported modern compression format: {formatId}")
        };
    }

    private static CompressionLevel MapBrotliLevel(int level) => level switch
    {
        0 => CompressionLevel.NoCompression,
        <= 3 => CompressionLevel.Fastest,
        >= 7 => CompressionLevel.SmallestSize,
        _ => CompressionLevel.Optimal
    };

    private static int MapZstdLevel(int level) => level switch
    {
        0 => 1,
        1 => 1,
        3 => 3,
        5 => 6,
        7 => 12,
        >= 9 => 19,
        _ => 6
    };

    private static LZ4Level MapLz4Level(int level) => level switch
    {
        <= 3 => LZ4Level.L00_FAST,
        <= 5 => LZ4Level.L06_HC,
        <= 7 => LZ4Level.L09_HC,
        _ => LZ4Level.L12_MAX
    };

    private static string StripStreamExtension(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext)) return fileName + ".out";
        return Path.GetFileNameWithoutExtension(fileName);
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
}
