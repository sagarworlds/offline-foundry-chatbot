using System.Windows;

namespace FoundryChatBot.Views;

public partial class RenameSessionDialog : Window
{
    public string? NewTitle { get; private set; }

    public RenameSessionDialog(string currentTitle)
    {
        InitializeComponent();
        TxtTitle.Text = currentTitle;
        Loaded += (_, _) =>
        {
            TxtTitle.Focus();
            TxtTitle.SelectAll();
        };
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string trimmed = TxtTitle.Text.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            MessageBox.Show(this, "Conversation title cannot be empty.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtTitle.Focus();
            return;
        }

        NewTitle = trimmed;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
