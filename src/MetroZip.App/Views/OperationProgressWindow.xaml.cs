using System.ComponentModel;
using System.Windows;
using MahApps.Metro.Controls;
using MetroZip.Core.Models;

namespace MetroZip.App.Views;

public partial class OperationProgressWindow : MetroWindow
{
    private readonly CancellationTokenSource _cts = new();
    private bool _isCompleted;

    public CancellationToken Token => _cts.Token;

    public OperationProgressWindow(string title)
    {
        InitializeComponent();
        Title = title.ToUpperInvariant();
        OperationTitleText.Text = title;
    }

    public IProgress<OperationProgress> CreateProgressReporter()
    {
        return new Progress<OperationProgress>(p =>
        {
            ProgressBar.IsIndeterminate = p.IsIndeterminate;
            if (!p.IsIndeterminate)
            {
                ProgressBar.Value = Math.Clamp(p.Percentage, 0, 100);
                PercentText.Text = $"{p.Percentage:0}%";
            }
            else
            {
                PercentText.Text = "...";
            }

            if (!string.IsNullOrWhiteSpace(p.StatusText))
                StatusText.Text = p.StatusText;
            if (!string.IsNullOrWhiteSpace(p.CurrentFile))
                FileDetailText.Text = p.CurrentFile;
        });
    }

    public void CompleteAndClose()
    {
        _isCompleted = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        StatusText.Text = "Cancelling...";
        _cts.Cancel();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isCompleted && !_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }
        base.OnClosing(e);
    }
}
