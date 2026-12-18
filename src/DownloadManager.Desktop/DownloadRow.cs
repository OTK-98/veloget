using System.ComponentModel;
using System.Globalization;
using System.IO;

namespace DownloadManager.Desktop;

internal sealed class DownloadRow(Job job) : INotifyPropertyChanged
{
    public Job Job { get; private set; } = job;
    public string Name => Job.OutputPath is { } path ? Path.GetFileName(path) : Job.FileName ??
        Uri.UnescapeDataString(new Uri(Job.Url).Segments[^1]).Trim('/') switch
        {
            "" => new Uri(Job.Url).Host,
            var file => file
        };
    public string Size => HumanSize(Job.Size);
    public int Progress => Job.Status == "completed" ? 100 : Job.Size is > 0
        ? (int)Math.Clamp(100d * Job.ReceivedBytes / Job.Size.Value, 0, 99) : 0;
    public bool Indeterminate => Job.Status == "downloading" && (Job.Processing || Job.Size is null or 0);
    public string Percent => Indeterminate ? "…" : $"{Progress}%";
    public string Speed => Job.BytesPerSecond is > 0 && !Job.Processing
        ? $"{HumanSize((long)Job.BytesPerSecond.Value)}/s" : "—";
    public string Remaining => Job.Size is > 0 && Job.BytesPerSecond is > 0 && !Job.Processing
        ? TimeSpan.FromSeconds(Math.Clamp((Job.Size.Value - Job.ReceivedBytes) / Job.BytesPerSecond.Value, 0, 31536000)).ToString(@"d\.hh\:mm\:ss").TrimStart('0').TrimStart('.')
        : "—";
    public string State => Job.Status switch
    {
        "completed" => L10n.T("StateCompleted"),
        "cancelled" => L10n.T("StateCancelled"),
        "cancelling" => L10n.T("StateCancelling"),
        "queued" => L10n.T("StateQueued"),
        "downloading" => Job.Processing ? L10n.T("StateProcessing") : L10n.T("StateDownloading"),
        "pausing" => L10n.T("StatePausing"),
        "paused" => L10n.T("StatePaused"),
        "failed" => L10n.T("StateFailed"),
        "needs_url" => L10n.T("StateNeedsUrl"),
        "awaiting_confirmation" => L10n.T("StateAwaitingConfirmation"),
        "scheduled" => Job.ScheduledAt?.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.InvariantCulture) ?? L10n.T("StateScheduled"),
        _ => Job.Status
    };
    public string Category => Path.GetExtension(Job.OutputPath ?? (Job.Media is { } media ? $"file.{media.Container}" : Name)).ToLowerInvariant() switch
    {
        ".mp4" or ".mkv" or ".webm" or ".avi" or ".mov" or ".flv" or ".m4v" or ".wmv" => "video",
        ".mp3" or ".m4a" or ".wav" or ".ogg" or ".flac" or ".aac" or ".opus" or ".wma" => "audio",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" => "compressed",
        ".exe" or ".msi" or ".msix" or ".msixbundle" or ".appx" or ".iso" => "programs",
        ".pdf" or ".doc" or ".docx" or ".txt" or ".xlsx" or ".csv" or ".pptx" or ".odt" or ".rtf" or ".epub" => "documents",
        _ => ""
    };
    public bool CanStart => Job.Status is "awaiting_confirmation" or "paused" or "failed" or "needs_url" or "scheduled" or "cancelled";
    public bool CanPause => Job.Status is "downloading" or "queued" or "scheduled";
    public bool CanCancel => Job.Status is not ("completed" or "cancelled" or "cancelling");
    public bool CanOpen => Job.Status == "completed" && Job.OutputPath is not null;
    public bool IsPauseAction => Job.Status is "downloading" or "queued";
    public bool CanPrimaryAction => IsPauseAction || CanStart;
    public string PrimaryActionMode => IsPauseAction ? "pause" : Job.Status is "failed" or "cancelled" ? "retry" : "play";
    public string PrimaryActionTooltip => IsPauseAction ? L10n.T("ActionPause") : StartText;
    public bool IsStartHighlighted => !IsPauseAction && CanStart;
    public string StartText => Job.Status switch
    {
        "paused" => L10n.T("DialogResume"),
        "failed" or "cancelled" => L10n.T("ActionRetry"),
        _ => L10n.T("ActionStart")
    };
    public string CancelText => L10n.T("ActionCancel");
    public string OpenFolderText => L10n.T("ActionOpenFolder");
    public event PropertyChangedEventHandler? PropertyChanged;

    public void RefreshLocalization() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public bool Update(Job updated)
    {
        if (updated == Job)
            return false;
        var category = Category;
        var previousStatus = Job.Status;
        Job = updated;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        return previousStatus != Job.Status || category != Category;
    }

    public static string HumanSize(long? bytes)
    {
        if (bytes is not { } size) return "—";
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = size;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return $"{value.ToString("0.##", CultureInfo.InvariantCulture)} {units[index]}";
    }
}
