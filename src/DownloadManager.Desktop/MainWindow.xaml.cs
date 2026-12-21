using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DownloadManager.Desktop;

public partial class MainWindow : Window
{
    private static readonly Geometry MaximizeGeometry = Geometry.Parse("M 0.5,0.5 L 9.5,0.5 L 9.5,9.5 L 0.5,9.5 Z");
    private static readonly Geometry RestoreGeometry = Geometry.Parse("M 2.5,2.5 L 2.5,0.5 L 9.5,0.5 L 9.5,7.5 L 7.5,7.5 M 0.5,2.5 L 7.5,2.5 L 7.5,9.5 L 0.5,9.5 Z");
    private static readonly int[] SpeedPresetsKiB = [0, 500, 1024, 2048, 5120, 10240, 25600];

    private readonly BridgeClient bridge = new();
    private readonly Dictionary<Guid, DownloadRow> indexed = [];
    private readonly ObservableCollection<DownloadRow> rows = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly ICollectionView view;
    private readonly HashSet<Guid> dismissed = [];
    private readonly Dictionary<Guid, ProgressWindow> progressWindows = [];
    private readonly CancellationTokenSource lifetime = new();
    private System.Windows.Forms.NotifyIcon? trayIcon;
    private System.Windows.Forms.ToolStripMenuItem? trayOpenItem;
    private System.Windows.Forms.ToolStripMenuItem? trayCheckUpdatesItem;
    private System.Windows.Forms.ToolStripMenuItem? trayPauseAllItem;
    private System.Windows.Forms.ToolStripMenuItem? trayResumeAllItem;
    private System.Windows.Forms.ToolStripMenuItem? trayExitItem;
    private ReleaseUpdate? availableUpdate;
    private bool startupStarted;
    private bool updateDownloading;
    private readonly bool startMinimized;
    private DownloadRow? contextRow;
    private Guid? shutdownJob;
    private long shutdownCountdown;
    private string? startupFailure;
    private HwndSource? source;
    private string? lastCopiedUrl;
    private string? pendingClipboard;
    private string? downloadRoot;
    private string category = "all";
    private string searchQuery = "";
    private int currentBandwidthKiB;
    private bool? isConnected;
    private bool refreshing;
    private bool dialogOpen;
    private bool closing;
    private bool allowExit;
    private bool bandwidthLoaded;
    private bool updatingLanguageSelector;

    public MainWindow(bool startMinimized = false)
    {
        this.startMinimized = startMinimized;
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        updatingLanguageSelector = true;
        LanguageSelector.ItemsSource = L10n.Languages;
        LanguageSelector.SelectedValue = L10n.CurrentLanguage;
        updatingLanguageSelector = false;

        view = CollectionViewSource.GetDefaultView(rows);
        view.Filter = FilterRow;
        Downloads.ItemsSource = view;
        Categories.SelectedIndex = 0;

        InitializeTray();
        L10n.LanguageChanged += OnLanguageChanged;
        Application.Current.SessionEnding += OnSessionEnding;
        StateChanged += (_, _) => UpdateWindowChromeState();
        ApplyLocalization();
        UpdateWindowChromeState();

        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => await StartBackgroundServicesAsync();
        SourceInitialized += (_, _) =>
        {
            source = PresentationSource.FromVisual(this) as HwndSource;
            if (source is not null)
            {
                source.AddHook(ClipboardMessage);
                if (!AddClipboardFormatListener(source.Handle))
                    Status.Text = L10n.T("ClipboardListenerError");
            }
        };
        Closed += (_, _) => DisposeResources();
    }

    public void StartSilentlyInTray()
    {
        if (startMinimized)
            _ = Dispatcher.BeginInvoke(async () => await StartBackgroundServicesAsync());
    }

    private async Task StartBackgroundServicesAsync()
    {
        if (startupStarted || closing)
            return;
        startupStarted = true;
        try { await BridgeStartup.EnsureAsync(bridge, lifetime.Token); }
        catch (Exception ex) when (!closing) { startupFailure = ex.Message; }
        catch (Exception) when (closing) { }
        if (closing) return;
        timer.Start();
        await RefreshAsync();
        _ = CheckForUpdatesAsync(silent: true);
    }

    private void DisposeResources()
    {
        if (closing) return;
        closing = true;
        L10n.LanguageChanged -= OnLanguageChanged;
        if (Application.Current is not null)
            Application.Current.SessionEnding -= OnSessionEnding;
        timer.Stop();
        lifetime.Cancel();
        lifetime.Dispose();
        if (source is { IsDisposed: false })
        {
            RemoveClipboardFormatListener(source.Handle);
            source.RemoveHook(ClipboardMessage);
        }
        if (trayIcon is not null)
        {
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayIcon = null;
        }
        bridge.Dispose();
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void ToggleMaximizeWindow(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void UpdateWindowChromeState()
    {
        var maximized = WindowState == WindowState.Maximized;
        RootGrid.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaximizeIcon.Data = maximized ? RestoreGeometry : MaximizeGeometry;
        MaximizeButton.ToolTip = L10n.T(maximized ? "WinRestore" : "WinMaximize");
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e) => allowExit = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!allowExit)
        {
            e.Cancel = true;
            Hide();
            Status.Text = L10n.T("MinimizedToTray");
            return;
        }
        base.OnClosing(e);
    }

