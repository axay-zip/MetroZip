using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using MetroZip.Core.Services;
using Xunit;

namespace MetroZip.Tests;

public sealed class SevenZipCliTests
{
    [Fact]
    public void ParseListOutput_ParsesSolidEncryptedAndNormalEntries()
    {
        const string sampleOutput = """
            7-Zip 26.02 (x64) : Copyright (c) 1999-2026 Igor Pavlov

            Listing archive: test.7z

            --
            Path = test.7z
            Type = 7z
            Physical Size = 12345
            Headers Size = 200
            Method = LZMA2:24
            Solid = +
            Blocks = 1

            ----------
            Path = src
            Folder = +
            Size = 0
            Packed Size = 0
            Modified = 2026-12-04 12:00:00
            Attributes = D

            Path = src\main.cs
            Size = 4096
            Packed Size = 1200
            Modified = 2026-12-04 12:01:00
            Attributes = A
            Encrypted = +
            Method = LZMA2:24 7zAES:19

            Path = src\helper.cs
            Size = 2048
            Packed Size = 
            Modified = 2026-12-04 12:02:00
            Attributes = A
            Encrypted = +
            Method = LZMA2:24 7zAES:19
            """;

        var info = SevenZipCliParser.ParseListOutput("test.7z", sampleOutput);

        Assert.Equal("7z", info.ArchiveType);
        Assert.Equal(12345, info.PhysicalSize);
        Assert.True(info.IsSolid);
        Assert.True(info.IsEncrypted);
        Assert.Equal(1, info.FolderCount);
        Assert.Equal(2, info.FileCount);
        Assert.Equal(6144, info.TotalUncompressedSize);
        Assert.Equal(1200, info.TotalPackedSize);
        Assert.Equal("src/main.cs", info.Entries[1].FullPath);
        Assert.Equal("helper.cs", info.Entries[2].Name);
    }

    [Fact]
    public void BuildCreateArguments_IncludesAllMaximumLibertyFlagsAndMasksPassword()
    {
        var opts = new CreateArchiveOptions
        {
            OutputPath = @"D:\out\bundle.7z",
            InputPaths = [@"D:\src\folder"],
            Format = "7z",
            CompressionLevel = 9,
            Method = "LZMA2",
            DictionarySize = "64M",
            WordSize = "64",
            SolidBlockSize = "4G",
            Threads = 8,
            VolumeSize = "100M",
            Password = "SuperSecretPassword",
            EncryptHeaders = true,
            DeleteSourceFiles = true,
            StoreSymLinks = true,
            ExtraCliArguments = "-xr!*.tmp"
        };

        string preview = SevenZipCliBuilder.BuildCreateArguments(opts, maskPassword: true);
        string actual = SevenZipCliBuilder.BuildCreateArguments(opts, maskPassword: false);

        Assert.Contains("-t7z", preview);
        Assert.Contains("-mx=9", preview);
        Assert.Contains("-m0=LZMA2", preview);
        Assert.Contains("-md=64m", preview);
        Assert.Contains("-mfb=64", preview);
        Assert.Contains("-ms=4g", preview);
        Assert.Contains("-mmt=8", preview);
        Assert.Contains("-v100m", preview);
        Assert.Contains("-p***", preview);
        Assert.DoesNotContain("SuperSecretPassword", preview);
        Assert.DoesNotContain("SuperSecretPassword", actual);
        Assert.Contains(" -p ", actual);
        Assert.Contains("-mhe=on", preview);
        Assert.Contains("-sdel", preview);
        Assert.Contains("-snl", preview);
        Assert.Contains("-xr!*.tmp", preview);
    }

    [Fact]
    public void CommandLineOptions_ParsesContextMenuVerbsCorrectly()
    {
        var extractHere = CommandLineOptions.Parse(["--extract-here", @"D:\test\a.zip"]);
        Assert.Equal(ShellAction.ExtractHere, extractHere.Action);
        Assert.Single(extractHere.TargetPaths);

        var openFallback = CommandLineOptions.Parse([@"D:\test\a.7z"]);
        // When file doesn't exist on disk during unit test, positional falls back to CreateDialog unless --open is used
        var explicitOpen = CommandLineOptions.Parse(["--open", @"D:\test\a.7z"]);
        Assert.Equal(ShellAction.OpenArchive, explicitOpen.Action);

        var compress7z = CommandLineOptions.Parse(["--compress-7z", @"D:\a.txt", @"D:\b.txt"]);
        Assert.Equal(ShellAction.Compress7z, compress7z.Action);
        Assert.Equal(2, compress7z.TargetPaths.Count);
    }
}
