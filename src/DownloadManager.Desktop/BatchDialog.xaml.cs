using System.Windows;
using Microsoft.Win32;

namespace DownloadManager.Desktop;

public partial class BatchDialog : Window
{
    private sealed record PresetOption(string Mode, int? MaxHeight, string Label);

    private readonly BridgeClient bridge;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, string> fetchedTitles = new(StringComparer.Ordinal);
    private bool busy;
    private bool closed;

    internal string ResultMessage { get; private set; } = "";

    internal BatchDialog(BridgeClient bridge, string? defaultFolder)
    {
        this.bridge = bridge;
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        FlowDirection = L10n.CurrentFlowDirection;
        Title = L10n.T("BatchTitle");
        TitleBarText.Text = L10n.T("BatchTitle");
        Heading.Text = L10n.T("BatchTitle");
        Hint.Text = L10n.T("BatchHint");
        FetchPlaylistButton.Content = L10n.T("BatchFetchPlaylist");
        QualityLabel.Text = L10n.T("BatchQualityLabel");
        SaveFolderLabel.Text = L10n.T("DialogSaveFolder");
        BrowseButton.Content = L10n.T("DialogBrowse");
        AddAllButton.Content = L10n.T("BatchAddAll");
        CloseButton.Content = L10n.T("DialogClose");
        DirectoryEntry.Text = defaultFolder ?? "";

        QualityPreset.ItemsSource = new PresetOption[]
        {
            new("direct", null, L10n.T("BatchPresetDirect")),
            new("mp4", null, L10n.T("BatchPresetMp4Best")),
            new("mp4", 1080, L10n.T("BatchPresetMp4_1080")),
            new("mp4", 720, L10n.T("BatchPresetMp4_720")),
            new("mp4", 480, L10n.T("BatchPresetMp4_480")),
            new("mkv", 1080, L10n.T("BatchPresetMkv_1080")),
            new("mp3", null, L10n.T("BatchPresetMp3")),
            new("m4a", null, L10n.T("BatchPresetM4a"))
        };
        QualityPreset.SelectedIndex = 0;

        Closed += (_, _) =>
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private void Browse(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFolderDialog { Title = L10n.T("DialogSelectFolder") };
        if (System.IO.Directory.Exists(DirectoryEntry.Text.Trim()))
            picker.InitialDirectory = DirectoryEntry.Text.Trim();
        if (picker.ShowDialog(this) == true)
            DirectoryEntry.Text = picker.FolderName;
    }

    private async void FetchPlaylist(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        var firstUrl = ParseUrls().FirstOrDefault();
        if (firstUrl is null)
        {
            Feedback.Text = L10n.T("BatchNoUrls");
            return;
        }
        SetBusy(true);
        Feedback.Text = L10n.T("BatchFetching");
        try
        {
            var playlist = await bridge.InspectPlaylistAsync(firstUrl, lifetime.Token);
            if (closed) return;
            fetchedTitles.Clear();
            foreach (var entry in playlist.Entries)
                fetchedTitles[entry.Url] = entry.Title;
            UrlsInput.Text = string.Join(Environment.NewLine, playlist.Entries.Select(e => e.Url));
            if (QualityPreset.SelectedIndex == 0)
                QualityPreset.SelectedIndex = 2; // MP4 up to 1080p for playlists by default
            Feedback.Text = L10n.Format("BatchPlaylistFound", playlist.Entries.Length, playlist.Title);
        }
        catch (Exception ex) { if (!closed) Feedback.Text = ex.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private async void AddAll(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        var urls = ParseUrls();
        if (urls.Length == 0)
        {
            Feedback.Text = L10n.T("BatchNoUrls");
            return;
        }
        if (QualityPreset.SelectedItem is not PresetOption preset)
            return;

        SetBusy(true);
        try
        {
            var items = urls.Select(u => new BatchItem(u, fetchedTitles.GetValueOrDefault(u))).ToArray();
            var directory = string.IsNullOrWhiteSpace(DirectoryEntry.Text) ? null : DirectoryEntry.Text.Trim();
            var result = await bridge.AddBatchAsync(items, preset.Mode, preset.MaxHeight, directory);
            if (closed) return;
            ResultMessage = L10n.Format("BatchAddedSummary", result.Added, result.Failed);
            DialogResult = true;
        }
        catch (Exception ex) { if (!closed) Feedback.Text = ex.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private string[] ParseUrls() => UrlsInput.Text
        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(DownloadDialog.IsHttpUrl)
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    private void SetBusy(bool value)
    {
        busy = value;
        FetchPlaylistButton.IsEnabled = AddAllButton.IsEnabled = !value;
    }
}
