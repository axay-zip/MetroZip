using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using Xunit;

namespace MetroZip.Tests;

public sealed class ZipBombAnalyzerTests
{
    [Fact]
    public void SafeNormalArchive_PassesAllChecks()
    {
        var archive = new ArchiveInfo
        {
            FilePath = "normal.zip",
            PhysicalSize = 5 * 1024 * 1024,
            TotalPackedSize = 5 * 1024 * 1024,
            TotalUncompressedSize = 15 * 1024 * 1024,
            FileCount = 12,
            Entries =
            [
                new ArchiveEntry { FullPath = "docs/readme.txt", Name = "readme.txt", Size = 1024 * 1024, PackedSize = 350 * 1024 },
                new ArchiveEntry { FullPath = "src/app.bin", Name = "app.bin", Size = 14 * 1024 * 1024, PackedSize = 4_650 * 1024 }
            ]
        };

        var report = ZipBombAnalyzer.AnalyzeStatic(archive, new ZipBombSettings());

        Assert.False(report.IsSuspicious);
        Assert.Equal(ZipBombRiskLevel.Safe, report.RiskLevel);
        Assert.Empty(report.Triggers);
    }

    [Fact]
    public void ClassicHighRatioZipBomb_TriggersCriticalAlert()
    {
        var archive = new ArchiveInfo
        {
            FilePath = "bomb.zip",
            PhysicalSize = 42 * 1024,
            TotalPackedSize = 42 * 1024,
            TotalUncompressedSize = 1024L * 1024 * 1024, // 1 GB from 42 KB (~24,966:1)
            FileCount = 1,
            Entries =
            [
                new ArchiveEntry { FullPath = "zeros.bin", Name = "zeros.bin", Size = 1024L * 1024 * 1024, PackedSize = 42 * 1024 }
            ]
        };

        var report = ZipBombAnalyzer.AnalyzeStatic(archive, new ZipBombSettings());

        Assert.True(report.IsSuspicious);
        Assert.Equal(ZipBombRiskLevel.Critical, report.RiskLevel);
        Assert.Contains(report.Triggers, t => t.RuleName == "Extreme Overall Compression Ratio");
        Assert.NotEmpty(report.TopOffendingEntries);
    }

    [Fact]
    public void SmallTextFileBelowNoiseFloor_DoesNotFalsePositive()
    {
        var archive = new ArchiveInfo
        {
            FilePath = "tiny_log.zip",
            PhysicalSize = 500,
            TotalPackedSize = 400,
            TotalUncompressedSize = 200 * 1024, // 200 KB (< 10 MB noise floor)
            FileCount = 1,
            Entries =
            [
                new ArchiveEntry { FullPath = "log.txt", Name = "log.txt", Size = 200 * 1024, PackedSize = 400 }
            ]
        };

        var report = ZipBombAnalyzer.AnalyzeStatic(archive, new ZipBombSettings());

        Assert.False(report.IsSuspicious);
    }

    [Fact]
    public void ZipSlipPathTraversal_TriggersCriticalAlert()
    {
        var archive = new ArchiveInfo
        {
            FilePath = "slip.zip",
            PhysicalSize = 2048,
            TotalPackedSize = 1024,
            TotalUncompressedSize = 4096,
            FileCount = 2,
            Entries =
            [
                new ArchiveEntry { FullPath = "ok.txt", Name = "ok.txt", Size = 100, PackedSize = 50 },
                new ArchiveEntry { FullPath = "../../Windows/System32/evil.dll", Name = "evil.dll", Size = 3996, PackedSize = 974 }
            ]
        };

        var report = ZipBombAnalyzer.AnalyzeStatic(archive, new ZipBombSettings());

        Assert.True(report.IsSuspicious);
        Assert.Equal(ZipBombRiskLevel.Critical, report.RiskLevel);
        Assert.Contains("../../Windows/System32/evil.dll", report.PathTraversalEntries);
    }

    [Fact]
    public void NestedArchiveFlood_TriggersAlert()
    {
        var entries = Enumerable.Range(1, 20)
            .Select(i => new ArchiveEntry { FullPath = $"layer_{i}.zip", Name = $"layer_{i}.zip", Size = 2048, PackedSize = 1024 })
            .ToList();

        var archive = new ArchiveInfo
        {
            FilePath = "nested.zip",
            PhysicalSize = 25 * 1024,
            TotalPackedSize = 20 * 1024,
            TotalUncompressedSize = 40 * 1024,
            FileCount = 20,
            Entries = entries
        };

        var report = ZipBombAnalyzer.AnalyzeStatic(archive, new ZipBombSettings { MaxNestedArchives = 15 });

        Assert.True(report.IsSuspicious);
        Assert.Equal(20, report.NestedArchiveCount);
        Assert.Contains(report.Triggers, t => t.RuleName == "Excessive Nested Archives");
    }

    [Fact]
    public void RuntimeDecompressionMonitor_DetectsDeceptiveHeaderBomb()
    {
        var settings = new ZipBombSettings
        {
            MaxUncompressedSizeMb = 500,
            MaxCompressionRatio = 100,
            MinUncompressedSizeForRatioCheckMb = 10
        };

        // 50 KB archive expanding past 25 MB on disk (512:1)
        var trigger = ZipBombAnalyzer.EvaluateRuntimeExpansion("deceptive.gz", 50 * 1024, 25L * 1024 * 1024, settings);

        Assert.NotNull(trigger);
        Assert.True(trigger!.IsRuntimeTrigger);
        Assert.Contains(trigger.Triggers, t => t.RuleName == "Runtime Expansion Ratio Exceeded");
    }
}
