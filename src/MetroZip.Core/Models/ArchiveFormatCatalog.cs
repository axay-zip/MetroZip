namespace MetroZip.Core.Models;

public sealed record ArchiveFormatSpec(
    string Id,
    string Extension,
    string DisplayName,
    string SevenZipTypeFlag,
    string[] SupportedMethods,
    string[] DictionarySizes,
    string[] WordSizes,
    bool SupportsSolid,
    bool SupportsEncryption,
    bool SupportsHeaderEncryption,
    bool SupportsSfx,
    bool SingleFileOnly);

public static class ArchiveFormatCatalog
{
    public static IReadOnlyList<ArchiveFormatSpec> CreateFormats { get; } =
    [
        new(
            Id: "7z",
            Extension: ".7z",
            DisplayName: "7z (LZMA2 / Brotli / Zstd / LZ4)",
            SevenZipTypeFlag: "7z",
            SupportedMethods: ["Default", "LZMA2", "LZMA", "FLZMA2", "ZSTD", "BROTLI", "LZ4", "LZ5", "LIZARD", "PPMd", "BZip2", "Deflate", "Copy"],
            DictionarySizes: ["Default", "64K", "256K", "1M", "4M", "16M", "32M", "64M", "128M", "256M", "512M", "1024M"],
            WordSizes: ["Default", "8", "12", "16", "24", "32", "48", "64", "96", "128", "192", "256", "273"],
            SupportsSolid: true,
            SupportsEncryption: true,
            SupportsHeaderEncryption: true,
            SupportsSfx: true,
            SingleFileOnly: false),
        new(
            Id: "zip",
            Extension: ".zip",
            DisplayName: "ZIP (Universal Compatibility)",
            SevenZipTypeFlag: "zip",
            SupportedMethods: ["Default", "Deflate", "Deflate64", "BZip2", "LZMA", "PPMd", "Copy"],
            DictionarySizes: ["Default", "32K", "64K", "1M", "4M", "16M"],
            WordSizes: ["Default", "8", "16", "32", "64", "128", "256", "258"],
            SupportsSolid: false,
            SupportsEncryption: true,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "tar.br",
            Extension: ".tar.br",
            DisplayName: "TAR.BR (TAR + Brotli Modern Archive)",
            SevenZipTypeFlag: "tar.br",
            SupportedMethods: ["Brotli"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "tar.zst",
            Extension: ".tar.zst",
            DisplayName: "TAR.ZST (TAR + Zstandard Modern Archive)",
            SevenZipTypeFlag: "tar.zst",
            SupportedMethods: ["Zstandard"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "tar.lz4",
            Extension: ".tar.lz4",
            DisplayName: "TAR.LZ4 (TAR + LZ4 Ultra-Fast Archive)",
            SevenZipTypeFlag: "tar.lz4",
            SupportedMethods: ["LZ4"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "tar.gz",
            Extension: ".tar.gz",
            DisplayName: "TAR.GZ (TAR + GZIP Archive)",
            SevenZipTypeFlag: "tar.gz",
            SupportedMethods: ["Deflate"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "tar",
            Extension: ".tar",
            DisplayName: "TAR (POSIX / Unix Tape Archive)",
            SevenZipTypeFlag: "tar",
            SupportedMethods: ["Default", "Copy"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "wim",
            Extension: ".wim",
            DisplayName: "WIM (Windows Imaging Format)",
            SevenZipTypeFlag: "wim",
            SupportedMethods: ["Default", "LZX", "XPRESS", "LZMS", "Copy"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "iso",
            Extension: ".iso",
            DisplayName: "ISO (ISO-9660 / Joliet Disc Image)",
            SevenZipTypeFlag: "iso",
            SupportedMethods: ["ISO-9660 + Joliet"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: false),
        new(
            Id: "brotli",
            Extension: ".br",
            DisplayName: "Brotli (.br Single-File Stream)",
            SevenZipTypeFlag: "brotli",
            SupportedMethods: ["Brotli"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: true),
        new(
            Id: "zstd",
            Extension: ".zst",
            DisplayName: "Zstandard (.zst Single-File Stream)",
            SevenZipTypeFlag: "zstd",
            SupportedMethods: ["Zstandard"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: true),
        new(
            Id: "lz4",
            Extension: ".lz4",
            DisplayName: "LZ4 (.lz4 Single-File Stream)",
            SevenZipTypeFlag: "lz4",
            SupportedMethods: ["LZ4"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: true),
        new(
            Id: "gzip",
            Extension: ".gz",
            DisplayName: "GZIP (Single-Stream Compression)",
            SevenZipTypeFlag: "gzip",
            SupportedMethods: ["Default", "Deflate"],
            DictionarySizes: ["Default"],
            WordSizes: ["Default", "32", "64", "128", "258"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: true),
        new(
            Id: "bzip2",
            Extension: ".bz2",
            DisplayName: "BZIP2 (Burrows-Wheeler Stream)",
            SevenZipTypeFlag: "bzip2",
            SupportedMethods: ["Default", "BZip2"],
            DictionarySizes: ["Default", "100K", "300K", "500K", "700K", "900K"],
            WordSizes: ["Default"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: true),
        new(
            Id: "xz",
            Extension: ".xz",
            DisplayName: "XZ (LZMA2 Stream)",
            SevenZipTypeFlag: "xz",
            SupportedMethods: ["Default", "LZMA2"],
            DictionarySizes: ["Default", "256K", "1M", "4M", "16M", "32M", "64M"],
            WordSizes: ["Default", "16", "32", "64", "128", "273"],
            SupportsSolid: false,
            SupportsEncryption: false,
            SupportsHeaderEncryption: false,
            SupportsSfx: false,
            SingleFileOnly: true)
    ];

    public static IReadOnlyList<(int Level, string Label)> CompressionLevels { get; } =
    [
        (0, "0 - Store (No compression)"),
        (1, "1 - Fastest"),
        (3, "3 - Fast"),
        (5, "5 - Normal"),
        (7, "7 - Maximum"),
        (9, "9 - Ultra")
    ];

    public static IReadOnlyList<string> SolidBlockSizes { get; } =
    [
        "Default", "Non-solid (off)", "1M", "16M", "64M", "256M", "1G", "4G", "Solid (on)"
    ];

    public static IReadOnlyList<string> VolumePresets { get; } =
    [
        "", "1457664 (1.44M Floppy)", "10M", "50M", "100M", "250M", "700M (CD)", "4092M (FAT32)", "4480M (DVD)"
    ];

    public static HashSet<string> SupportedArchiveExtensions { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ".7z", ".zip", ".zipx", ".rar", ".r00", ".tar", ".gz", ".gzip", ".tgz", ".tpz",
        ".bz2", ".bzip2", ".tbz", ".tbz2", ".xz", ".txz", ".zst", ".zstd", ".tzst",
        ".br", ".brotli", ".tbr", ".lz4", ".tlz4", ".lz5", ".lizard", ".lz", ".tlz",
        ".lzma", ".lzma86", ".wim", ".swm", ".esd", ".ppkg", ".iso", ".udf", ".img",
        ".cab", ".chm", ".cpio", ".deb", ".udeb", ".rpm", ".dmg", ".hfs", ".hfsx",
        ".ext", ".ext2", ".ext3", ".ext4", ".ntfs", ".fat", ".vhdx", ".avhdx", ".vhd",
        ".vmdk", ".vdi", ".qcow", ".qcow2", ".squashfs", ".cramfs", ".nsis", ".msi",
        ".msp", ".msm", ".arj", ".lzh", ".lha", ".xar", ".pkg", ".xip", ".apk", ".jar",
        ".war", ".ear", ".xpi", ".epub", ".ipa", ".appx", ".msix", ".z", ".taz",
        ".001", ".crx", ".cbz", ".cbr", ".cb7", ".cbt"
    };

    public static bool IsArchiveFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && SupportedArchiveExtensions.Contains(ext);
    }

    public static ArchiveFormatSpec GetCreateFormat(string formatId)
    {
        return CreateFormats.FirstOrDefault(f =>
                   string.Equals(f.Id, formatId, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(f.Extension.TrimStart('.'), formatId, StringComparison.OrdinalIgnoreCase))
               ?? CreateFormats[0];
    }

    public static string BuildOpenFileFilter()
    {
        return "All Supported Archives|*.7z;*.zip;*.rar;*.tar;*.gz;*.tgz;*.bz2;*.tbz2;*.xz;*.txz;*.zst;*.zstd;*.tzst;*.br;*.tbr;*.lz4;*.tlz4;*.lz;*.tlz;*.wim;*.esd;*.iso;*.cab;*.msi;*.deb;*.rpm;*.dmg;*.vhdx;*.vhd;*.vmdk;*.apk;*.jar;*.zipx;*.001|" +
               "Modern Codecs (Brotli / Zstd / LZ4 / LZip / XZ)|*.br;*.tbr;*.zst;*.zstd;*.tzst;*.lz4;*.tlz4;*.lz;*.tlz;*.xz;*.txz|" +
               "7z & ZIP Archives|*.7z;*.zip;*.zipx;*.jar;*.apk;*.cbz|" +
               "RAR Archives|*.rar;*.r00;*.cbr|" +
               "Unix / Compressed Streams|*.tar;*.gz;*.tgz;*.bz2;*.tbz2;*.xz;*.txz;*.lzma|" +
               "Disk Images & Installers|*.iso;*.wim;*.esd;*.swm;*.vhd;*.vhdx;*.vmdk;*.vdi;*.qcow2;*.img;*.dmg;*.cab;*.msi;*.nsis;*.deb;*.rpm|" +
               "All Files (*.*)|*.*";
    }
}
