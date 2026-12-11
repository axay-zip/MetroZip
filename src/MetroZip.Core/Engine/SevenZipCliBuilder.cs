using System.Text;
using MetroZip.Core.Models;

namespace MetroZip.Core.Engine;

public static partial class SevenZipCliBuilder
{
    public static string QuoteArg(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        // Windows CreateProcess quoting for embedded quotes and trailing backslashes
        var sb = new StringBuilder();
        sb.Append('"');
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                sb.Append('\\', backslashes);
                backslashes = 0;
                sb.Append(c);
            }
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    public static string BuildListArguments(string archivePath, string? password = null)
    {
        var args = new List<string>
        {
            "l",
            "-slt",
            "-sccUTF-8",
            "-ba" // wait: without -ba we get header properties like Type, Physical Size, Solid! So keep header!
        };
        args.Remove("-ba");

        AddReadPasswordSwitch(args, password, embedSecret: false);
        args.Add(QuoteArg(archivePath));
        return string.Join(' ', args);
    }

    public static string BuildTestArguments(string archivePath, string? password = null)
    {
        var args = new List<string>
        {
            "t",
            "-bsp1",
            "-sccUTF-8",
            "-y",
            "-snz"
        };
        AddReadPasswordSwitch(args, password, embedSecret: false);
        args.Add(QuoteArg(archivePath));
        return string.Join(' ', args);
    }

    public static string BuildHashArguments(string filePath)
    {
        return $"h -scrcCRC32 -scrcSHA256 -scrcSHA1 -scrcBLAKE2sp -sccUTF-8 {QuoteArg(filePath)}";
    }

    public static string BuildExtractArguments(ExtractOptions options, string effectiveOutputDirectory, bool maskPassword = false)
    {
        var args = new List<string>
        {
            options.PathMode == ExtractPathMode.FlattenPaths ? "e" : "x",
            "-bsp1",
            "-sccUTF-8",
            "-y",
            "-snz"
        };

        args.Add(options.OverwriteMode switch
        {
            OverwriteMode.OverwriteAll => "-aoa",
            OverwriteMode.SkipExisting => "-aos",
            OverwriteMode.RenameExtracted => "-aou",
            OverwriteMode.RenameExisting => "-aot",
            _ => "-aoa"
        });

        AddReadPasswordSwitch(args, options.Password, embedSecret: false, maskPassword: maskPassword);

        if (!string.IsNullOrWhiteSpace(effectiveOutputDirectory))
        {
            args.Add(QuoteArg($"-o{effectiveOutputDirectory}"));
        }

        string extraExtract = SanitizeExtraArguments(options.ExtraCliArguments);
        if (!string.IsNullOrEmpty(extraExtract))
        {
            args.Add(extraExtract);
        }

        args.Add(QuoteArg(options.ArchivePath));

        if (options.SelectedPaths.Count > 0)
        {
            foreach (string path in options.SelectedPaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    args.Add(QuoteArg(path));
                }
            }
        }

