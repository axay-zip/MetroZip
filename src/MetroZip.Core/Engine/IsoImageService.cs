using DiscUtils.Iso9660;
using MetroZip.Core.Models;

namespace MetroZip.Core.Engine;

/// <summary>
/// Creates ISO-9660 / Joliet disc images using the open-source DiscUtils.Iso9660 library.
/// </summary>
public static class IsoImageService
{
    public static async Task<OperationResult> CreateIsoAsync(
        CreateArchiveOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (options.InputPaths.Count == 0)
        {
            return new OperationResult { Success = false, Message = "No input files or folders specified." };
        }

        string? outDir = Path.GetDirectoryName(options.OutputPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        return await Task.Run(() =>
        {
            try
            {
                var builder = new CDBuilder
                {
                    UseJoliet = true,
                    VolumeIdentifier = BuildVolumeLabel(options)
                };

                var entries = CollectFiles(options.InputPaths);
                int total = entries.Count;
                int index = 0;

                foreach (var (diskPath, isoPath) in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    builder.AddFile(isoPath, diskPath);
                    index++;
                    progress?.Report(new OperationProgress
                    {
                        Percentage = total > 0 ? Math.Clamp(index * 80.0 / total, 0, 80) : 40,
                        CurrentFile = isoPath,
                        StatusText = $"Staging {index}/{total}: {isoPath}"
                    });
                }

                progress?.Report(new OperationProgress
                {
                    Percentage = 85,
                    IsIndeterminate = true,
                    StatusText = $"Writing ISO-9660 / Joliet image {Path.GetFileName(options.OutputPath)}..."
                });

                builder.Build(options.OutputPath);

                if (options.DeleteSourceFiles)
                {
                    foreach (string input in options.InputPaths)
                    {
                        try
                        {
                            if (File.Exists(input)) File.Delete(input);
                            else if (Directory.Exists(input)) Directory.Delete(input, recursive: true);
                        }
                        catch { /* Ignore cleanup failure */ }
                    }
                }

                progress?.Report(new OperationProgress { Percentage = 100, StatusText = "ISO image created." });

                return new OperationResult
                {
                    Success = true,
                    OutputPath = options.OutputPath,
                    Message = $"Created ISO image {Path.GetFileName(options.OutputPath)} ({entries.Count} files) successfully."
                };
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(options.OutputPath)) File.Delete(options.OutputPath); } catch { /* ignore */ }
                return new OperationResult { Success = false, AbortedByUser = true, Message = "ISO creation cancelled." };
            }
            catch (Exception ex)
            {
                return new OperationResult { Success = false, Message = $"Failed to create ISO image: {ex.Message}" };
            }
        }, ct);
    }

    private static List<(string DiskPath, string IsoPath)> CollectFiles(IEnumerable<string> inputs)
    {
        var list = new List<(string DiskPath, string IsoPath)>();
        foreach (string raw in inputs)
        {
            if (File.Exists(raw))
            {
                list.Add((raw, Path.GetFileName(raw)));
            }
            else if (Directory.Exists(raw))
            {
                string rootName = new DirectoryInfo(raw).Name;
                foreach (string file in Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.Combine(rootName, Path.GetRelativePath(raw, file)).Replace('/', '\\');
                    list.Add((file, rel));
                }
            }
        }
        return list;
    }

    private static string BuildVolumeLabel(CreateArchiveOptions options)
    {
        // Allow overriding volume label via ExtraCliArguments (e.g. -V=MY_DISC)
        string raw = Path.GetFileNameWithoutExtension(options.OutputPath);
        if (!string.IsNullOrWhiteSpace(options.ExtraCliArguments))
        {
            foreach (string token in options.ExtraCliArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.StartsWith("-V=", StringComparison.OrdinalIgnoreCase))
                {
                    raw = token[3..];
                }
            }
        }

        string cleaned = new string(raw.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray()).ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "METROZIP_ISO";
        return cleaned.Length > 16 ? cleaned[..16] : cleaned;
    }
}
