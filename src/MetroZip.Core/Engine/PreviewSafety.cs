namespace MetroZip.Core.Engine;

/// <summary>
/// Decides which archive entries may be opened from the preview without asking first.
/// This is an allow list: anything unknown could run code when Windows opens it.
/// </summary>
public static class PreviewSafety
{
    private static readonly HashSet<string> PassiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".log", ".md", ".csv", ".json", ".xml", ".yml", ".yaml", ".ini",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".ico",
        ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".mp4", ".mkv", ".mov", ".avi", ".webm",
        ".pdf", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp"
    };

    public static bool OpensWithoutWarning(string entryName)
    {
        // Windows drops trailing dots and spaces, so "run.exe. " would really open run.exe.
        string trimmed = (entryName ?? string.Empty).TrimEnd('.', ' ');
        return PassiveExtensions.Contains(Path.GetExtension(trimmed));
    }
}
