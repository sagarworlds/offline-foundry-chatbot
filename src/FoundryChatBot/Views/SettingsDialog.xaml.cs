using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using FoundryChatBot.Models;
using FoundryChatBot.Services;

namespace FoundryChatBot.Views;

public partial class SettingsDialog : Window
{
    private readonly ISqliteHistoryService? _sqliteHistoryService;
    public FoundrySettings ResultSettings { get; private set; }

    public SettingsDialog(FoundrySettings currentSettings, ISqliteHistoryService? sqliteHistoryService = null)
    {
        InitializeComponent();
        _sqliteHistoryService = sqliteHistoryService;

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
        TxtSystemPrompt.Text = ResultSettings.SystemPrompt;
        TxtDbPath.Text = ResultSettings.DatabasePath;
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
        if (RbSdk.IsChecked == true)
            ResultSettings.Mode = FoundryExecutionMode.Sdk;
        else if (RbRest.IsChecked == true)
            ResultSettings.Mode = FoundryExecutionMode.Rest;
        else
            ResultSettings.Mode = FoundryExecutionMode.Demo;

        ResultSettings.RestEndpoint = TxtRestEndpoint.Text.Trim();
        ResultSettings.ModelAlias = TxtModelAlias.Text.Trim();
        ResultSettings.Temperature = Math.Round(SliderTemp.Value, 2);
        ResultSettings.SystemPrompt = TxtSystemPrompt.Text.Trim();

        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
