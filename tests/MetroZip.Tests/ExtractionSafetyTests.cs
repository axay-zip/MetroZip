using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using Xunit;

namespace MetroZip.Tests;

public sealed class ExtractionSafetyTests
{
    [Fact]
    public void PathGuard_RejectsSiblingPrefix()
    {
        string root = Path.Combine(Path.GetTempPath(), "metrozip-out");
        string sibling = Path.Combine(Path.GetTempPath(), "metrozip-out-evil", "file.txt");
        Assert.False(ExtractionPathGuard.IsContained(root, sibling));
    }

    [Fact]
    public void PathGuard_AllowsChild()
    {
        string root = Path.Combine(Path.GetTempPath(), "metrozip-out");
        string child = Path.Combine(root, "docs", "readme.txt");
        Assert.True(ExtractionPathGuard.IsContained(root, child));
    }

    [Fact]
    public void ListArguments_DoNotEmbedPassword()
    {
        string args = SevenZipCliBuilder.BuildListArguments(@"D:\secret.7z", "SuperSecretPassword");
        Assert.DoesNotContain("SuperSecretPassword", args);
        Assert.DoesNotContain("-p-", args);
    }

    [Fact]
    public void ExtractArguments_StripAbsolutePathSwitch()
    {
        var options = new ExtractOptions
        {
            ArchivePath = @"D:\in.zip",
            Password = "pw",
            ExtraCliArguments = "-xr!*.tmp -spf"
        };
        string args = SevenZipCliBuilder.BuildExtractArguments(options, @"D:\out", maskPassword: true);
        Assert.Contains("-snz", args);
        Assert.Contains("-p***", args);
        Assert.Contains("-xr!*.tmp", args);
        Assert.DoesNotContain("-spf", args);
        Assert.DoesNotContain("pw", args);
    }

    [Theory]
    [InlineData("notes.txt", true)]
    [InlineData("photos/cat.JPG", true)]
    [InlineData("setup.exe", false)]
    [InlineData("invoice.pdf.exe", false)]
    [InlineData("run.exe. ", false)]
    [InlineData("script.ps1", false)]
    [InlineData("page.html", false)]
    [InlineData("shortcut.lnk", false)]
    [InlineData("macro.docm", false)]
    [InlineData("README", false)]
    public void Preview_OpensOnlyPassiveFilesWithoutWarning(string name, bool expected) =>
        Assert.Equal(expected, PreviewSafety.OpensWithoutWarning(name));

    [Theory]
    [InlineData("bundle.zip")]
    [InlineData("bundle.tar.gz")]
    public async Task Extract_MarksExtractedFilesButNotExistingOnes(string archiveName)
    {
        string root = Path.Combine(Path.GetTempPath(), "metrozip-motw-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "src");
        string dest = Path.Combine(root, "out");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(dest);
        try
        {
            File.WriteAllText(Path.Combine(source, "readme.txt"), "hi");
            string archive = Path.Combine(root, archiveName);
            if (archiveName.EndsWith(".zip", StringComparison.Ordinal))
            {
                System.IO.Compression.ZipFile.CreateFromDirectory(source, archive);
            }
            else
            {
                await using var file = File.Create(archive);
                await using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest);
                await System.Formats.Tar.TarFile.CreateFromDirectoryAsync(source, gzip, includeBaseDirectory: false);
            }
            File.WriteAllText(archive + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            string mine = Path.Combine(dest, "mine.txt");
            File.WriteAllText(mine, "already here");

            var result = await new ArchiveService().ExtractAsync(
                new ExtractOptions { ArchivePath = archive, DestinationDirectory = dest },
                new ZipBombSettings(),
                onZipBombDetected: _ => Task.FromResult(ZipBombDecision.Abort));

            Assert.True(result.Success, result.Message);
            Assert.Contains("ZoneId=3", File.ReadAllText(Path.Combine(dest, "readme.txt") + ":Zone.Identifier"));
            Assert.False(File.Exists(mine + ":Zone.Identifier"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* temp cleanup */ }
        }
    }

    [Fact]
    public async Task EncryptedExtract_AcceptsNonAsciiPassword()
    {
        const string password = "pässwörd-पास \"q\"";
        string root = Path.Combine(Path.GetTempPath(), "metrozip-pw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string input = Path.Combine(root, "a.txt");
            File.WriteAllText(input, "secret text");
            string archive = Path.Combine(root, "a.7z");
            var service = new ArchiveService();
            var created = await service.CreateArchiveAsync(new CreateArchiveOptions
            {
                OutputPath = archive, InputPaths = [input], Format = "7z", Password = password, EncryptHeaders = true
            });
            Assert.True(created.Success, created.Message);

            string dest = Path.Combine(root, "out");
            var result = await service.ExtractAsync(
                new ExtractOptions { ArchivePath = archive, DestinationDirectory = dest, Password = password },
                new ZipBombSettings(),
                onZipBombDetected: _ => Task.FromResult(ZipBombDecision.Abort));
            Assert.True(result.Success, result.Message);
            Assert.Equal("secret text", File.ReadAllText(Path.Combine(dest, "a.txt")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* temp cleanup */ }
        }
    }

    [Fact]
    public void ProgressLine_CapturesByteCount()
    {
        bool ok = SevenZipCliParser.TryParseProgressLine(" 15% 4096 - readme.txt", out double pct, out string file, out long bytes);
        Assert.True(ok);
        Assert.Equal(15, pct);
        Assert.Equal(4096, bytes);
        Assert.Equal("readme.txt", file);
    }
}
