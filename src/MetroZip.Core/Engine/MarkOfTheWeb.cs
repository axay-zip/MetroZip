namespace MetroZip.Core.Engine;

/// <summary>
/// Copies the archive's Zone.Identifier stream onto extracted files so SmartScreen
/// still treats them as coming from the internet.
/// </summary>
public static class MarkOfTheWeb
{
    public static int Propagate(string sourceFile, string destinationDirectory)
    {
        if (!OperatingSystem.IsWindows() ||
            string.IsNullOrWhiteSpace(sourceFile) ||
            string.IsNullOrWhiteSpace(destinationDirectory) ||
            !File.Exists(sourceFile) ||
            !Directory.Exists(destinationDirectory))
        {
            return 0;
        }

        string zonePath = sourceFile + ":Zone.Identifier";
        if (!File.Exists(zonePath))
        {
            return 0;
        }

        string zone;
        try
        {
            zone = File.ReadAllText(zonePath);
        }
        catch
        {
            return 0;
        }

        if (string.IsNullOrWhiteSpace(zone))
        {
            return 0;
        }

        int copied = 0;
        foreach (string file in Directory.EnumerateFiles(destinationDirectory, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.WriteAllText(file + ":Zone.Identifier", zone);
                copied++;
            }
            catch
            {
                // A locked file should not fail the extract that already succeeded.
            }
        }

        return copied;
    }
}
