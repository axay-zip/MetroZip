using System.Globalization;
using System.Text.RegularExpressions;
using MetroZip.Core.Models;

namespace MetroZip.Core.Engine;

public static partial class SevenZipCliParser
{
    [GeneratedRegex(@"^\s*(\d{1,3})%(?:\s+(\d+)\s+-\s+|\s+-\s+|\s+)?(.*)$")]
    private static partial Regex ProgressRegex();

    public static ArchiveInfo ParseListOutput(string archivePath, string stdout, string engineName = "7-Zip")
    {
        var info = new ArchiveInfo
        {
            FilePath = archivePath,
            EngineUsed = engineName
        };

        if (File.Exists(archivePath))
        {
            info.PhysicalSize = new FileInfo(archivePath).Length;
        }

        if (string.IsNullOrWhiteSpace(stdout))
        {
            return info;
        }

        string[] lines = stdout.Replace("\r\n", "\n").Split('\n');
        bool inEntriesSection = false;
        Dictionary<string, string>? currentBlock = null;

        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd();

            if (!inEntriesSection)
            {
                if (line == "----------")
                {
                    inEntriesSection = true;
                    currentBlock = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }

                int eq = line.IndexOf(" = ", StringComparison.Ordinal);
                if (eq > 0)
                {
                    string key = line[..eq].Trim();
                    string val = line[(eq + 3)..].Trim();
                    info.RawProperties[key] = val;

                    switch (key)
                    {
                        case "Type":
                            info.ArchiveType = val;
                            break;
                        case "Physical Size":
                            if (long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out long phys))
                                info.PhysicalSize = phys;
                            break;
                        case "Solid":
                            info.IsSolid = val == "+";
                            break;
                        case "Headers Size":
                            break;
                    }
                }
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                if (currentBlock is { Count: > 0 })
                {
                    AddParsedEntry(info, currentBlock);
                    currentBlock = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
                continue;
            }

            int idx = line.IndexOf(" = ", StringComparison.Ordinal);
            if (idx > 0 && currentBlock is not null)
            {
                string key = line[..idx].Trim();
                string val = line[(idx + 3)..].Trim();
                currentBlock[key] = val;
            }
        }

        if (currentBlock is { Count: > 0 })
        {
            AddParsedEntry(info, currentBlock);
        }

        return info;
    }

    private static void AddParsedEntry(ArchiveInfo info, Dictionary<string, string> block)
    {
        if (!block.TryGetValue("Path", out string? path) || string.IsNullOrEmpty(path))
        {
            return;
        }

        string normalizedPath = path.Replace('\\', '/');
        bool isFolder = block.TryGetValue("Folder", out string? folderFlag) && folderFlag == "+";
        if (!isFolder && block.TryGetValue("Attributes", out string? attrs) && attrs.StartsWith('D'))
        {
            isFolder = true;
        }

        long size = 0;
        if (block.TryGetValue("Size", out string? sizeStr))
        {
            long.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
        }

        long packedSize = 0;
        if (block.TryGetValue("Packed Size", out string? packedStr))
        {
            long.TryParse(packedStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out packedSize);
        }

        DateTime? modified = null;
        if (block.TryGetValue("Modified", out string? modStr) &&
            DateTime.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
        {
            modified = dt;
        }

        bool encrypted = block.TryGetValue("Encrypted", out string? enc) && enc == "+";
        if (encrypted)
        {
            info.IsEncrypted = true;
        }

        string cleanPath = normalizedPath.TrimEnd('/');
        int slashIdx = cleanPath.LastIndexOf('/');
        string name = slashIdx >= 0 ? cleanPath[(slashIdx + 1)..] : cleanPath;
        string dirPath = slashIdx >= 0 ? cleanPath[..slashIdx] : string.Empty;

        var entry = new ArchiveEntry
        {
            FullPath = normalizedPath,
            Name = name,
            DirectoryPath = dirPath,
            Size = size,
            PackedSize = packedSize,
            IsDirectory = isFolder,
            LastModified = modified,
            Attributes = block.GetValueOrDefault("Attributes", string.Empty),
            Method = block.GetValueOrDefault("Method", string.Empty),
            IsEncrypted = encrypted,
            Crc = block.GetValueOrDefault("CRC", string.Empty),
            Block = block.GetValueOrDefault("Block", string.Empty)
        };

        info.Entries.Add(entry);
        if (isFolder)
        {
            info.FolderCount++;
        }
        else
        {
            info.FileCount++;
            info.TotalUncompressedSize += size;
            info.TotalPackedSize += packedSize;
        }
    }

    public static bool TryParseProgressLine(string line, out double percentage, out string currentFile)
    {
        return TryParseProgressLine(line, out percentage, out currentFile, out _);
    }

    public static bool TryParseProgressLine(string line, out double percentage, out string currentFile, out long bytesProcessed)
    {
        percentage = 0;
        currentFile = string.Empty;
        bytesProcessed = 0;
        if (string.IsNullOrWhiteSpace(line)) return false;

        var match = ProgressRegex().Match(line);
        if (!match.Success) return false;

        if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out percentage))
        {
            percentage = Math.Clamp(percentage, 0, 100);
            if (long.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes))
            {
                bytesProcessed = bytes;
            }
            currentFile = match.Groups[3].Value.Trim();
            return true;
        }

        return false;
    }

    public static bool IsPasswordError(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        return output.Contains("Wrong password", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("Can not open encrypted archive", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("Cannot open encrypted archive", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("Enter password", StringComparison.OrdinalIgnoreCase);
    }
}
