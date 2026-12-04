using System.IO.Compression;
using MetroZip.Core.Engine;
using MetroZip.Core.Models;
using Xunit;

namespace MetroZip.Tests;

public sealed class ModernCodecsTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly ArchiveService _service;

    public ModernCodecsTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "MetroZip_ModernTests_" + Guid.NewGuid().ToString("N")[..8]);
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

    [Theory]
    [InlineData("tar.br", ".tar.br")]
    [InlineData("tar.zst", ".tar.zst")]
    [InlineData("tar.lz4", ".tar.lz4")]
    [InlineData("tar.gz", ".tar.gz")]
    public async Task ModernTarArchives_CreateInspectTestAndExtract_RoundTripsCleanly(string format, string ext)
    {
        string srcDir = Path.Combine(_tempRoot, $"src_{format.Replace('.', '_')}");
        Directory.CreateDirectory(Path.Combine(srcDir, "sub"));
        await File.WriteAllTextAsync(Path.Combine(srcDir, "hello.txt"), $"Payload for {format}");
        await File.WriteAllTextAsync(Path.Combine(srcDir, "sub", "nested.json"), "{\"ok\":true}");

        string archivePath = Path.Combine(_tempRoot, $"bundle_{format.Replace('.', '_')}{ext}");
        var createRes = await _service.CreateArchiveAsync(new CreateArchiveOptions
        {
            OutputPath = archivePath,
            InputPaths = [srcDir],
            Format = format,
            CompressionLevel = 5
        });

        Assert.True(createRes.Success, createRes.Message);
        Assert.True(File.Exists(archivePath));

        var (info, pwdReq, err) = await _service.InspectArchiveAsync(archivePath);
        Assert.False(pwdReq, err);
        Assert.NotNull(info);
        Assert.Equal(2, info!.FileCount);

        var testRes = await _service.TestArchiveAsync(archivePath);
        Assert.True(testRes.Success, testRes.Message);

        string outDir = Path.Combine(_tempRoot, $"out_{format.Replace('.', '_')}");
        var extractRes = await _service.ExtractAsync(
            new ExtractOptions { ArchivePath = archivePath, DestinationDirectory = outDir },
            new ZipBombSettings(),
            onZipBombDetected: _ => Task.FromResult(ZipBombDecision.Abort));

        Assert.True(extractRes.Success, extractRes.Message);
        string rootFolder = new DirectoryInfo(srcDir).Name;
        Assert.Equal($"Payload for {format}", await File.ReadAllTextAsync(Path.Combine(outDir, rootFolder, "hello.txt")));
        Assert.Equal("{\"ok\":true}", await File.ReadAllTextAsync(Path.Combine(outDir, rootFolder, "sub", "nested.json")));
    }

    [Theory]
    [InlineData("brotli", ".br")]
    [InlineData("zstd", ".zst")]
    [InlineData("lz4", ".lz4")]
    public async Task ModernSingleStreams_CreateInspectAndExtract_RoundTripsCleanly(string format, string ext)
    {
        string srcFile = Path.Combine(_tempRoot, $"data_{format}.txt");
        string expected = string.Join('\n', Enumerable.Repeat($"MetroZip {format} single stream test", 100));
        await File.WriteAllTextAsync(srcFile, expected);

        string archivePath = Path.Combine(_tempRoot, $"data_{format}.txt{ext}");
        var createRes = await _service.CreateArchiveAsync(new CreateArchiveOptions
        {
            OutputPath = archivePath,
            InputPaths = [srcFile],
            Format = format,
            CompressionLevel = 7
        });

        Assert.True(createRes.Success, createRes.Message);

        string outDir = Path.Combine(_tempRoot, $"out_single_{format}");
        var extractRes = await _service.ExtractAsync(
            new ExtractOptions { ArchivePath = archivePath, DestinationDirectory = outDir },
            new ZipBombSettings(),
            onZipBombDetected: null);

        Assert.True(extractRes.Success, extractRes.Message);
        string extractedText = await File.ReadAllTextAsync(Path.Combine(outDir, $"data_{format}.txt"));
        Assert.Equal(expected, extractedText);
    }

    [Fact]
    public async Task BrotliBomb_TriggersZipBombGuardAndAbortsWithoutWritingOutput()
    {
        string bombBr = Path.Combine(_tempRoot, "bomb.bin.br");
        await using (var fs = File.Create(bombBr))
        await using (var br = new BrotliStream(fs, CompressionLevel.SmallestSize))
        {
            byte[] zeros = new byte[1024 * 1024];
            for (int i = 0; i < 20; i++)
            {
                await br.WriteAsync(zeros);
            }
        }

        string outDir = Path.Combine(_tempRoot, "bomb_out");
        ZipBombReport? captured = null;

        var res = await _service.ExtractAsync(
            new ExtractOptions { ArchivePath = bombBr, DestinationDirectory = outDir },
            new ZipBombSettings { Enabled = true, MaxCompressionRatio = 100, MinUncompressedSizeForRatioCheckMb = 10 },
            onZipBombDetected: report =>
            {
                captured = report;
                return Task.FromResult(ZipBombDecision.Abort);
            });

        Assert.False(res.Success);
        Assert.True(res.AbortedByZipBombGuard);
        Assert.NotNull(captured);
        Assert.False(File.Exists(Path.Combine(outDir, "bomb.bin")));
    }

    [Fact]
    public async Task IsoImage_CreateInspectAndExtract_RoundTripsCleanly()
    {
        string srcDir = Path.Combine(_tempRoot, "iso_src");
        Directory.CreateDirectory(Path.Combine(srcDir, "docs"));
        await File.WriteAllTextAsync(Path.Combine(srcDir, "autorun.txt"), "MetroZip ISO Test");
        await File.WriteAllTextAsync(Path.Combine(srcDir, "docs", "Long File Name Guide.md"), "# ISO Joliet");

        string isoPath = Path.Combine(_tempRoot, "disc_test.iso");
        var createRes = await _service.CreateArchiveAsync(new CreateArchiveOptions
        {
            OutputPath = isoPath,
            InputPaths = [srcDir],
            Format = "iso",
            ExtraCliArguments = "-V=METRO_DISC"
        });

        Assert.True(createRes.Success, createRes.Message);
        Assert.True(File.Exists(isoPath));

        var (info, pwdReq, err) = await _service.InspectArchiveAsync(isoPath);
        Assert.False(pwdReq, err);
        Assert.NotNull(info);
        Assert.Contains(info!.Entries, e => e.FullPath.Contains("Long File Name Guide.md", StringComparison.OrdinalIgnoreCase));

        string outDir = Path.Combine(_tempRoot, "iso_out");
        var extractRes = await _service.ExtractAsync(
            new ExtractOptions { ArchivePath = isoPath, DestinationDirectory = outDir },
            new ZipBombSettings(),
            onZipBombDetected: null);

        Assert.True(extractRes.Success, extractRes.Message);
        Assert.Equal("MetroZip ISO Test", await File.ReadAllTextAsync(Path.Combine(outDir, "iso_src", "autorun.txt")));
        Assert.Equal("# ISO Joliet", await File.ReadAllTextAsync(Path.Combine(outDir, "iso_src", "docs", "Long File Name Guide.md")));
    }
}
