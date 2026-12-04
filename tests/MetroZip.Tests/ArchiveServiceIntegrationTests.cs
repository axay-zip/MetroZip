using System.IO.Compression;
using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using Xunit;

namespace MetroZip.Tests;

public sealed class ArchiveServiceIntegrationTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly ArchiveService _service;

    public ArchiveServiceIntegrationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "MetroZip_Tests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
        _service = new ArchiveService();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true);
        }
        catch { /* ignore */ }
    }

    [Fact]
    public async Task CreateInspectTestExtract_Encrypted7zArchive_EndToEnd()
    {
        Assert.True(_service.GetEngineInfo().Found, "Bundled 7z.exe should be resolved.");

        string srcDir = Path.Combine(_tempRoot, "source");
        Directory.CreateDirectory(srcDir);
        string sampleFile = Path.Combine(srcDir, "hello.txt");
        await File.WriteAllTextAsync(sampleFile, "MetroZip End-to-End Encrypted 7z Payload!");

        string archivePath = Path.Combine(_tempRoot, "secret.7z");
        var createOpts = new CreateArchiveOptions
        {
            OutputPath = archivePath,
            InputPaths = [sampleFile],
            Format = "7z",
            CompressionLevel = 7,
            Method = "LZMA2",
            Password = "MyStrongPassword123",
            EncryptHeaders = true
        };

        var createResult = await _service.CreateArchiveAsync(createOpts);
        Assert.True(createResult.Success, createResult.Message);
        Assert.True(File.Exists(archivePath));

        // Listing without password should report PasswordRequired because -mhe=on encrypted headers
        var (noPwdInfo, pwdRequired, _) = await _service.InspectArchiveAsync(archivePath);
        Assert.Null(noPwdInfo);
        Assert.True(pwdRequired);

        // Listing with correct password succeeds
        var (info, pwdReqWithPwd, err) = await _service.InspectArchiveAsync(archivePath, "MyStrongPassword123");
        Assert.False(pwdReqWithPwd, err);
        Assert.NotNull(info);
        Assert.Single(info!.Entries);

        // Test integrity
        var testRes = await _service.TestArchiveAsync(archivePath, "MyStrongPassword123");
        Assert.True(testRes.Success, testRes.Message);

        // Extract and verify content
        string extractDir = Path.Combine(_tempRoot, "extracted");
        var extractRes = await _service.ExtractAsync(
            new ExtractOptions
            {
                ArchivePath = archivePath,
                DestinationDirectory = extractDir,
                Password = "MyStrongPassword123"
            },
            new ZipBombSettings(),
            onZipBombDetected: _ => Task.FromResult(ZipBombDecision.Abort));

        Assert.True(extractRes.Success, extractRes.Message);
        string extractedContent = await File.ReadAllTextAsync(Path.Combine(extractDir, "hello.txt"));
        Assert.Equal("MetroZip End-to-End Encrypted 7z Payload!", extractedContent);
    }

    [Fact]
    public async Task RealMiniZipBomb_TriggersDialogAndAbortsBeforeExtractingAnything()
    {
        // Create a harmless 25 MB zero-filled file compressed to ~25 KB (~1000:1 ratio)
        string bombZip = Path.Combine(_tempRoot, "mini_bomb.zip");
        using (var zip = ZipFile.Open(bombZip, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("25mb_zeros.bin", CompressionLevel.SmallestSize);
            await using var s = entry.Open();
            byte[] zeros = new byte[1024 * 1024];
            for (int i = 0; i < 25; i++)
            {
                await s.WriteAsync(zeros);
            }
        }

        string destAbort = Path.Combine(_tempRoot, "dest_abort");
        ZipBombReport? capturedReport = null;

        var abortedResult = await _service.ExtractAsync(
            new ExtractOptions { ArchivePath = bombZip, DestinationDirectory = destAbort },
            new ZipBombSettings { Enabled = true, MaxCompressionRatio = 100, MinUncompressedSizeForRatioCheckMb = 10 },
            onZipBombDetected: report =>
            {
                capturedReport = report;
                return Task.FromResult(ZipBombDecision.Abort);
            });

        Assert.False(abortedResult.Success);
        Assert.True(abortedResult.AbortedByZipBombGuard);
        Assert.NotNull(capturedReport);
        Assert.True(capturedReport!.OverallCompressionRatio > 500);
        Assert.False(Directory.Exists(destAbort), "Aborted extraction must not write extracted files.");

        // Now verify user override lets extraction proceed cleanly
        string destOverride = Path.Combine(_tempRoot, "dest_override");
        var overrideResult = await _service.ExtractAsync(
            new ExtractOptions { ArchivePath = bombZip, DestinationDirectory = destOverride },
            new ZipBombSettings { Enabled = true, MaxCompressionRatio = 100, MinUncompressedSizeForRatioCheckMb = 10 },
            onZipBombDetected: _ => Task.FromResult(ZipBombDecision.ContinueBypassAllLimits));

        Assert.True(overrideResult.Success, overrideResult.Message);
        Assert.True(File.Exists(Path.Combine(destOverride, "25mb_zeros.bin")));
    }

    [Fact]
    public async Task SmartRootStrip_AvoidsRedundantDoubleRootFolder()
    {
        string srcRoot = Path.Combine(_tempRoot, "MyProject");
        Directory.CreateDirectory(srcRoot);
        await File.WriteAllTextAsync(Path.Combine(srcRoot, "readme.md"), "hello");

        string zipPath = Path.Combine(_tempRoot, "MyProject.zip");
        var createRes = await _service.CreateArchiveAsync(new CreateArchiveOptions
        {
            OutputPath = zipPath,
            InputPaths = [srcRoot],
            Format = "zip"
        });
        Assert.True(createRes.Success, createRes.Message);

        string destDir = Path.Combine(_tempRoot, "MyProject_Extracted");
        var extractRes = await _service.ExtractAsync(
            new ExtractOptions
            {
                ArchivePath = zipPath,
                DestinationDirectory = destDir,
                PathMode = ExtractPathMode.SmartRootStrip
            },
            new ZipBombSettings(),
            onZipBombDetected: null);

        Assert.True(extractRes.Success, extractRes.Message);
        // Should lift MyProject/readme.md directly into destDir/readme.md instead of destDir/MyProject/readme.md!
        Assert.True(File.Exists(Path.Combine(destDir, "readme.md")));
    }
}
