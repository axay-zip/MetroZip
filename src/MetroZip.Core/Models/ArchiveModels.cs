using System.Globalization;

namespace MetroZip.Core.Models;

public sealed class ArchiveEntry
{
    public string FullPath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public long Size { get; set; }
    public long PackedSize { get; set; }
    public bool IsDirectory { get; set; }
    public DateTime? LastModified { get; set; }
    public string Attributes { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public bool IsEncrypted { get; set; }
    public string Crc { get; set; } = string.Empty;
    public string Block { get; set; } = string.Empty;

    public double CompressionRatio =>
        IsDirectory || PackedSize <= 0 || Size <= 0
            ? 0
            : (double)Size / PackedSize;

    public double SpaceSavingsPercent =>
        IsDirectory || Size <= 0 || PackedSize <= 0
            ? 0
            : Math.Clamp((1.0 - (double)PackedSize / Size) * 100.0, -999.0, 100.0);

    public string FormattedSize => IsDirectory ? "<DIR>" : FormatBytes(Size);
    public string FormattedPackedSize => IsDirectory || PackedSize <= 0 ? "-" : FormatBytes(PackedSize);
    public string FormattedRatio =>
        IsDirectory || PackedSize <= 0 || Size <= 0
            ? "-"
            : $"{CompressionRatio:0.##}x ({SpaceSavingsPercent:0.#}%)";
    public string FormattedModified => LastModified?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "-";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] suffixes = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes;
        int idx = 0;
        while (value >= 1024.0 && idx < suffixes.Length - 1)
        {
            value /= 1024.0;
            idx++;
        }
        return idx == 0 ? $"{bytes} B" : $"{value:0.##} {suffixes[idx]}";
    }
}

public sealed class ArchiveInfo
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName => Path.GetFileName(FilePath);
    public string ArchiveType { get; set; } = string.Empty;
    public long PhysicalSize { get; set; }
    public long TotalUncompressedSize { get; set; }
    public long TotalPackedSize { get; set; }
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public int EntryCount => Entries.Count;
    public bool IsSolid { get; set; }
    public bool IsEncrypted { get; set; }
    public bool HasEncryptedHeaders { get; set; }
    public string EngineUsed { get; set; } = "7-Zip";
    public List<ArchiveEntry> Entries { get; set; } = [];
    public Dictionary<string, string> RawProperties { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public double OverallRatio
    {
        get
        {
            long denominator = PhysicalSize > 0 ? PhysicalSize : TotalPackedSize;
            if (denominator <= 0 || TotalUncompressedSize <= 0) return 0;
            return (double)TotalUncompressedSize / denominator;
        }
    }
}

public enum ArchiveUpdateMode
{
    AddAndReplace,
    UpdateAndAdd,
    FreshenExisting,
    Synchronize
}

public enum EncryptionAlgorithm
{
    Aes256,
    ZipCrypto
}

public sealed class CreateArchiveOptions
{
    public string OutputPath { get; set; } = string.Empty;
    public List<string> InputPaths { get; set; } = [];
    public string Format { get; set; } = "7z";
    public int CompressionLevel { get; set; } = 5;
    public string Method { get; set; } = "Default";
    public string DictionarySize { get; set; } = "Default";
    public string WordSize { get; set; } = "Default";
    public string SolidBlockSize { get; set; } = "Default";
    public int Threads { get; set; } = Environment.ProcessorCount;
    public string VolumeSize { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public EncryptionAlgorithm EncryptionMethod { get; set; } = EncryptionAlgorithm.Aes256;
    public bool EncryptHeaders { get; set; }
    public bool CreateSfx { get; set; }
    public bool DeleteSourceFiles { get; set; }
    public ArchiveUpdateMode UpdateMode { get; set; } = ArchiveUpdateMode.AddAndReplace;
    public bool StoreSymLinks { get; set; }
    public bool StoreNtfsStreams { get; set; }
    public bool PreserveFullPaths { get; set; }
    public string ExtraCliArguments { get; set; } = string.Empty;
}

public enum ExtractPathMode
{
    FullPaths,
    SmartRootStrip,
    FlattenPaths
}

public enum OverwriteMode
{
    OverwriteAll,
    SkipExisting,
    RenameExtracted,
    RenameExisting
}

public sealed class ExtractOptions
{
    public string ArchivePath { get; set; } = string.Empty;
    public string DestinationDirectory { get; set; } = string.Empty;
    public List<string> SelectedPaths { get; set; } = [];
    public ExtractPathMode PathMode { get; set; } = ExtractPathMode.FullPaths;
    public OverwriteMode OverwriteMode { get; set; } = OverwriteMode.OverwriteAll;
    public string Password { get; set; } = string.Empty;
    public bool PreserveTimestamps { get; set; } = true;
    public bool DeleteArchiveAfterExtract { get; set; }
    public bool OpenDestinationAfterExtract { get; set; }
    public bool BypassZipBombGuard { get; set; }
    public bool BypassRuntimeSizeLimit { get; set; }
    public string ExtraCliArguments { get; set; } = string.Empty;
}

public sealed class OperationProgress
{
    public double Percentage { get; set; }
    public string CurrentFile { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
    public long BytesProcessed { get; set; }
    public bool IsIndeterminate { get; set; }
}

public sealed class OperationResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string StandardOutput { get; set; } = string.Empty;
    public string StandardError { get; set; } = string.Empty;
    public bool AbortedByZipBombGuard { get; set; }
    public bool AbortedByUser { get; set; }
    public bool PasswordRequired { get; set; }
    public ZipBombReport? ZipBombReport { get; set; }
}

public sealed class ArchiveHashEntry
{
    public string FileName { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Crc32 { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string Sha1 { get; set; } = string.Empty;
    public string Md5 { get; set; } = string.Empty;
    public string Blake2sp { get; set; } = string.Empty;
}
