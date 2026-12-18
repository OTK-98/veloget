using System.IO;
using System.Windows;

namespace DownloadManager.Desktop;

public partial class RenameDialog : Window
{
    internal string NewFileName { get; private set; } = "";

    internal RenameDialog(string currentName)
    {
        InitializeComponent();
        WindowStyleHelper.AttachRoundedCorners(this);
        FlowDirection = L10n.CurrentFlowDirection;
        Title = L10n.T("RenameTitle");
        TitleBarText.Text = L10n.T("RenameTitle");
        Prompt.Text = L10n.T("RenamePrompt");
        SaveButton.Content = L10n.T("Apply");
        CancelButton.Content = L10n.T("DialogClose");
        FileNameBox.Text = currentName;
        Loaded += (_, _) =>
        {
            FileNameBox.Focus();
            var dot = currentName.LastIndexOf('.');
            FileNameBox.Select(0, dot > 0 ? dot : currentName.Length);
        };
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var candidate = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate) ||
            candidate.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            candidate.Contains('/') || candidate.Contains('\\') ||
            candidate is "." or "..")
        {
            Feedback.Text = L10n.T("RenameInvalid");
            FileNameBox.Focus();
            return;
        }
        NewFileName = candidate;
        DialogResult = true;
    }
}
