using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace MetroZip.Installer;

public sealed class DependencyStatus
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string SourceAndLicense { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
    public bool IsInstalled { get; set; }
    public bool IsOptional { get; set; }
    public bool SelectedForInstall { get; set; }
}

public static class DependencyManager
{
    public const string SevenZipZstdCodecsUrl =
        "https://github.com/mcmilk/7-Zip-zstd/releases/download/v26.05-v1.5.7-R1/Codecs-x64.7z";

    public static List<DependencyStatus> InspectDependencies(string targetInstallDir)
    {
        bool hasDotNet10 = IsDotNet10DesktopInstalled();
        bool hasWinget = FindWingetPath() is not null;
        string codecsDir = Path.Combine(targetInstallDir, "Engine", "Codecs");
        bool hasCodecs = File.Exists(Path.Combine(codecsDir, "brotli.dll")) &&
                         File.Exists(Path.Combine(codecsDir, "zstd.dll")) &&
                         File.Exists(Path.Combine(codecsDir, "lz4.dll"));
        bool hasNanaZip = IsNanaZipInstalled();

        return
        [
            new DependencyStatus
            {
                Id = "7zip-core",
                Name = "7-Zip 26.02 Core Engine (7z.exe, 7z.dll, 7z.sfx)",
                Purpose = "Required for 50+ archive & disk image formats (7z, RAR5, ISO, WIM, VHDX, CAB, NSIS, MSI).",
                SourceAndLicense = "Bundled in Setup (~2.7 MB) · LGPL-2.1 / BSD-3-Clause",
                StatusText = "Included (will install to Engine\\)",
                IsInstalled = false,
                IsOptional = false,
                SelectedForInstall = true
            },
            new DependencyStatus
            {
                Id = "7zip-zstd-codecs",
                Name = "7-Zip-zstd Modern Codec Pack (v26.05-R1)",
                Purpose = "Native x64 DLL codecs for Brotli, Zstandard, LZ4, LZ5, Lizard & FLZMA2 inside .7z archives (managed .br/.zst/.lz4 streams are also built in).",
                SourceAndLicense = "GitHub (mcmilk/7-Zip-zstd, ~763 KB) · MIT / BSD / LGPL",
                StatusText = hasCodecs ? "Already Installed ✓" : "Download & Install (~763 KB)",
                IsInstalled = hasCodecs,
                IsOptional = true,
                SelectedForInstall = !hasCodecs
            },
            new DependencyStatus
            {
                Id = "dotnet10-desktop",
                Name = ".NET 10 Windows Desktop Runtime (x64)",
                Purpose = "WPF Metro UI runtime & managed BrotliStream / TarReader / Zstd / LZ4 support (also bundled self-contained).",
                SourceAndLicense = hasWinget ? "Microsoft (via winget) · MIT" : "Microsoft (.NET Desktop 10) · MIT",
                StatusText = hasDotNet10 ? "Already Installed ✓" : (hasWinget ? "Not detected — Install via winget (optional)" : "Bundled self-contained"),
                IsInstalled = hasDotNet10,
                IsOptional = true,
                SelectedForInstall = false
            },
            new DependencyStatus
            {
                Id = "nanazip",
                Name = "NanaZip CLI / Modern Windows Shell Companion (Optional)",
                Purpose = "Installs M2Team.NanaZip via winget for additional native Windows 11 modern context menu integration.",
                SourceAndLicense = "GitHub / Microsoft Store (via winget) · MIT",
                StatusText = hasNanaZip ? "Already Installed ✓" : (hasWinget ? "Optional — Install via winget" : "winget unavailable"),
                IsInstalled = hasNanaZip,
                IsOptional = true,
                SelectedForInstall = false
            }
        ];
    }

    public static bool IsDotNet10DesktopInstalled()
    {
        try
        {
            string sharedDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(sharedDir)) return false;
            return Directory.GetDirectories(sharedDir, "10.*").Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsNanaZipInstalled()
    {
        string localApps = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "NanaZipC.exe");
        return File.Exists(localApps);
    }

    public static string? FindWingetPath()
    {
        string winget = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(winget) ? winget : null;
    }

    public static string GetCodecsDownloadUrl()
    {
        string? env = Environment.GetEnvironmentVariable("METROZIP_CODECS_URL");
        return !string.IsNullOrWhiteSpace(env) ? env.Trim() : SevenZipZstdCodecsUrl;
    }

    public static async Task<(bool Success, string Message)> InstallSevenZipZstdCodecsAsync(string targetInstallDir, CancellationToken ct = default)
    {
        string engineExe = Path.Combine(targetInstallDir, "Engine", "7z.exe");
        if (!File.Exists(engineExe))
        {
            return (false, "7z.exe was not found in Engine\\ to unpack Codecs-x64.7z.");
        }

        string codecsDir = Path.Combine(targetInstallDir, "Engine", "Codecs");
        Directory.CreateDirectory(codecsDir);
        string tempArchive = Path.Combine(Path.GetTempPath(), $"MetroZip_Codecs_{Guid.NewGuid():N}.7z");

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MetroZip-Installer/1.0");
            byte[] bytes = await http.GetByteArrayAsync(GetCodecsDownloadUrl(), ct);
            await File.WriteAllBytesAsync(tempArchive, bytes, ct);

            var psi = new ProcessStartInfo
            {
                FileName = engineExe,
                Arguments = $"x \"{tempArchive}\" \"-o{codecsDir}\" -y",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start 7z.exe");
            await proc.WaitForExitAsync(ct);

            return proc.ExitCode == 0
                ? (true, "Installed 7-Zip-zstd modern codecs (brotli, zstd, lz4, lz5, lizard, flzma2).")
                : (false, $"7z.exe failed extracting codecs (exit code {proc.ExitCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Could not download/install 7-Zip-zstd codecs: {ex.Message} (Built-in managed Brotli/Zstd/LZ4 codecs remain active.)");
        }
        finally
        {
            try { if (File.Exists(tempArchive)) File.Delete(tempArchive); } catch { /* ignore */ }
        }
    }

    public static async Task<(bool Success, string Message)> InstallViaWingetAsync(string packageId, CancellationToken ct = default)
    {
        string? winget = FindWingetPath();
        if (winget is null)
        {
            return (false, "winget is not available on this system.");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = winget,
                Arguments = $"install --id {packageId} --exact --silent --accept-package-agreements --accept-source-agreements",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch winget.");
            await proc.WaitForExitAsync(ct);

            return proc.ExitCode == 0
                ? (true, $"Installed {packageId} via winget.")
                : (false, $"winget returned exit code {proc.ExitCode} for {packageId}.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed installing {packageId}: {ex.Message}");
        }
    }
}
