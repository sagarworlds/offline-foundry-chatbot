using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using FoundryChatBot.Models;
using FoundryChatBot.Services;

namespace FoundryChatBot.Views;

public partial class SettingsDialog : Window
{
    private readonly ISqliteHistoryService? _sqliteHistoryService;
    private readonly Func<FoundryExecutionMode, IFoundryAiService>? _serviceResolver;

    public FoundrySettings ResultSettings { get; private set; }
    public bool HistoryCleared { get; private set; }

    public SettingsDialog(
        FoundrySettings currentSettings,
        ISqliteHistoryService? sqliteHistoryService = null,
        Func<FoundryExecutionMode, IFoundryAiService>? serviceResolver = null)
    {
        InitializeComponent();
        _sqliteHistoryService = sqliteHistoryService;
        _serviceResolver = serviceResolver;

        // Clone current settings
        ResultSettings = new FoundrySettings
        {
            Mode = currentSettings.Mode,
            RestEndpoint = currentSettings.RestEndpoint,
            ModelAlias = currentSettings.ModelAlias,
            Temperature = currentSettings.Temperature,
            SystemPrompt = currentSettings.SystemPrompt,
            DatabasePath = currentSettings.DatabasePath,
            AutoScroll = currentSettings.AutoScroll
        };

        // Populate controls
        switch (ResultSettings.Mode)
        {
            case FoundryExecutionMode.Sdk:
                RbSdk.IsChecked = true;
                break;
            case FoundryExecutionMode.Rest:
                RbRest.IsChecked = true;
                break;
            default:
                RbDemo.IsChecked = true;
                break;
        }

        TxtRestEndpoint.Text = ResultSettings.RestEndpoint;
        TxtModelAlias.Text = ResultSettings.ModelAlias;
        SliderTemp.Value = ResultSettings.Temperature;
        LblTempValue.Text = ResultSettings.Temperature.ToString("0.00");
        ChkAutoScroll.IsChecked = ResultSettings.AutoScroll;
        TxtSystemPrompt.Text = ResultSettings.SystemPrompt;
        TxtDbPath.Text = ResultSettings.DatabasePath;
    }

    private FoundryExecutionMode GetSelectedMode()
    {
        if (RbSdk.IsChecked == true)
            return FoundryExecutionMode.Sdk;
        if (RbRest.IsChecked == true)
            return FoundryExecutionMode.Rest;
        return FoundryExecutionMode.Demo;
    }

    private FoundrySettings BuildDraftSettings() => new()
    {
        Mode = GetSelectedMode(),
        RestEndpoint = TxtRestEndpoint.Text.Trim(),
        ModelAlias = TxtModelAlias.Text.Trim(),
        Temperature = Math.Round(SliderTemp.Value, 2),
        SystemPrompt = TxtSystemPrompt.Text.Trim(),
        DatabasePath = ResultSettings.DatabasePath,
        AutoScroll = ChkAutoScroll.IsChecked == true
    };

    private async void BtnTestConnection_Click(object sender, RoutedEventArgs e)
    {
        if (_serviceResolver == null)
            return;

        var draft = BuildDraftSettings();
        if (draft.Mode == FoundryExecutionMode.Rest &&
            (!Uri.TryCreate(draft.RestEndpoint, UriKind.Absolute, out var uri) ||
             (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            LblConnectionStatus.Foreground = Brushes.IndianRed;
            LblConnectionStatus.Text = "Invalid HTTP/HTTPS URL";
            return;
        }

        BtnTestConnection.IsEnabled = false;
        LblConnectionStatus.Foreground = Brushes.LightGray;
        LblConnectionStatus.Text = "Testing...";

        try
        {
            var service = _serviceResolver(draft.Mode);
            bool ok = await service.TestConnectionAsync(draft);
            if (ok)
            {
                LblConnectionStatus.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                LblConnectionStatus.Text = "Connected";
            }
            else
            {
                LblConnectionStatus.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                LblConnectionStatus.Text = "Connection failed";
            }
        }
        catch (Exception ex)
        {
            LblConnectionStatus.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            LblConnectionStatus.Text = $"Error: {ex.Message}";
        }
        finally
        {
            BtnTestConnection.IsEnabled = true;
        }
    }

    private void SliderTemp_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LblTempValue != null)
        {
            LblTempValue.Text = e.NewValue.ToString("0.00");
        }
    }

    private void BtnOpenDbFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.GetDirectoryName(ResultSettings.DatabasePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
            else
            {
                MessageBox.Show(this, "Directory does not exist yet.", "Foundry ChatBot", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open directory: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnClearDb_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(this,
            "Are you sure you want to delete all saved conversations and chat messages from the SQLite database?\nThis action cannot be undone.",
            "Confirm Database Reset",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm == MessageBoxResult.Yes && _sqliteHistoryService != null)
        {
            try
            {
                await _sqliteHistoryService.ClearAllHistoryAsync();
                HistoryCleared = true;
                MessageBox.Show(this, "SQLite database cleared successfully!", "Database Reset", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Failed to clear database: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var draft = BuildDraftSettings();

        if (string.IsNullOrWhiteSpace(draft.ModelAlias))
        {
            MessageBox.Show(this, "Model Alias cannot be empty.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtModelAlias.Focus();
            return;
        }

        if (draft.Mode == FoundryExecutionMode.Rest &&
            (!Uri.TryCreate(draft.RestEndpoint, UriKind.Absolute, out var uri) ||
             (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            MessageBox.Show(this, "Please enter a valid HTTP or HTTPS REST endpoint URL.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtRestEndpoint.Focus();
            return;
        }

        ResultSettings = draft;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
