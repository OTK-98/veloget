using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;

namespace DownloadManager.Desktop;

public partial class ProgressWindow : Window
{
    private readonly Action<bool> setShutdown;
    private readonly CancellationTokenSource lifetime = new();
    private Part[] parts = [];
    private string? hashedPath;
    private string? computedHash;
    private bool hashing;

    internal ProgressWindow(DownloadRow row, bool shutdown, Action<bool> setShutdown)
    {
        this.setShutdown = setShutdown;
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        ApplyLocalization();
        Refresh(row, shutdown);
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    internal void ApplyLocalization()
    {
        FlowDirection = L10n.CurrentFlowDirection;
        Title = L10n.T("ProgressTitle");
        TitleBarText.Text = L10n.T("ProgressTitle");
        OverallLabel.Text = L10n.T("ProgressOverall");
        AutomationProperties.SetName(Overall, L10n.T("ProgressOverall"));
        UrlLabel.Text = L10n.T("PropUrl");
        PathLabel.Text = L10n.T("PropPath");
        ShaLabel.Text = L10n.T("PropSha256");
        CopyHashButton.Content = L10n.T("PropCopyHash");
        Shutdown.Content = L10n.T("ProgressShutdown");
        Parts.Items.Refresh();
    }

    internal void Refresh(DownloadRow row, bool shutdown)
    {
        var job = row.Job;
        FileName.Text = row.Name;
        JobState.Text = row.State;
        UrlValue.Text = job.Url;
        PathValue.Text = job.OutputPath ?? "—";
        Overall.Value = row.Progress;
        Overall.IsIndeterminate = row.Indeterminate;
        Percent.Text = row.Percent;
        TotalBytes.Text = $"{DownloadRow.HumanSize(job.ReceivedBytes)} / {row.Size}   ·   {row.Speed}";
        var updated = job.Parts ?? (job.Status == "completed"
            ? parts.Select(part => part with { ReceivedBytes = part.TotalBytes ?? job.ReceivedBytes }).ToArray()
            : parts);
        if (!updated.SequenceEqual(parts))
        {
            parts = updated;
            Parts.ItemsSource = parts;
        }
        Connections.Text = parts.Length > 0 ? L10n.Format("ProgressConnections", parts.Length, job.Connections) :
            job.Media is null ? L10n.T("ProgressWaitingParts") : L10n.T("ProgressMediaEngine");
        Shutdown.IsChecked = shutdown;
        Shutdown.IsEnabled = shutdown || job.Status is "queued" or "downloading" or "pausing" or "paused";
        UpdateSha(job);
    }

    private void UpdateSha(Job job)
    {
        if (job.Status != "completed" || job.OutputPath is not { } path)
        {
            ShaValue.Text = L10n.T("PropNotCompleted");
            CopyHashButton.IsEnabled = false;
            return;
        }
        if (!File.Exists(path))
        {
            ShaValue.Text = L10n.T("FileMissing");
            CopyHashButton.IsEnabled = false;
            return;
        }
        if (hashedPath == path && computedHash is not null)
        {
            ShaValue.Text = computedHash;
            CopyHashButton.IsEnabled = true;
            return;
        }
        if (hashing && hashedPath == path)
            return;
        hashedPath = path;
        computedHash = null;
        hashing = true;
        ShaValue.Text = L10n.T("PropCalculating");
        CopyHashButton.IsEnabled = false;
        _ = ComputeShaAsync(path);
    }

    private async Task ComputeShaAsync(string path)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            var hash = await SHA256.HashDataAsync(stream, lifetime.Token);
            if (lifetime.IsCancellationRequested || hashedPath != path)
                return;
            computedHash = Convert.ToHexStringLower(hash);
            ShaValue.Text = computedHash;
            CopyHashButton.IsEnabled = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            if (!lifetime.IsCancellationRequested && hashedPath == path)
            {
                ShaValue.Text = "—";
                CopyHashButton.IsEnabled = false;
            }
        }
        finally
        {
            hashing = false;
        }
    }

    private void CopySha(object sender, RoutedEventArgs e)
    {
        if (computedHash is null)
            return;
        Clipboard.SetText(computedHash);
        ShaValue.Text = $"{computedHash} ({L10n.T("HashCopied")})";
    }

    private void ShutdownChanged(object sender, RoutedEventArgs e) => setShutdown(Shutdown.IsChecked == true);
}
