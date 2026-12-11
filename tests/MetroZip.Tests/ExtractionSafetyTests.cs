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

    [Fact]
    public void MarkOfTheWeb_CopiesZoneIdentifier()
    {
        string root = Path.Combine(Path.GetTempPath(), "metrozip-motw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string archive = Path.Combine(root, "bundle.zip");
            string dest = Path.Combine(root, "out");
            Directory.CreateDirectory(dest);
            File.WriteAllText(archive, "zip");
            File.WriteAllText(archive + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            string extracted = Path.Combine(dest, "readme.txt");
            File.WriteAllText(extracted, "hi");

            int copied = MarkOfTheWeb.Propagate(archive, dest);

            Assert.Equal(1, copied);
            Assert.Contains("ZoneId=3", File.ReadAllText(extracted + ":Zone.Identifier"));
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
