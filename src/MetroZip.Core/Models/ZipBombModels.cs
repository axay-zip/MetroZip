namespace MetroZip.Core.Models;

public enum ZipBombRiskLevel
{
    Safe,
    Caution,
    High,
    Critical
}

public enum ZipBombDecision
{
    Abort,
    ContinueOnce,
    ContinueBypassAllLimits
}

public sealed class ZipBombSettings
{
    public bool Enabled { get; set; } = true;
    public long MaxUncompressedSizeMb { get; set; } = 4096; // 4 GB default
    public double MaxCompressionRatio { get; set; } = 100.0; // 100:1 default
    public double MinUncompressedSizeForRatioCheckMb { get; set; } = 10.0; // Ignore ratio noise under 10 MB
    public int MaxEntryCount { get; set; } = 50000;
    public int MaxNestedArchives { get; set; } = 15;
    public int InspectNestedArchivesDepth { get; set; } = 2;
    public bool BlockPathTraversal { get; set; } = true;
    public bool RuntimeSizeGuardEnabled { get; set; } = true;

    public ZipBombSettings Clone() => new()
    {
        Enabled = Enabled,
        MaxUncompressedSizeMb = MaxUncompressedSizeMb,
        MaxCompressionRatio = MaxCompressionRatio,
        MinUncompressedSizeForRatioCheckMb = MinUncompressedSizeForRatioCheckMb,
        MaxEntryCount = MaxEntryCount,
        MaxNestedArchives = MaxNestedArchives,
        InspectNestedArchivesDepth = InspectNestedArchivesDepth,
        BlockPathTraversal = BlockPathTraversal,
        RuntimeSizeGuardEnabled = RuntimeSizeGuardEnabled
    };
}

public sealed class ZipBombTrigger
{
    public string RuleName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public ZipBombRiskLevel Severity { get; set; }
    public string ObservedValue { get; set; } = string.Empty;
    public string ThresholdValue { get; set; } = string.Empty;
}

public sealed class ZipBombOffendingEntry
{
    public string Path { get; set; } = string.Empty;
    public long UncompressedBytes { get; set; }
    public long PackedBytes { get; set; }
    public double Ratio { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public sealed class ZipBombReport
{
    public string ArchivePath { get; set; } = string.Empty;
    public bool IsSuspicious => Triggers.Count > 0;
    public ZipBombRiskLevel RiskLevel { get; set; } = ZipBombRiskLevel.Safe;
    public string Summary { get; set; } = "Archive passed all Zip Bomb safety checks.";
    public bool IsRuntimeTrigger { get; set; }
    public long PhysicalArchiveBytes { get; set; }
    public long DeclaredUncompressedBytes { get; set; }
    public long DeclaredPackedBytes { get; set; }
    public long RuntimeBytesWritten { get; set; }
    public double OverallCompressionRatio { get; set; }
    public double PeakEntryRatio { get; set; }
    public int TotalEntryCount { get; set; }
    public int NestedArchiveCount { get; set; }
    public List<ZipBombTrigger> Triggers { get; set; } = [];
    public List<ZipBombOffendingEntry> TopOffendingEntries { get; set; } = [];
    public List<string> PathTraversalEntries { get; set; } = [];
    public List<string> NestedArchivePaths { get; set; } = [];
}