    private void InitializeTray()
    {
        try
        {
            var icon = Environment.ProcessPath is { } exe && File.Exists(exe)
                ? System.Drawing.Icon.ExtractAssociatedIcon(exe) ?? System.Drawing.SystemIcons.Application
                : System.Drawing.SystemIcons.Application;
            var menu = new System.Windows.Forms.ContextMenuStrip();
            trayOpenItem = new System.Windows.Forms.ToolStripMenuItem();
            trayCheckUpdatesItem = new System.Windows.Forms.ToolStripMenuItem();
            trayPauseAllItem = new System.Windows.Forms.ToolStripMenuItem();
            trayResumeAllItem = new System.Windows.Forms.ToolStripMenuItem();
            trayExitItem = new System.Windows.Forms.ToolStripMenuItem();

            trayOpenItem.Click += (_, _) => Dispatcher.BeginInvoke(RestoreFromTray);
            trayCheckUpdatesItem.Click += (_, _) => Dispatcher.BeginInvoke(async () => await CheckForUpdatesAsync(silent: false));
            trayPauseAllItem.Click += (_, _) => Dispatcher.BeginInvoke(PauseAllFromTray);
            trayResumeAllItem.Click += (_, _) => Dispatcher.BeginInvoke(ResumeAllFromTray);
            trayExitItem.Click += (_, _) => Dispatcher.BeginInvoke(ExitFromTray);

            menu.Items.AddRange([
                trayOpenItem,
                trayCheckUpdatesItem,
                new System.Windows.Forms.ToolStripSeparator(),
                trayPauseAllItem,
                trayResumeAllItem,
                new System.Windows.Forms.ToolStripSeparator(),
                trayExitItem
            ]);

            trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = L10n.T("AppTitle"),
                ContextMenuStrip = menu,
                Visible = true
            };
            trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(RestoreFromTray);
        }
        catch (Exception)
        {
            // Continue cleanly if the desktop shell tray is unavailable.
        }
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private async void PauseAllFromTray()
    {
        await DisplayResult(async () =>
        {
            var result = await bridge.PauseAllAsync();
            await RefreshAsync();
            return L10n.Format("PausedAllCount", result.Count);
        });
    }

    private async void ResumeAllFromTray()
    {
        await DisplayResult(async () =>
        {
            var result = await bridge.ResumeAllAsync();
            await RefreshAsync();
            return L10n.Format("ResumedAllCount", result.Count);
        });
    }

    private void ExitFromTray()
    {
        allowExit = true;
        var loaded = IsLoaded;
        Close();
        if (!loaded)
        {
            DisposeResources();
            Application.Current?.Shutdown();
        }
    }

