using MetroZip.Core.Models;

namespace MetroZip.Core.Engine;

public static class ZipBombAnalyzer
{
    public static ZipBombReport AnalyzeStatic(ArchiveInfo archive, ZipBombSettings settings)
    {
        long physicalBytes = archive.PhysicalSize > 0
            ? archive.PhysicalSize
            : (File.Exists(archive.FilePath) ? new FileInfo(archive.FilePath).Length : archive.TotalPackedSize);

        long declaredUncompressed = archive.TotalUncompressedSize;
        long declaredPacked = archive.TotalPackedSize;
        long denominator = physicalBytes > 0 ? physicalBytes : declaredPacked;
        double overallRatio = (denominator > 0 && declaredUncompressed > 0)
            ? (double)declaredUncompressed / denominator
            : 0;

        var report = new ZipBombReport
        {
            ArchivePath = archive.FilePath,
            PhysicalArchiveBytes = physicalBytes,
            DeclaredUncompressedBytes = declaredUncompressed,
            DeclaredPackedBytes = declaredPacked,
            OverallCompressionRatio = overallRatio,
            TotalEntryCount = archive.EntryCount
        };

        if (!settings.Enabled)
        {
            report.Summary = "Zip Bomb Guard is currently disabled.";
            return report;
        }

        long maxBytes = settings.MaxUncompressedSizeMb * 1024L * 1024L;
        long ratioNoiseFloorBytes = (long)(settings.MinUncompressedSizeForRatioCheckMb * 1024.0 * 1024.0);

        // 1. Total uncompressed size check
        if (maxBytes > 0 && declaredUncompressed > maxBytes)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Excessive Uncompressed Size",
                Description = "Total extracted size exceeds the configured safety limit.",
                Severity = declaredUncompressed > maxBytes * 4 ? ZipBombRiskLevel.Critical : ZipBombRiskLevel.High,
                ObservedValue = ArchiveEntry.FormatBytes(declaredUncompressed),
                ThresholdValue = ArchiveEntry.FormatBytes(maxBytes)
            });
        }

        // 2. Overall compression ratio check
        if (settings.MaxCompressionRatio > 0 &&
            declaredUncompressed >= ratioNoiseFloorBytes &&
            overallRatio > settings.MaxCompressionRatio)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Extreme Overall Compression Ratio",
                Description = "Archive expands far beyond normal compression ratios (classic Zip Bomb signature).",
                Severity = overallRatio >= settings.MaxCompressionRatio * 5 ? ZipBombRiskLevel.Critical : ZipBombRiskLevel.High,
                ObservedValue = $"{overallRatio:N1} : 1",
                ThresholdValue = $"{settings.MaxCompressionRatio:N1} : 1"
            });
        }

        // 3. Entry count flood check
        if (settings.MaxEntryCount > 0 && archive.EntryCount > settings.MaxEntryCount)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Archive Entry Flood",
                Description = "Archive contains an unusually high number of entries (file/inode exhaustion risk).",
                Severity = ZipBombRiskLevel.High,
                ObservedValue = archive.EntryCount.ToString("N0"),
                ThresholdValue = settings.MaxEntryCount.ToString("N0")
            });
        }

        // 4. Per-entry checks (ratio, nested archives, path traversal)
        double peakEntryRatio = 0;
        var offendingCandidates = new List<ZipBombOffendingEntry>();

        foreach (var entry in archive.Entries)
        {
            if (!entry.IsDirectory && entry.PackedSize > 0 && entry.Size > 0)
            {
                double ratio = (double)entry.Size / entry.PackedSize;
                if (ratio > peakEntryRatio) peakEntryRatio = ratio;

                bool suspiciousSize = maxBytes > 0 && entry.Size > maxBytes;
                bool suspiciousRatio = settings.MaxCompressionRatio > 0 &&
                                       entry.Size >= ratioNoiseFloorBytes &&
                                       ratio > settings.MaxCompressionRatio;

                if (suspiciousSize || suspiciousRatio)
                {
                    offendingCandidates.Add(new ZipBombOffendingEntry
                    {
                        Path = entry.FullPath,
                        UncompressedBytes = entry.Size,
                        PackedBytes = entry.PackedSize,
                        Ratio = ratio,
                        Reason = suspiciousRatio && suspiciousSize
                            ? "Oversized & extreme ratio"
                            : suspiciousRatio ? $"Extreme ratio ({ratio:N1}:1)" : "Exceeds max size"
                    });
                }
            }

            if (!entry.IsDirectory && ArchiveFormatCatalog.IsArchiveFile(entry.FullPath))
            {
                report.NestedArchivePaths.Add(entry.FullPath);
            }

            if (settings.BlockPathTraversal && HasPathTraversal(entry.FullPath))
            {
                report.PathTraversalEntries.Add(entry.FullPath);
            }
        }

        report.PeakEntryRatio = peakEntryRatio;
        report.NestedArchiveCount = report.NestedArchivePaths.Count;
        report.TopOffendingEntries = offendingCandidates
            .OrderByDescending(e => e.UncompressedBytes)
            .ThenByDescending(e => e.Ratio)
            .Take(25)
            .ToList();

        if (offendingCandidates.Count > 0 &&
            !report.Triggers.Any(t => t.RuleName == "Extreme Overall Compression Ratio"))
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Suspicious Individual Entry Expansion",
                Description = $"{offendingCandidates.Count} archive member(s) exhibit extreme expansion ratio or excessive size.",
                Severity = ZipBombRiskLevel.High,
                ObservedValue = $"{peakEntryRatio:N1} : 1 ({offendingCandidates.Count} items)",
                ThresholdValue = $"{settings.MaxCompressionRatio:N1} : 1"
            });
        }

        // 5. Nested archive bomb check (e.g. 42.zip pattern)
        if (settings.MaxNestedArchives > 0 && report.NestedArchiveCount > settings.MaxNestedArchives)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Excessive Nested Archives",
                Description = "High number of nested archives inside this archive (potential recursive 42.zip-style bomb).",
                Severity = ZipBombRiskLevel.High,
                ObservedValue = $"{report.NestedArchiveCount:N0} nested archives",
                ThresholdValue = $"{settings.MaxNestedArchives:N0}"
            });
        }

        // 6. Zip-Slip / Path traversal check
        if (settings.BlockPathTraversal && report.PathTraversalEntries.Count > 0)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Path Traversal / Zip-Slip Detected",
                Description = "Archive contains paths that attempt to escape the target extraction folder.",
                Severity = ZipBombRiskLevel.Critical,
                ObservedValue = $"{report.PathTraversalEntries.Count} unsafe path(s)",
                ThresholdValue = "0 unsafe paths"
            });
        }

        FinalizeRiskAndSummary(report);
        return report;
    }

    public static void MergeNestedFindings(
        ZipBombReport rootReport,
        long nestedAccumulatedUncompressedBytes,
        int nestedLayersChecked,
        string? deepNestedExamplePath)
    {
        if (nestedAccumulatedUncompressedBytes <= 0) return;

        long physical = rootReport.PhysicalArchiveBytes;
        double effectiveRatio = physical > 0 ? (double)nestedAccumulatedUncompressedBytes / physical : 0;

        if (nestedAccumulatedUncompressedBytes > rootReport.DeclaredUncompressedBytes)
        {
            // Trigger if recursive expansion exceeds limits
            if (effectiveRatio > 100 && nestedAccumulatedUncompressedBytes >= 10 * 1024 * 1024)
            {
                rootReport.Triggers.Add(new ZipBombTrigger
                {
                    RuleName = "Recursive Nested Zip Bomb",
                    Description = $"Inspecting {nestedLayersChecked} nested archive layer(s) revealed recursive expansion (e.g., {deepNestedExamplePath}).",
                    Severity = ZipBombRiskLevel.Critical,
                    ObservedValue = $"{ArchiveEntry.FormatBytes(nestedAccumulatedUncompressedBytes)} ({effectiveRatio:N1}:1)",
                    ThresholdValue = "Recursive expansion guard"
                });
                FinalizeRiskAndSummary(rootReport);
            }
        }
    }

    public static ZipBombReport? EvaluateRuntimeExpansion(
        string archivePath,
        long physicalArchiveBytes,
        long bytesWrittenSoFar,
        ZipBombSettings settings)
    {
        if (!settings.Enabled || !settings.RuntimeSizeGuardEnabled)
        {
            return null;
        }

        long maxBytes = settings.MaxUncompressedSizeMb * 1024L * 1024L;
        long ratioNoiseFloorBytes = (long)(settings.MinUncompressedSizeForRatioCheckMb * 1024.0 * 1024.0);
        double ratio = physicalArchiveBytes > 0 ? (double)bytesWrittenSoFar / physicalArchiveBytes : 0;

        bool sizeExceeded = maxBytes > 0 && bytesWrittenSoFar > maxBytes;
        bool ratioExceeded = settings.MaxCompressionRatio > 0 &&
                             bytesWrittenSoFar >= ratioNoiseFloorBytes &&
                             ratio > settings.MaxCompressionRatio;

        if (!sizeExceeded && !ratioExceeded)
        {
            return null;
        }

        var report = new ZipBombReport
        {
            ArchivePath = archivePath,
            IsRuntimeTrigger = true,
            PhysicalArchiveBytes = physicalArchiveBytes,
            RuntimeBytesWritten = bytesWrittenSoFar,
            DeclaredUncompressedBytes = bytesWrittenSoFar,
            OverallCompressionRatio = ratio
        };

        if (sizeExceeded)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Runtime Extraction Size Limit Exceeded",
                Description = "Decompressed output on disk exceeded the safety limit mid-extraction (header may have understated size).",
                Severity = ZipBombRiskLevel.Critical,
                ObservedValue = ArchiveEntry.FormatBytes(bytesWrittenSoFar),
                ThresholdValue = ArchiveEntry.FormatBytes(maxBytes)
            });
        }

        if (ratioExceeded)
        {
            report.Triggers.Add(new ZipBombTrigger
            {
                RuleName = "Runtime Expansion Ratio Exceeded",
                Description = "Decompressed output grew far faster than the compressed archive size.",
                Severity = ZipBombRiskLevel.Critical,
                ObservedValue = $"{ratio:N1} : 1 ({ArchiveEntry.FormatBytes(bytesWrittenSoFar)})",
                ThresholdValue = $"{settings.MaxCompressionRatio:N1} : 1"
            });
        }

        FinalizeRiskAndSummary(report);
        return report;
    }

    public static bool HasPathTraversal(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return false;

        string path = rawPath.Replace('\\', '/').Trim();
        if (path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        // Drive-rooted e.g. C:/ or C:foo
        if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':')
        {
            return true;
        }

        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg == "..")
            {
                return true;
            }
        }

        return false;
    }

    private static void FinalizeRiskAndSummary(ZipBombReport report)
    {
        if (report.Triggers.Count == 0)
        {
            report.RiskLevel = ZipBombRiskLevel.Safe;
            report.Summary = "Archive passed all Zip Bomb safety checks.";
            return;
        }

        report.RiskLevel = report.Triggers.Max(t => t.Severity);
        report.Summary = report.IsRuntimeTrigger
            ? $"Runtime Zip Bomb Guard paused extraction: {string.Join("; ", report.Triggers.Select(t => t.RuleName))}."
            : $"Detected {report.Triggers.Count} Zip Bomb / safety warning(s): {string.Join("; ", report.Triggers.Select(t => t.RuleName))}.";
    }
}
