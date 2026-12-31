namespace MetroZip.Core.Engine;

/// <summary>
/// Decides whether an extracted path stays inside the destination folder.
/// A prefix check on the raw strings treats C:\out-evil as inside C:\out.
/// </summary>
public static class ExtractionPathGuard
{
    public static bool IsContained(string rootDirectory, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(candidatePath))
        {
            return false;
        }

        string root = Path.GetFullPath(rootDirectory);
        string full = Path.GetFullPath(candidatePath);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(full, root, comparison))
        {
            return true;
        }

        string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, comparison);
    }

    public static string? CombineContained(string rootDirectory, string relativePath)
    {
        string combined = Path.GetFullPath(Path.Combine(rootDirectory, relativePath));
        return IsContained(rootDirectory, combined) ? combined : null;
    }
}