    private bool FilterRow(object row)
    {
        if (row is not DownloadRow item)
            return false;
        var matchesCategory = category == "all" ||
            (category == "incomplete" ? item.Job.Status is not ("completed" or "cancelled") : item.Category == category);
        if (!matchesCategory)
            return false;
        if (string.IsNullOrEmpty(searchQuery))
            return true;
        return item.Name.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ||
               item.Job.Url.Contains(searchQuery, StringComparison.OrdinalIgnoreCase);
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(ApplyLocalization);

    private void LanguageChanged(object sender, SelectionChangedEventArgs args)
    {
        if (updatingLanguageSelector || LanguageSelector.SelectedValue is not string code)
            return;
        L10n.SetLanguage(code);
    }

    private void ApplyLocalization()
    {
        FlowDirection = L10n.CurrentFlowDirection;
        Downloads.FlowDirection = L10n.CurrentFlowDirection;

        Title = L10n.T("AppTitle");
        HeaderTitle.Text = L10n.T("AppTitle");
        LanguageSelector.ToolTip = L10n.T("LanguageLabel");
        AutomationProperties.SetName(LanguageSelector, L10n.T("LanguageLabel"));
        MinimizeButton.ToolTip = L10n.T("WinMinimize");
        MaximizeButton.ToolTip = L10n.T(WindowState == WindowState.Maximized ? "WinRestore" : "WinMaximize");
        CloseButton.ToolTip = L10n.T("WinClose");

        Connection.Text = isConnected switch
        {
            true => L10n.T("Connected"),
            false => L10n.T("Disconnected"),
            null => L10n.T("Connecting")
        };

        AutomationProperties.SetName(Link, L10n.T("LinkName"));
        Link.ToolTip = L10n.T("LinkTooltip");
        AddLinkButton.Content = L10n.T("AddLink");
        BatchButton.Content = L10n.T("BatchButton");
        ClipboardWatch.Content = L10n.T("ClipboardWatch");

        CategoriesHeader.Text = L10n.T("CategoriesHeader");
        AutomationProperties.SetName(Categories, L10n.T("CategoriesName"));
        CatAll.Content = L10n.T("CatAll");
        CatVideo.Content = L10n.T("CatVideo");
        CatAudio.Content = L10n.T("CatAudio");
        CatCompressed.Content = L10n.T("CatCompressed");
        CatPrograms.Content = L10n.T("CatPrograms");
        CatDocuments.Content = L10n.T("CatDocuments");
        CatIncomplete.Content = L10n.T("CatIncomplete");
        UpdateActiveCategoryTitle();
        SearchPlaceholder.Text = L10n.T("SearchPlaceholder");
        AutomationProperties.SetName(SearchBox, L10n.T("SearchName"));
        ClearFinishedButton.Content = L10n.T("ClearFinished");

        ColFileName.Header = L10n.T("ColFileName");
        ColSize.Header = L10n.T("ColSize");
        ColProgress.Header = L10n.T("ColProgress");
        ColSpeed.Header = L10n.T("ColSpeed");
        ColRemaining.Header = L10n.T("ColRemaining");
        ColActions.Header = L10n.T("ColActions");

        Empty.Text = L10n.T("EmptyList");
        CancelShutdownButton.Content = L10n.T("CancelShutdown");
        if (shutdownJob is not null && shutdownCountdown == 0)
            ShutdownStatus.Text = L10n.T("ShutdownPending");

        if (trayIcon is not null)
            trayIcon.Text = L10n.T("AppTitle")[..Math.Min(63, L10n.T("AppTitle").Length)];
        if (trayOpenItem is not null) trayOpenItem.Text = L10n.T("TrayOpen");
        if (trayCheckUpdatesItem is not null) trayCheckUpdatesItem.Text = L10n.T("TrayCheckUpdates");
        if (trayPauseAllItem is not null) trayPauseAllItem.Text = L10n.T("TrayPauseAll");
        if (trayResumeAllItem is not null) trayResumeAllItem.Text = L10n.T("TrayResumeAll");
        if (trayExitItem is not null) trayExitItem.Text = L10n.T("TrayExit");
        if (availableUpdate is not null)
            UpdatePill.Content = L10n.Format("UpdatePill", availableUpdate.TagName);

        CopyTokenLabel.Text = L10n.T("TokenButton");
        CopyTokenButton.ToolTip = L10n.T("TokenButtonTooltip");
        AutomationProperties.SetName(CopyTokenButton, L10n.T("TokenButtonTooltip"));
        UpdateSpeedLimitPill();

        foreach (var row in rows)
            row.RefreshLocalization();
        foreach (var window in progressWindows.Values)
            window.ApplyLocalization();
        RefreshProgressWindows();
        UpdateCount();
    }

    private void UpdateActiveCategoryTitle()
    {
        ActiveCategoryTitle.Text = category switch
        {
            "all" => L10n.T("CatAll"),
            "video" => L10n.T("CatVideo"),
            "audio" => L10n.T("CatAudio"),
            "compressed" => L10n.T("CatCompressed"),
            "programs" => L10n.T("CatPrograms"),
            "documents" => L10n.T("CatDocuments"),
            "incomplete" => L10n.T("CatIncomplete"),
            _ => L10n.T("CatAll")
        };
    }

    private static string FormatSpeedLabel(int kib)
    {
        if (kib <= 0)
            return L10n.T("SpeedMenuUnlimited");
        if (kib >= 1024)
            return $"{(kib / 1024d).ToString("0.##", CultureInfo.InvariantCulture)} MB/s";
        return $"{kib} KB/s";
    }

    private void UpdateSpeedLimitPill()
    {
        if (currentBandwidthKiB <= 0)
        {
            SpeedLimitPill.Style = (Style)FindResource("SpeedPillButton");
            SpeedLimitPill.Content = $"{L10n.T("SpeedUnlimitedPill")} ▾";
        }
        else
        {
            SpeedLimitPill.Style = (Style)FindResource("SpeedPillActiveButton");
            SpeedLimitPill.Content = $"{L10n.Format("SpeedLimitPill", FormatSpeedLabel(currentBandwidthKiB))} ▾";
        }
    }

    private void CopyExtensionToken(object sender, RoutedEventArgs args)
    {
        try
        {
            var token = bridge.ReadToken();
            if (string.IsNullOrEmpty(token))
            {
                Status.Text = L10n.T("BridgeTokenMissing");
                return;
            }
            Clipboard.SetText(token);
            Status.Text = L10n.T("TokenCopied");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OpenSpeedLimitMenu(object sender, RoutedEventArgs args)
    {
        SpeedLimitMenu.Items.Clear();
        SpeedLimitMenu.FlowDirection = L10n.CurrentFlowDirection;

        foreach (var preset in SpeedPresetsKiB)
        {
            var item = new MenuItem
            {
                Header = FormatSpeedLabel(preset),
                IsCheckable = true,
                IsChecked = currentBandwidthKiB == preset
            };
            item.Click += async (_, _) => await ApplyBandwidthKiBAsync(preset);
            SpeedLimitMenu.Items.Add(item);
        }

        SpeedLimitMenu.Items.Add(new Separator());

        var custom = new MenuItem
        {
            Header = L10n.T("SpeedMenuCustom"),
            IsCheckable = true,
            IsChecked = currentBandwidthKiB > 0 && !SpeedPresetsKiB.Contains(currentBandwidthKiB)
        };
        custom.Click += async (_, _) => await OpenCustomSpeedLimitDialogAsync();
        SpeedLimitMenu.Items.Add(custom);

        SpeedLimitMenu.PlacementTarget = SpeedLimitPill;
        SpeedLimitMenu.Placement = PlacementMode.Top;
        SpeedLimitMenu.IsOpen = true;
    }

    private async Task OpenCustomSpeedLimitDialogAsync()
    {
        if (dialogOpen || closing)
            return;
        dialogOpen = true;
        try
        {
            var dialog = new SpeedLimitDialog(currentBandwidthKiB) { Owner = this };
            if (dialog.ShowDialog() == true)
                await ApplyBandwidthKiBAsync(dialog.ResultKiBPerSecond);
        }
        finally { dialogOpen = false; }
    }

    private async Task ApplyBandwidthKiBAsync(int limit)
    {
        await DisplayResult(async () =>
        {
            await bridge.SetBandwidthAsync(limit);
            currentBandwidthKiB = limit;
            UpdateSpeedLimitPill();
            return limit == 0 ? L10n.T("BandwidthUnlimited") : L10n.Format("SpeedLimitApplied", FormatSpeedLabel(limit));
        });
    }

    private async Task RefreshAsync()
    {
        if (refreshing || closing)
            return;
        Job? awaiting = null;
        refreshing = true;
        try
        {
            var snapshot = await bridge.SnapshotAsync();
            if (closing) return;
            downloadRoot = snapshot.DownloadRoot;
            if (!bandwidthLoaded || currentBandwidthKiB != snapshot.BandwidthKiB)
            {
                currentBandwidthKiB = snapshot.BandwidthKiB;
                bandwidthLoaded = true;
                UpdateSpeedLimitPill();
            }
            isConnected = true;
            Connection.Text = L10n.T("Connected");
            ConnectionDot.Fill = (Brush)FindResource("Accent");
            startupFailure = null;
            var needsFilterRefresh = false;
            foreach (var job in snapshot.Jobs.Reverse())
            {
                if (indexed.TryGetValue(job.Id, out var row))
                    needsFilterRefresh |= row.Update(job);
                else
                {
                    row = new DownloadRow(job);
                    indexed.Add(job.Id, row);
                    rows.Insert(0, row);
                }
            }
            var currentIds = snapshot.Jobs.Select(job => job.Id).ToHashSet();
            foreach (var id in indexed.Keys.Where(id => !currentIds.Contains(id)).ToArray())
            {
                rows.Remove(indexed[id]);
                indexed.Remove(id);
            }
            if (needsFilterRefresh && (category != "all" || !string.IsNullOrEmpty(searchQuery)))
                view.Refresh();
            UpdateCount();
            CheckShutdown(snapshot.Jobs);
            RefreshProgressWindows();
            awaiting = snapshot.Jobs.LastOrDefault(job => job.Status == "awaiting_confirmation" && !dismissed.Contains(job.Id));
        }
        catch (Exception ex)
        {
            if (closing) return;
            isConnected = false;
            Connection.Text = L10n.T("Disconnected");
            ConnectionDot.Fill = Brushes.IndianRed;
            Status.Text = startupFailure ?? ex.Message;
        }
        finally { refreshing = false; }

        if (dialogOpen || closing || !IsVisible && awaiting is null && pendingClipboard is null ||
            WindowState == WindowState.Minimized && awaiting is null && pendingClipboard is null)
            return;
        if (awaiting is not null)
            ShowDownloadDialog(awaiting.Url, awaiting);
        else if (pendingClipboard is { } url)
        {
            pendingClipboard = null;
            ShowDownloadDialog(url);
        }
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Categories.SelectedItem is not ListBoxItem { Tag: string selected }) return;
        category = selected;
        UpdateActiveCategoryTitle();
        view.Refresh();
        UpdateCount();
    }

    private void SearchTextChanged(object sender, TextChangedEventArgs args)
    {
        searchQuery = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchButton.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Collapsed : Visibility.Visible;
        view.Refresh();
        UpdateCount();
    }

    private void ClearSearch(object sender, RoutedEventArgs args) => SearchBox.Clear();

    private void UpdateCount()
    {
        var count = Downloads.Items.Count;
        Empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Count.Text = L10n.Format(count == 1 ? "ItemCountSingular" : "ItemCountPlural", count);
    }

    private void AddLink(object sender, RoutedEventArgs args) => ShowDownloadDialog(Link.Text);
    private void LinkKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
            ShowDownloadDialog(Link.Text);
    }

    private void OpenBatch(object sender, RoutedEventArgs args)
    {
        if (dialogOpen || closing)
            return;
        dialogOpen = true;
        try
        {
            var dialog = new BatchDialog(bridge, downloadRoot) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                Status.Text = dialog.ResultMessage;
                _ = RefreshAsync();
            }
        }
        finally { dialogOpen = false; }
    }

