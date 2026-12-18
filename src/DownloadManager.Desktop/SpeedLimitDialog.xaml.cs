using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DownloadManager.Desktop;

public partial class SpeedLimitDialog : Window
{
    internal int ResultKiBPerSecond { get; private set; }

    internal SpeedLimitDialog(int currentKiB)
    {
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        FlowDirection = L10n.CurrentFlowDirection;
        Title = L10n.T("SpeedCustomTitle");
        TitleBarText.Text = L10n.T("SpeedCustomTitle");
        Prompt.Text = L10n.T("SpeedCustomPrompt");
        AutomationProperties.SetName(UnitBox, L10n.T("SpeedCustomUnit"));
        SaveButton.Content = L10n.T("Apply");
        CancelButton.Content = L10n.T("DialogClose");

        if (currentKiB >= 1024)
        {
            UnitBox.SelectedIndex = 1; // MB/s
            SpeedValueBox.Text = (currentKiB / 1024d).ToString("0.##", CultureInfo.InvariantCulture);
        }
        else
        {
            UnitBox.SelectedIndex = 0; // KB/s
            SpeedValueBox.Text = currentKiB.ToString(CultureInfo.InvariantCulture);
        }

        Loaded += (_, _) =>
        {
            SpeedValueBox.Focus();
            SpeedValueBox.SelectAll();
        };
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var raw = SpeedValueBox.Text.Trim().Replace(',', '.');
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) ||
            double.IsNaN(amount) || double.IsInfinity(amount) || amount < 0)
        {
            Feedback.Text = L10n.T("BandwidthInvalid");
            SpeedValueBox.Focus();
            return;
        }
        var isMb = (UnitBox.SelectedItem as ComboBoxItem)?.Tag as string == "MB";
        var kibDouble = isMb ? amount * 1024d : amount;
        if (kibDouble > 1048576d)
        {
            Feedback.Text = L10n.T("BandwidthInvalid");
            SpeedValueBox.Focus();
            return;
        }
        ResultKiBPerSecond = (int)Math.Round(kibDouble, MidpointRounding.AwayFromZero);
        DialogResult = true;
    }
}
