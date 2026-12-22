using System.Diagnostics;

namespace MetroZip.Core.Engine;

public sealed record ResolvedEngineInfo(
    bool Found,
    string ExecutablePath,
    string EngineName,
    string Version,
    string SfxPath,
    bool HasModernCodecsPlugin,
    string[] DetectedCodecDlls,
    string TrustNote = "");

public static class SevenZipPathResolver
{
    public static ResolvedEngineInfo Resolve(string? customExecutablePath = null)
    {
        var candidates = new List<(string Path, string Name)>();

        string? trustNote = null;
        string? effectiveCustom = !string.IsNullOrWhiteSpace(customExecutablePath)
            ? customExecutablePath
            : Environment.GetEnvironmentVariable("METROZIP_ENGINE_PATH");

        if (!string.IsNullOrWhiteSpace(effectiveCustom))
        {
            string custom = effectiveCustom.Trim();
            if (File.Exists(custom) && !AuthenticodeTrust.IsTrusted(custom))
            {
                trustNote = "The custom 7-Zip path was ignored because the file is not Authenticode-signed.";
            }
            else
            {
                candidates.Add((custom, "Custom 7-Zip Engine"));
            }
        }

        string baseDir = AppContext.BaseDirectory;
        candidates.Add((Path.Combine(baseDir, "Engine", "7z.exe"), "Bundled 7-Zip"));
        candidates.Add((Path.Combine(baseDir, "Engine", "NanaZipC.exe"), "Bundled NanaZip"));
        candidates.Add((Path.Combine(baseDir, "7z.exe"), "Local 7-Zip"));

        // Walk up from baseDir in dev builds
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 5 && dir is not null; i++)
        {
            candidates.Add((Path.Combine(dir.FullName, "Engine", "7z.exe"), "Workspace 7-Zip"));
            dir = dir.Parent;
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        candidates.Add((Path.Combine(programFiles, "7-Zip", "7z.exe"), "System 7-Zip (x64)"));
        candidates.Add((Path.Combine(programFiles, "7-Zip-Zstandard", "7z.exe"), "System 7-Zip-Zstd (x64)"));
        candidates.Add((Path.Combine(programFilesX86, "7-Zip", "7z.exe"), "System 7-Zip (x86)"));
        candidates.Add((Path.Combine(localAppData, "Microsoft", "WindowsApps", "NanaZipC.exe"), "NanaZip CLI"));

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                candidates.Add((Path.Combine(segment.Trim(), "7z.exe"), "PATH 7-Zip"));
                candidates.Add((Path.Combine(segment.Trim(), "7za.exe"), "PATH 7za"));
                candidates.Add((Path.Combine(segment.Trim(), "NanaZipC.exe"), "PATH NanaZip"));
            }
        }

        foreach (var (candidatePath, engineName) in candidates)
        {
            try
            {
                if (File.Exists(candidatePath))
                {
                    string version = ReadVersion(candidatePath);
                    string folder = Path.GetDirectoryName(candidatePath) ?? string.Empty;
                    string sfx = Path.Combine(folder, "7z.sfx");
                    if (!File.Exists(sfx))
                    {
                        string bundledSfx = Path.Combine(baseDir, "Engine", "7z.sfx");
                        sfx = File.Exists(bundledSfx) ? bundledSfx : string.Empty;
                    }

                    string codecsDir = Path.Combine(folder, "Codecs");
                    string[] codecs = Directory.Exists(codecsDir)
                        ? Directory.GetFiles(codecsDir, "*.dll").Select(Path.GetFileName).OfType<string>().ToArray()
                        : [];

                    return new ResolvedEngineInfo(
                        true,
                        candidatePath,
                        engineName,
                        version,
                        sfx,
                        codecs.Length > 0,
                        codecs,
                        trustNote ?? string.Empty);
                }
            }
            catch
            {
                // Ignore inaccessible paths
            }
        }

        return new ResolvedEngineInfo(false, string.Empty, "Managed Codecs (SharpCompress + Brotli + Zstd + LZ4)", "1.0.0", string.Empty, true, ["BrotliStream", "ZstdSharp", "K4os.LZ4"], trustNote ?? string.Empty);
    }

    private static string ReadVersion(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            if (!string.IsNullOrWhiteSpace(info.ProductVersion)) return info.ProductVersion;
            if (!string.IsNullOrWhiteSpace(info.FileVersion)) return info.FileVersion;
        }
        catch { /* ignore */ }
        return "Unknown";
    }
}
