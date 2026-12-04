using System.Windows;
using MahApps.Metro.Controls;
using MetroZip.Core.Models;

namespace MetroZip.App.Views;

public partial class HashInfoWindow : MetroWindow
{
    public HashInfoWindow(ArchiveInfo info, ArchiveHashEntry hashes)
    {
        InitializeComponent();
        HeaderText.Text = info.FileName;

        CrcText.Text = hashes.Crc32;
        Md5Text.Text = hashes.Md5;
        Sha1Text.Text = hashes.Sha1;
        Sha256Text.Text = hashes.Sha256;

        var props = new List<KeyValuePair<string, string>>
        {
            new("Full Path", info.FilePath),
            new("Archive Type", string.IsNullOrEmpty(info.ArchiveType) ? "Detected" : info.ArchiveType),
            new("Engine", info.EngineUsed),
            new("Physical Size", $"{ArchiveEntry.FormatBytes(info.PhysicalSize)} ({info.PhysicalSize:N0} bytes)"),
            new("Total Uncompressed", $"{ArchiveEntry.FormatBytes(info.TotalUncompressedSize)} ({info.TotalUncompressedSize:N0} bytes)"),
            new("Expansion Ratio", info.OverallRatio > 0 ? $"{info.OverallRatio:N2}x" : "-"),
            new("Files / Folders", $"{info.FileCount:N0} files, {info.FolderCount:N0} folders"),
            new("Solid Block", info.IsSolid ? "Yes" : "No"),
            new("Encrypted Entries", info.IsEncrypted ? "Yes" : "No")
        };

        foreach (var kv in info.RawProperties)
        {
            if (props.All(p => !string.Equals(p.Key, kv.Key, StringComparison.OrdinalIgnoreCase)))
            {
                props.Add(kv);
            }
        }

        PropertiesGrid.ItemsSource = props;
    }

    private void CopyCrc_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(CrcText.Text);
    private void CopyMd5_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(Md5Text.Text);
    private void CopySha1_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(Sha1Text.Text);
    private void CopySha256_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(Sha256Text.Text);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
