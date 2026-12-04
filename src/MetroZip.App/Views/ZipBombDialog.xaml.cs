using System.Windows;
using MahApps.Metro.Controls;
using MetroZip.Core.Models;

namespace MetroZip.App.Views;

public partial class ZipBombDialog : MetroWindow
{
    public ZipBombDecision Decision { get; private set; } = ZipBombDecision.Abort;

    public ZipBombDialog(ZipBombReport report)
    {
        InitializeComponent();

        TitleText.Text = report.IsRuntimeTrigger
            ? "RUNTIME DECOMPRESSION LIMIT EXCEEDED"
            : "POTENTIAL ZIP BOMB DETECTED";

        ArchiveNameText.Text = report.ArchivePath;
        RiskBadgeText.Text = $"{report.RiskLevel.ToString().ToUpperInvariant()} RISK";

        PhysicalSizeText.Text = ArchiveEntry.FormatBytes(report.PhysicalArchiveBytes);
        long expanded = report.IsRuntimeTrigger ? report.RuntimeBytesWritten : report.DeclaredUncompressedBytes;
        UncompressedSizeText.Text = ArchiveEntry.FormatBytes(expanded);
        RatioText.Text = report.OverallCompressionRatio > 0
            ? $"{report.OverallCompressionRatio:N1} : 1"
            : (report.PeakEntryRatio > 0 ? $"{report.PeakEntryRatio:N1} : 1" : "N/A");
        CountsText.Text = $"{report.TotalEntryCount:N0} / {report.NestedArchiveCount:N0}";

        TriggersGrid.ItemsSource = report.Triggers;

        var rows = new List<SuspiciousEntryRow>();
        foreach (string trav in report.PathTraversalEntries)
        {
            rows.Add(new SuspiciousEntryRow(trav, "-", "-", "Path Traversal (Zip-Slip)"));
        }
        foreach (var entry in report.TopOffendingEntries)
        {
            rows.Add(new SuspiciousEntryRow(
                entry.Path,
                ArchiveEntry.FormatBytes(entry.UncompressedBytes),
                ArchiveEntry.FormatBytes(entry.PackedBytes),
                entry.Reason));
        }
        foreach (string nested in report.NestedArchivePaths.Take(20))
        {
            if (rows.All(r => r.Path != nested))
            {
                rows.Add(new SuspiciousEntryRow(nested, "-", "-", "Nested Archive"));
            }
        }
        EntriesGrid.ItemsSource = rows;

        if (report.IsRuntimeTrigger)
        {
            BypassAllLimitsCheckBox.IsChecked = true;
            BypassAllLimitsCheckBox.IsEnabled = false;
        }
    }

    private void AbortButton_Click(object sender, RoutedEventArgs e)
    {
        Decision = ZipBombDecision.Abort;
        DialogResult = false;
        Close();
    }

    private void ContinueButton_Click(object sender, RoutedEventArgs e)
    {
        Decision = BypassAllLimitsCheckBox.IsChecked == true
            ? ZipBombDecision.ContinueBypassAllLimits
            : ZipBombDecision.ContinueOnce;
        DialogResult = true;
        Close();
    }

    private sealed record SuspiciousEntryRow(string Path, string UncompressedText, string PackedText, string Reason);
}
