using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DownloadManager.Desktop;

public partial class DownloadDialog : Window
{
    private readonly BridgeClient bridge;
    private readonly Job? captured;
    private readonly Job? replacement;
    private readonly CancellationTokenSource lifetime = new();
    private Guid? inspectionId;
    private bool busy;
    private bool closed;

    internal string ResultMessage { get; private set; } = "";

    internal DownloadDialog(BridgeClient bridge, string url, string? defaultFolder, Job? captured, Job? replacement)
    {
        this.bridge = bridge;
        this.captured = captured;
        this.replacement = replacement;
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        ApplyLocalization();
        Url.Text = url;
        DirectoryEntry.Text = defaultFolder ?? "";
        var current = captured ?? replacement;
        var now = DateTime.Now.AddMinutes(10);
        Date.SelectedDate = now.Date;
        Clock.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        FilePreview.Visibility = FileSize.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
        if (current is not null)
        {
            FilePreview.Text = new DownloadRow(current).Name;
            FileSize.Text = current.Size is null ? L10n.T("DialogUnknownSize") : DownloadRow.HumanSize(current.Size);
            Inspect.Visibility = Visibility.Collapsed;
        }
        if (captured is not null)
        {
            Heading.Text = L10n.T("DialogIncomingChrome");
            Url.IsReadOnly = true;
            Reject.Visibility = Visibility.Visible;
        }
        if (replacement is not null)
        {
            Heading.Text = L10n.T("DialogReplaceUrl");
            Submit.Content = L10n.T("DialogResume");
            DestinationSection.Visibility = Visibility.Collapsed;
        }
        Closed += (_, _) =>
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private void ApplyLocalization()
    {
        FlowDirection = L10n.CurrentFlowDirection;
        Title = L10n.T("DialogTitle");
        TitleBarText.Text = L10n.T("DialogTitle");
        Heading.Text = L10n.T("DialogTitle");
        UrlLabel.Text = L10n.T("DialogUrlLabel");
        AutomationProperties.SetName(Url, L10n.T("DialogUrlName"));
        Inspect.Content = L10n.T("DialogInspect");
        AutomationProperties.SetName(Formats, L10n.T("DialogFormatName"));
        SaveFolderLabel.Text = L10n.T("DialogSaveFolder");
        AutomationProperties.SetName(DirectoryEntry, L10n.T("DialogSaveFolder"));
        BrowseButton.Content = L10n.T("DialogBrowse");
        SaveHint.Text = L10n.T("DialogSaveHint");
        ScheduleEnabled.Content = L10n.T("DialogSchedule");
        AutomationProperties.SetName(Date, L10n.T("DialogDateName"));
        AutomationProperties.SetName(Clock, L10n.T("DialogTimeName"));
        TimeHint.Text = L10n.T("DialogTimeHint");
        Submit.Content = L10n.T("DialogDownloadNow");
        Dismiss.Content = L10n.T("DialogClose");
        Reject.Content = L10n.T("DialogReject");
    }

    internal static bool IsHttpUrl(string text) => text.Length <= 8192 &&
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
        uri.UserInfo.Length == 0 && uri.Host.Length != 0;

    private void ScheduleChanged(object sender, RoutedEventArgs args)
    {
        var enabled = ScheduleEnabled.IsChecked == true;
        ScheduleFields.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Submit.Content = enabled ? L10n.T("DialogScheduleSubmit") : L10n.T("DialogDownloadNow");
    }

    private void Browse(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFolderDialog { Title = L10n.T("DialogSelectFolder") };
        if (System.IO.Directory.Exists(DirectoryEntry.Text.Trim()))
            picker.InitialDirectory = DirectoryEntry.Text.Trim();
        if (picker.ShowDialog(this) == true)
            DirectoryEntry.Text = picker.FolderName;
    }

    private void UrlChanged(object sender, TextChangedEventArgs args)
    {
        if (Formats is null || captured is not null || replacement is not null)
            return;
        inspectionId = null;
        Formats.ItemsSource = null;
        Formats.Visibility = Visibility.Collapsed;
        FilePreview.Visibility = FileSize.Visibility = Visibility.Collapsed;
    }

    private void SelectedFormatChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Formats.SelectedItem is Format option)
            FileSize.Text = option.ApproximateSize is { } size
                ? L10n.Format("DialogApproxSize", DownloadRow.HumanSize(size))
                : L10n.T("DialogUnknownSize");
    }

    private async void InspectMedia(object sender, RoutedEventArgs args)
    {
        if (busy || !ReadUrl(out var url))
            return;
        SetBusy(true);
        Feedback.Text = L10n.T("DialogInspecting");
        try
        {
            var inspection = await bridge.InspectAsync(url, lifetime.Token);
            if (closed || Url.Text.Trim() != url) return;
            var media = inspection.Media!;
            inspectionId = inspection.Id;
            FilePreview.Text = media.Title;
            FilePreview.Visibility = FileSize.Visibility = Visibility.Visible;
            Formats.ItemsSource = media.Options;
            Formats.Visibility = Visibility.Visible;
            Formats.SelectedIndex = 0;
            Feedback.Text = "";
        }
        catch (Exception ex) { if (!closed) Feedback.Text = ex.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private async void SubmitJob(object sender, RoutedEventArgs args)
    {
        if (busy || !ReadUrl(out var url)) return;
        DateTimeOffset? when = null;
        if (ScheduleEnabled.IsChecked == true)
        {
            if (Date.SelectedDate is not { } date ||
                !TimeOnly.TryParseExact(Clock.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
            {
                Feedback.Text = L10n.T("DialogInvalidDateTime");
                return;
            }
            var local = date.Date.Add(clock.ToTimeSpan());
            if (TimeZoneInfo.Local.IsInvalidTime(local) || local <= DateTime.Now)
            {
                Feedback.Text = L10n.T("DialogFutureTime");
                return;
            }
            when = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
        }
        SetBusy(true);
        try
        {
            var directory = DirectoryEntry.Text.Trim();
            if (replacement is not null)
                await bridge.ChangeAsync(replacement.Id, "resume", url);
            else if (captured is not null)
                await bridge.ConfirmAsync(captured.Id, directory, when);
            else if (inspectionId is { } id && Formats.SelectedItem is Format option)
                await bridge.AddMediaAsync(id, option.Id, directory, when);
            else
                await bridge.AddAsync(url, directory, when);
            if (closed) return;
            ResultMessage = when is null ? L10n.T("DialogAdded") : L10n.T("DialogScheduled");
            DialogResult = true;
        }
        catch (Exception ex) { if (!closed) Feedback.Text = ex.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private async void RejectJob(object sender, RoutedEventArgs args)
    {
        if (busy || captured is null) return;
        SetBusy(true);
        try
        {
            await bridge.ChangeAsync(captured.Id, "cancel");
            if (closed) return;
            ResultMessage = L10n.T("DialogRejected");
            DialogResult = true;
        }
        catch (Exception ex) { if (!closed) Feedback.Text = ex.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private bool ReadUrl(out string url)
    {
        url = Url.Text.Trim();
        if (IsHttpUrl(url)) return true;
        Feedback.Text = L10n.T("DialogInvalidUrl");
        Url.Focus();
        return false;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Submit.IsEnabled = Inspect.IsEnabled = Reject.IsEnabled = !value;
    }
}