        return string.Join(' ', args);
    }

    public static string BuildCreateArguments(CreateArchiveOptions options, string sfxPath = "", bool maskPassword = false, string? listFilePath = null)
    {
        var formatSpec = ArchiveFormatCatalog.GetCreateFormat(options.Format);
        string command = options.UpdateMode == ArchiveUpdateMode.AddAndReplace ? "a" : "u";

        var args = new List<string>
        {
            command,
            $"-t{formatSpec.SevenZipTypeFlag}",
            "-bsp1",
            "-sccUTF-8",
            "-scsUTF-8",
            "-y",
            $"-mx={Math.Clamp(options.CompressionLevel, 0, 9)}"
        };

        if (!string.IsNullOrWhiteSpace(options.Method) &&
            !string.Equals(options.Method, "Default", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(formatSpec.Id, "7z", StringComparison.OrdinalIgnoreCase))
            {
                args.Add($"-m0={options.Method}");
            }
            else if (string.Equals(formatSpec.Id, "zip", StringComparison.OrdinalIgnoreCase))
            {
                args.Add($"-mm={options.Method}");
            }
            else if (string.Equals(formatSpec.Id, "wim", StringComparison.OrdinalIgnoreCase))
            {
                args.Add($"-mm={options.Method}");
            }
        }

        if (!string.IsNullOrWhiteSpace(options.DictionarySize) &&
            !string.Equals(options.DictionarySize, "Default", StringComparison.OrdinalIgnoreCase))
        {
            args.Add($"-md={options.DictionarySize.ToLowerInvariant()}");
        }

        if (!string.IsNullOrWhiteSpace(options.WordSize) &&
            !string.Equals(options.WordSize, "Default", StringComparison.OrdinalIgnoreCase))
        {
            args.Add($"-mfb={options.WordSize}");
        }

        if (formatSpec.SupportsSolid &&
            !string.IsNullOrWhiteSpace(options.SolidBlockSize) &&
            !string.Equals(options.SolidBlockSize, "Default", StringComparison.OrdinalIgnoreCase))
        {
            if (options.SolidBlockSize.StartsWith("Non-solid", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("-ms=off");
            }
            else if (options.SolidBlockSize.StartsWith("Solid", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("-ms=on");
            }
            else
            {
                args.Add($"-ms={options.SolidBlockSize.ToLowerInvariant()}");
            }
        }

        if (options.Threads > 0 && !string.Equals(formatSpec.Id, "tar", StringComparison.OrdinalIgnoreCase))
        {
            args.Add($"-mmt={options.Threads}");
        }

        string normalizedVolume = NormalizeVolumeToken(options.VolumeSize);
        if (!string.IsNullOrEmpty(normalizedVolume))
        {
            args.Add($"-v{normalizedVolume}");
        }

        if (formatSpec.SupportsEncryption && !string.IsNullOrEmpty(options.Password))
        {
            args.Add(maskPassword ? "-p***" : QuoteArg("-p" + options.Password));

            if (string.Equals(formatSpec.Id, "zip", StringComparison.OrdinalIgnoreCase))
            {
                args.Add(options.EncryptionMethod == EncryptionAlgorithm.Aes256 ? "-mem=AES256" : "-mem=ZipCrypto");
            }

            if (formatSpec.SupportsHeaderEncryption && options.EncryptHeaders)
            {
                args.Add("-mhe=on");
            }
        }

        if (formatSpec.SupportsSfx && options.CreateSfx)
        {
            if (!string.IsNullOrWhiteSpace(sfxPath) && File.Exists(sfxPath))
            {
                args.Add(QuoteArg($"-sfx{sfxPath}"));
            }
            else
            {
                args.Add("-sfx");
            }
        }

        switch (options.UpdateMode)
        {
            case ArchiveUpdateMode.UpdateAndAdd:
                args.Add("-u- -up1q2r2x1y2z1w2");
                break;
            case ArchiveUpdateMode.FreshenExisting:
                args.Add("-u- -up0q0r2x0y2z0w2");
                break;
            case ArchiveUpdateMode.Synchronize:
                args.Add("-u- -up1q0r2x1y2z0w2");
                break;
        }

        if (options.DeleteSourceFiles)
        {
            args.Add("-sdel");
        }

        if (options.StoreSymLinks)
        {
            args.Add("-snl");
        }

        if (options.StoreNtfsStreams)
        {
            args.Add("-sns");
        }

        if (options.PreserveFullPaths)
        {
            args.Add("-spf");
        }

        string extraCreate = SanitizeExtraArguments(options.ExtraCliArguments);
        if (!string.IsNullOrEmpty(extraCreate))
        {
            args.Add(extraCreate);
        }

        args.Add(QuoteArg(options.OutputPath));

        if (!string.IsNullOrWhiteSpace(listFilePath))
        {
            args.Add(QuoteArg($"@{listFilePath}"));
        }
        else
        {
            foreach (string input in options.InputPaths)
            {
                if (!string.IsNullOrWhiteSpace(input))
                {
                    args.Add(QuoteArg(input));
                }
            }
        }

        return string.Join(' ', args);
    }

    public static string BuildDeleteEntriesArguments(string archivePath, IEnumerable<string> entryPaths, string? password = null)
    {
        var args = new List<string>
        {
            "d",
            "-sccUTF-8",
            "-y"
        };
        AddReadPasswordSwitch(args, password, embedSecret: false);
        args.Add(QuoteArg(archivePath));
        foreach (string p in entryPaths)
        {
            if (!string.IsNullOrWhiteSpace(p)) args.Add(QuoteArg(p));
        }
        return string.Join(' ', args);
    }

    public static string NormalizeVolumeToken(string? volumeSize)
    {
        if (string.IsNullOrWhiteSpace(volumeSize)) return string.Empty;
        string trimmed = volumeSize.Trim();
        int spaceIdx = trimmed.IndexOf(' ');
        if (spaceIdx > 0)
        {
            trimmed = trimmed[..spaceIdx];
        }
        return trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Read commands (list, test, extract, delete) never place the secret in the
    /// argument string. The process runner writes it to stdin, which 7-Zip reads
    /// when the archive asks for a password. Create still needs -p on the command
    /// line because 7-Zip does not prompt while compressing.
    /// </summary>
    private static void AddReadPasswordSwitch(List<string> args, string? password, bool embedSecret, bool maskPassword = false)
    {
        if (string.IsNullOrEmpty(password))
        {
            args.Add("-p-");
            return;
        }

        if (maskPassword)
        {
            args.Add("-p***");
            return;
        }

        if (embedSecret)
        {
            args.Add(QuoteArg("-p" + password));
        }
    }

    public static string SanitizeExtraArguments(string? extra)
    {
        if (string.IsNullOrWhiteSpace(extra)) return string.Empty;
        string flat = extra.Replace('\r', ' ').Replace('\n', ' ');
        flat = SpfSwitch().Replace(flat, " ");
        return string.Join(' ', flat.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"-spf2?(?=\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex SpfSwitch();
}