    private void ShowDownloadDialog(string url, Job? captured = null, Job? replacement = null)
    {
        if (dialogOpen || closing)
            return;
        dialogOpen = true;
        try
        {
            RestoreFromTray();
            var dialog = new DownloadDialog(bridge, url, downloadRoot, captured, replacement) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                if (captured is null && replacement is null)
                    Link.Clear();
                Status.Text = dialog.ResultMessage;
            }
            else if (captured is not null)
                dismissed.Add(captured.Id);
        }
        finally { dialogOpen = false; }
    }

    private async void PrimaryAction(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: DownloadRow row }) return;
        if (row.IsPauseAction)
            await ChangeJob(row, "pause");
        else
            await StartOrResumeRowAsync(row);
    }

    private async Task StartOrResumeRowAsync(DownloadRow row)
    {
        if (row.Job.Status == "awaiting_confirmation")
            ShowDownloadDialog(row.Job.Url, row.Job);
        else if (row.Job.Status == "needs_url")
            ShowDownloadDialog("", replacement: row.Job);
        else
            await ChangeJob(row, "resume");
    }

    private async void CancelJob(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: DownloadRow row }) return;
        var deleteParts = true;
        if (row.Job.ReceivedBytes > 0 || row.Job.Status is "downloading" or "paused" or "pausing")
        {
            var confirm = new ConfirmDialog(
                L10n.T("CancelPromptTitle"),
                L10n.Format("CancelPromptHeadline", row.Name),
                L10n.T("CancelConfirmAction"),
                L10n.T("CancelKeepAction"),
                isDanger: true,
                checkBoxLabel: L10n.T("CancelDeletePartsCheck"),
                checkBoxDefault: true)
            { Owner = this };
            if (confirm.ShowDialog() != true)
                return;
            deleteParts = confirm.IsCheckBoxChecked;
        }
        await DisplayResult(async () =>
        {
            var updated = await bridge.CancelAsync(row.Job.Id, deleteParts);
            row.Update(updated);
            if (category != "all" || !string.IsNullOrEmpty(searchQuery)) view.Refresh();
            UpdateCount();
            return row.State;
        });
    }

    private async void ClearFinished(object sender, RoutedEventArgs args)
    {
        await DisplayResult(async () =>
        {
            var result = await bridge.ClearFinishedAsync();
            await RefreshAsync();
            return result.Removed == 0
                ? L10n.T("NothingToClear")
                : L10n.Format("ClearedCount", result.Removed);
        });
    }

    private Task ChangeJob(DownloadRow row, string command) => DisplayResult(async () =>
    {
        var updated = await bridge.ChangeAsync(row.Job.Id, command);
        row.Update(updated);
        if (category != "all" || !string.IsNullOrEmpty(searchQuery)) view.Refresh();
        UpdateCount();
        return row.State;
    });

    private void OpenFolder(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: DownloadRow { Job.OutputPath: { } path } })
            OpenContainingFolder(path);
    }

    private void OpenContainingFolder(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var fullPath = Path.GetFullPath(path);
                var pidl = ILCreateFromPathW(fullPath);
                if (pidl != IntPtr.Zero)
                {
                    try
                    {
                        if (SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0)
                            return;
                    }
                    finally
                    {
                        ILFree(pidl);
                    }
                }
                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = false,
                    Arguments = $"/select,\"{fullPath}\""
                })?.Dispose();
                return;
            }

            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                Status.Text = L10n.T("FileMissing");
                return;
            }
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add(dir);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OpenCompletedFile(DownloadRow row)
    {
        if (row.Job.OutputPath is not { } path || !File.Exists(path))
        {
            Status.Text = L10n.T("FileMissing");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void RowDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left || sender is not DataGridRow { Item: DownloadRow row } ||
            args.OriginalSource is not DependencyObject clicked)
            return;
        for (DependencyObject? item = clicked; item is not null && item != sender; item = item is Visual or System.Windows.Media.Media3D.Visual3D
                 ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
            if (item is ButtonBase) return;

        if (row.Job.Status == "completed")
            OpenCompletedFile(row);
        else
            OpenProgressWindow(row);
        args.Handled = true;
    }

    private void OpenProgressWindow(DownloadRow row)
    {
        if (!progressWindows.TryGetValue(row.Job.Id, out var details))
        {
            var id = row.Job.Id;
            details = new ProgressWindow(row, shutdownJob == id, enabled => SetShutdown(id, enabled)) { Owner = this };
            progressWindows.Add(id, details);
            details.Closed += (_, _) => progressWindows.Remove(id);
            details.Show();
        }
        else
        {
            if (details.WindowState == WindowState.Minimized) details.WindowState = WindowState.Normal;
            details.Activate();
        }
    }

    private static DataGridRow? FindRowFromElement(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is DataGridRow row)
                return row;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    private void RowContextMenuOpening(object sender, ContextMenuEventArgs args)
    {
        var hit = Mouse.DirectlyOver as DependencyObject ?? args.OriginalSource as DependencyObject;
        var gridRow = FindRowFromElement(hit);
        if (gridRow?.Item is not DownloadRow row)
        {
            args.Handled = true;
            return;
        }
        Downloads.SelectedItem = row;
        contextRow = row;

        var isActive = row.Job.Status is "downloading" or "pausing" or "cancelling" or "queued";
        var hasFileOnDisk = row.Job.Status == "completed" && row.Job.OutputPath is { } path && File.Exists(path);

        RowContextMenu.FlowDirection = L10n.CurrentFlowDirection;
        CtxOpenFile.Header = L10n.T("CtxOpenFile");
        CtxOpenWith.Header = L10n.T("CtxOpenWith");
        CtxOpenFolder.Header = L10n.T("CtxOpenFolder");
        CtxResumeStart.Header = L10n.T("CtxResumeStart");
        CtxPause.Header = L10n.T("CtxPause");
        CtxRedownload.Header = L10n.T("CtxRedownload");
        CtxCopyUrl.Header = L10n.T("CtxCopyUrl");
        CtxCopyPath.Header = L10n.T("CtxCopyPath");
        CtxRename.Header = L10n.T("CtxRename");
        CtxMoveToFolder.Header = L10n.T("CtxMoveToFolder");
        CtxProperties.Header = L10n.T("CtxProperties");
        CtxRemoveFromList.Header = L10n.T("CtxRemoveFromList");
        CtxDeleteFromDisk.Header = L10n.T("CtxDeleteFromDisk");

        CtxOpenFile.IsEnabled = hasFileOnDisk;
        CtxOpenWith.IsEnabled = hasFileOnDisk;
        CtxOpenFolder.IsEnabled = row.CanOpen;
        CtxResumeStart.IsEnabled = row.CanStart;
        CtxPause.IsEnabled = row.CanPause;
        CtxRedownload.IsEnabled = !isActive;
        CtxCopyUrl.IsEnabled = true;
        CtxCopyPath.IsEnabled = !string.IsNullOrWhiteSpace(row.Job.OutputPath);
        CtxRename.IsEnabled = hasFileOnDisk;
        CtxMoveToFolder.IsEnabled = hasFileOnDisk;
        CtxProperties.IsEnabled = true;
        CtxRemoveFromList.IsEnabled = !isActive;
        CtxDeleteFromDisk.IsEnabled = !isActive && row.Job.OutputPath is { } p && File.Exists(p);
    }

    private DownloadRow? TargetRow => contextRow ?? Downloads.SelectedItem as DownloadRow;

    private void CtxOpenFileClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is { } row) OpenCompletedFile(row);
    }

    private void CtxOpenWithClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow?.Job.OutputPath is not { } path || !File.Exists(path))
        {
            Status.Text = L10n.T("FileMissing");
            return;
        }
        try
        {
            var start = new ProcessStartInfo("rundll32.exe") { UseShellExecute = false };
            start.ArgumentList.Add("shell32.dll,OpenAs_RunDLL");
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void CtxOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow?.Job.OutputPath is { } path) OpenContainingFolder(path);
    }

    private async void CtxResumeStartClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is { } row) await StartOrResumeRowAsync(row);
    }

    private async void CtxPauseClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is { } row) await ChangeJob(row, "pause");
    }

    private async void CtxRedownloadClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is not { } row) return;
        await DisplayResult(async () =>
        {
            var updated = await bridge.RedownloadAsync(row.Job.Id);
            row.Update(updated);
            if (category != "all" || !string.IsNullOrEmpty(searchQuery)) view.Refresh();
            UpdateCount();
            return L10n.T("RedownloadStarted");
        });
    }

    private void CtxCopyUrlClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is not { } row) return;
        Clipboard.SetText(row.Job.Url);
        Status.Text = L10n.T("UrlCopied");
    }

    private void CtxCopyPathClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow?.Job.OutputPath is not { } path) return;
        Clipboard.SetText(path);
        Status.Text = L10n.T("PathCopied");
    }

    private async void CtxRenameClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is not { } row || row.Job.OutputPath is not { } path || !File.Exists(path))
        {
            Status.Text = L10n.T("FileMissing");
            return;
        }
        var currentName = Path.GetFileName(path);
        var dialog = new RenameDialog(currentName) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.NewFileName == currentName)
            return;
        var destination = Path.Combine(Path.GetDirectoryName(path)!, dialog.NewFileName);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            Status.Text = L10n.T("RenameExists");
            return;
        }
        await DisplayResult(async () =>
        {
            File.Move(path, destination);
            var updated = await bridge.UpdatePathAsync(row.Job.Id, destination, dialog.NewFileName);
            row.Update(updated);
            if (category != "all" || !string.IsNullOrEmpty(searchQuery)) view.Refresh();
            RefreshProgressWindows();
            return L10n.Format("RenamedTo", dialog.NewFileName);
        });
    }

    private async void CtxMoveToFolderClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is not { } row || row.Job.OutputPath is not { } path || !File.Exists(path))
        {
            Status.Text = L10n.T("FileMissing");
            return;
        }
        var picker = new OpenFolderDialog
        {
            Title = L10n.T("MoveFolderTitle"),
            InitialDirectory = Path.GetDirectoryName(path)
        };
        if (picker.ShowDialog(this) != true)
            return;
        var currentDir = Path.GetFullPath(Path.GetDirectoryName(path)!);
        var targetDir = Path.GetFullPath(picker.FolderName);
        if (string.Equals(currentDir, targetDir, StringComparison.OrdinalIgnoreCase))
            return;

        var fileName = Path.GetFileName(path);
        var destination = UniqueDestinationPath(targetDir, fileName);
        await DisplayResult(async () =>
        {
            File.Move(path, destination);
            var updated = await bridge.UpdatePathAsync(row.Job.Id, destination, Path.GetFileName(destination));
            row.Update(updated);
            RefreshProgressWindows();
            return L10n.Format("MovedTo", destination);
        });
    }

    private static string UniqueDestinationPath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
            return candidate;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 1; ; i++)
        {
            candidate = Path.Combine(directory, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
    }

    private void CtxPropertiesClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is { } row) OpenProgressWindow(row);
    }

    private async void CtxRemoveFromListClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is not { } row) return;
        await DisplayResult(async () =>
        {
            await bridge.RemoveAsync(row.Job.Id, deleteFile: false);
            RemoveRowLocally(row);
            return L10n.T("RemovedFromList");
        });
    }

    private async void CtxDeleteFromDiskClick(object sender, RoutedEventArgs e)
    {
        if (TargetRow is not { } row) return;
        var confirm = new ConfirmDialog(
            L10n.T("DeleteConfirmTitle"),
            L10n.Format("DeleteConfirmBody", row.Name),
            L10n.T("DeleteConfirmAction"),
            L10n.T("ActionCancel"),
            isDanger: true)
        { Owner = this };
        if (confirm.ShowDialog() != true)
            return;
        await DisplayResult(async () =>
        {
            await bridge.RemoveAsync(row.Job.Id, deleteFile: true);
            RemoveRowLocally(row);
            return L10n.T("DeletedFromDisk");
        });
    }

    private void RemoveRowLocally(DownloadRow row)
    {
        if (progressWindows.Remove(row.Job.Id, out var win))
            win.Close();
        rows.Remove(row);
        indexed.Remove(row.Job.Id);
        UpdateCount();
    }

    private void RefreshProgressWindows()
    {
        foreach (var (id, window) in progressWindows)
            if (indexed.TryGetValue(id, out var row))
                window.Refresh(row, shutdownJob == id);
    }

    private void SetShutdown(Guid id, bool enabled)
    {
        if (!enabled && shutdownJob != id)
            return;
        shutdownJob = enabled ? id : null;
        shutdownCountdown = 0;
        ShutdownPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        ShutdownStatus.Text = enabled ? L10n.T("ShutdownPending") : "";
        RefreshProgressWindows();
    }

    private void CancelShutdown(object sender, RoutedEventArgs args)
    {
        if (shutdownJob is { } id) SetShutdown(id, false);
    }

    private void CheckShutdown(Job[] jobs)
    {
        if (shutdownJob is not { } id) return;
        var job = jobs.FirstOrDefault(item => item.Id == id);
        if (job is null || job.Status is "failed" or "cancelled" or "cancelling" or "needs_url")
        {
            SetShutdown(id, false);
            return;
        }
        if (job.Status != "completed" || jobs.Any(item => item.Status is "queued" or "downloading" or "pausing" or "cancelling"))
        {
            shutdownCountdown = 0;
            ShutdownStatus.Text = L10n.T("ShutdownPending");
            return;
        }
        if (shutdownCountdown == 0) shutdownCountdown = Stopwatch.GetTimestamp();
        var seconds = (int)Math.Ceiling(30 - Stopwatch.GetElapsedTime(shutdownCountdown).TotalSeconds);
        if (seconds > 0)
        {
            ShutdownStatus.Text = L10n.Format("ShutdownCountdown", seconds);
            return;
        }
        SetShutdown(id, false);
        _ = DisplayResult(ShutDownWindowsAsync);
    }

    private static async Task<string> ShutDownWindowsAsync()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "/s", "/t", "0" })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException(L10n.T("ShutdownStartError"));
        await process.WaitForExitAsync();
        return process.ExitCode == 0 ? L10n.T("ShutdownAccepted") : L10n.T("ShutdownRejected");
    }

    private async void UpdatePillClick(object sender, RoutedEventArgs e)
    {
        if (availableUpdate is not null)
            await PromptAndInstallUpdateAsync(availableUpdate);
    }

    private async Task CheckForUpdatesAsync(bool silent)
    {
        if (closing || updateDownloading)
            return;

        if (!silent)
        {
            RestoreFromTray();
            Status.Text = L10n.T("UpdateChecking");
        }

        try
        {
            var latest = await AppUpdater.CheckLatestAsync(lifetime.Token);
            if (closing) return;

            availableUpdate = latest;
            if (latest is not null)
            {
                UpdatePill.Content = L10n.Format("UpdatePill", latest.TagName);
                UpdatePill.Visibility = Visibility.Visible;
                if (!silent)
                    await PromptAndInstallUpdateAsync(latest);
            }
            else
            {
                UpdatePill.Visibility = Visibility.Collapsed;
                if (!silent)
                    Status.Text = L10n.T("UpdateUpToDate");
            }
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception ex) when (!closing)
        {
            if (!silent)
                Status.Text = L10n.Format("UpdateFailed", ex.Message);
        }
    }

    private async Task PromptAndInstallUpdateAsync(ReleaseUpdate update)
    {
        if (closing || updateDownloading)
            return;

        RestoreFromTray();
        var sizeText = update.InstallerSizeBytes > 0
            ? $"{update.InstallerSizeBytes / (1024d * 1024d):0.1} MB"
            : "—";
        var body = L10n.Format("UpdateDialogBody", update.TagName, $"v{AppUpdater.CurrentVersion}", sizeText);
        var dialog = new ConfirmDialog(
            L10n.T("UpdateDialogTitle"),
            body,
            L10n.T("UpdateNow"),
            L10n.T("UpdateLater"),
            isDanger: false)
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
            return;

        updateDownloading = true;
        UpdatePill.IsEnabled = false;
        try
        {
            var progress = new Progress<int>(pct =>
            {
                if (!closing)
                    Status.Text = L10n.Format("UpdateDownloading", pct);
            });
            var installerPath = await AppUpdater.DownloadAndVerifyInstallerAsync(
                update,
                progress,
                onVerifying: () => Dispatcher.BeginInvoke(() =>
                {
                    if (!closing) Status.Text = L10n.T("UpdateVerifying");
                }),
                ct: lifetime.Token);

            if (closing) return;
            Status.Text = L10n.T("UpdateLaunching");
            Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
            ExitFromTray();
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception ex) when (!closing)
        {
            Status.Text = L10n.Format("UpdateFailed", ex.Message);
        }
        finally
        {
            updateDownloading = false;
            if (!closing) UpdatePill.IsEnabled = true;
        }
    }

    private async Task DisplayResult(Func<Task<string>> action)
    {
        try { Status.Text = await action(); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private IntPtr ClipboardMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int clipboardUpdate = 0x031D;
        if (message != clipboardUpdate || ClipboardWatch.IsChecked != true) return IntPtr.Zero;
        Dispatcher.BeginInvoke(async () =>
        {
            for (var attempt = 0; attempt < 3 && !closing && ClipboardWatch.IsChecked == true; attempt++)
            {
                try
                {
                    var text = Clipboard.GetText().Trim();
                    if (!DownloadDialog.IsHttpUrl(text))
                    {
                        lastCopiedUrl = null;
                        return;
                    }
                    if (text == lastCopiedUrl) return;
                    lastCopiedUrl = text;
                    pendingClipboard = text;
                    return;
                }
                catch (ExternalException) { await Task.Delay(80); }
            }
        });
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr window);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ILCreateFromPathW([MarshalAs(UnmanagedType.LPWStr)] string pszPath);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);
}
