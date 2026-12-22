namespace MetroZip.Core.Engine;

/// <summary>
/// Copies the archive's Zone.Identifier stream onto extracted files so SmartScreen
/// still treats them as coming from the internet. Only files MetroZip wrote itself
/// are marked: 7-Zip does its own marking through the -snz switch.
/// </summary>
public static class MarkOfTheWeb
{
    /// <summary>Reads the zone data of a downloaded file, or null when it has none.</summary>
    public static string? Read(string sourceFile)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(sourceFile))
        {
            return null;
        }

        try
        {
            string zonePath = sourceFile + ":Zone.Identifier";
            string? zone = File.Exists(zonePath) ? File.ReadAllText(zonePath) : null;
            return string.IsNullOrWhiteSpace(zone) ? null : zone;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Marks one extracted file. Does nothing when <paramref name="zone"/> is null.</summary>
    public static bool Apply(string extractedFile, string? zone)
    {
        if (zone is null || !OperatingSystem.IsWindows() || !File.Exists(extractedFile))
        {
            return false;
        }

        try
        {
            File.WriteAllText(extractedFile + ":Zone.Identifier", zone);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // FAT and some network drives have no alternate streams. The extract itself succeeded.
            return false;
        }
    }
}
