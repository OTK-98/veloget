using System.Windows;
using System.Windows.Media;

namespace DownloadManager.Desktop;

public partial class ConfirmDialog : Window
{
    private static readonly Geometry WarningGeometry = Geometry.Parse("M 12,3 L 22,20 H 2 Z M 12,9.5 V 14.2 M 12,17.2 V 17.4");
    private static readonly Geometry QuestionGeometry = Geometry.Parse("M 12,2 A 10,10 0 1 1 11.99,2 Z M 9.5,9 A 2.5,2.5 0 1 1 12,11.5 V 13.5 M 12,16.8 V 17");

    internal bool IsCheckBoxChecked => OptionCheckBox.IsChecked == true;

    internal ConfirmDialog(string title, string message, string confirmLabel, string cancelLabel,
        bool isDanger = true, string? checkBoxLabel = null, bool checkBoxDefault = false)
    {
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        FlowDirection = L10n.CurrentFlowDirection;
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmLabel;
        CancelButton.Content = cancelLabel;

        if (!isDanger)
        {
            ConfirmButton.Style = (Style)FindResource("Primary");
            IconBadge.Background = new SolidColorBrush(Color.FromRgb(0x16, 0x33, 0x3A));
            IconBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0x8F, 0x9E));
            IconPath.Data = QuestionGeometry;
            IconPath.Stroke = new SolidColorBrush(Color.FromRgb(0x96, 0xE3, 0xC6));
        }
        else
        {
            IconPath.Data = WarningGeometry;
        }

        if (!string.IsNullOrWhiteSpace(checkBoxLabel))
        {
            OptionCheckBox.Content = checkBoxLabel;
            OptionCheckBox.IsChecked = checkBoxDefault;
            OptionCheckBox.Visibility = Visibility.Visible;
        }
    }

    private void ConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
