using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FoundryChatBot.Models;
using FoundryChatBot.Services;

namespace FoundryChatBot.Views;

public partial class SettingsDialog : Window
{
    private readonly ISqliteHistoryService? _sqliteHistoryService;
    private readonly Func<FoundryExecutionMode, IFoundryAiService>? _serviceResolver;
    private readonly IFoundryModelCatalogService? _catalogService;
    private readonly FoundryRestService? _restService;

    private readonly Dictionary<string, FoundryModelInfo> _sdkModels = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _downloadCts;
    private bool _clearStoredApiKey;

    public FoundrySettings ResultSettings { get; private set; }
    public bool HistoryCleared { get; private set; }

    public SettingsDialog(
        FoundrySettings currentSettings,
        ISqliteHistoryService? sqliteHistoryService = null,
        Func<FoundryExecutionMode, IFoundryAiService>? serviceResolver = null,
        IFoundryModelCatalogService? catalogService = null,
        FoundryRestService? restService = null)
    {
        InitializeComponent();
        _sqliteHistoryService = sqliteHistoryService;
        _serviceResolver = serviceResolver;
        _catalogService = catalogService;
        _restService = restService;

        // Clone current settings
        ResultSettings = new FoundrySettings
        {
            Mode = currentSettings.Mode,
            RestEndpoint = currentSettings.RestEndpoint,
            ModelAlias = currentSettings.ModelAlias,
            Temperature = currentSettings.Temperature,
            TopP = currentSettings.TopP,
            MaxTokens = currentSettings.MaxTokens,
            EncryptedRestApiKey = currentSettings.EncryptedRestApiKey,
            SystemPrompt = currentSettings.SystemPrompt,
            DatabasePath = currentSettings.DatabasePath,
            AutoScroll = currentSettings.AutoScroll
        };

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
        UpdateApiKeyStatusLabel();

        SeedDefaultModelChoices(ResultSettings.ModelAlias);
        CmbModelAlias.Text = ResultSettings.ModelAlias;

        SliderTemp.Value = ResultSettings.Temperature;
        LblTempValue.Text = ResultSettings.Temperature.ToString("0.00", CultureInfo.InvariantCulture);
        SliderTopP.Value = ResultSettings.TopP;
        LblTopPValue.Text = ResultSettings.TopP.ToString("0.00", CultureInfo.InvariantCulture);
        TxtMaxTokens.Text = ResultSettings.MaxTokens.ToString(CultureInfo.InvariantCulture);

        ChkAutoScroll.IsChecked = ResultSettings.AutoScroll;
        TxtSystemPrompt.Text = ResultSettings.SystemPrompt;
        TxtDbPath.Text = ResultSettings.DatabasePath;

        Closed += (_, _) =>
        {
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = null;
        };
    }

    private void SeedDefaultModelChoices(string currentAlias)
    {
        var defaults = new[] { "phi-3.5-mini", "phi-4-mini", "qwen2.5-0.5b", "qwen2.5-1.5b", "mistral-7b" };
        CmbModelAlias.Items.Clear();
        if (!string.IsNullOrWhiteSpace(currentAlias) && !defaults.Contains(currentAlias, StringComparer.OrdinalIgnoreCase))
        {
            CmbModelAlias.Items.Add(currentAlias);
        }
        foreach (var alias in defaults)
        {
            CmbModelAlias.Items.Add(alias);
        }
    }

    private void UpdateApiKeyStatusLabel()
    {
        if (_clearStoredApiKey || string.IsNullOrWhiteSpace(ResultSettings.EncryptedRestApiKey))
        {
            LblApiKeyStatus.Text = "Not set";
            BtnClearApiKey.IsEnabled = false;
        }
        else
        {
            LblApiKeyStatus.Text = "Encrypted key stored (leave blank to keep)";
            BtnClearApiKey.IsEnabled = true;
        }
    }

    private FoundryExecutionMode GetSelectedMode()
    {
        if (RbSdk.IsChecked == true)
            return FoundryExecutionMode.Sdk;
        if (RbRest.IsChecked == true)
            return FoundryExecutionMode.Rest;
        return FoundryExecutionMode.Demo;
    }

    private FoundrySettings BuildDraftSettings()
    {
        int parsedMaxTokens = int.TryParse(TxtMaxTokens.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mt)
            ? mt
            : ResultSettings.MaxTokens;

        var draft = new FoundrySettings
        {
            Mode = GetSelectedMode(),
            RestEndpoint = TxtRestEndpoint.Text.Trim(),
            ModelAlias = CmbModelAlias.Text.Trim(),
            Temperature = Math.Round(SliderTemp.Value, 2),
            TopP = Math.Round(SliderTopP.Value, 2),
            MaxTokens = parsedMaxTokens,
            EncryptedRestApiKey = _clearStoredApiKey ? string.Empty : ResultSettings.EncryptedRestApiKey,
            SystemPrompt = TxtSystemPrompt.Text.Trim(),
            DatabasePath = ResultSettings.DatabasePath,
            AutoScroll = ChkAutoScroll.IsChecked == true
        };

        if (!string.IsNullOrWhiteSpace(PwdRestApiKey.Password))
        {
            draft.SetRestApiKey(PwdRestApiKey.Password);
        }

        return draft;
    }

    private void BtnClearApiKey_Click(object sender, RoutedEventArgs e)
    {
        PwdRestApiKey.Clear();
        _clearStoredApiKey = true;
        UpdateApiKeyStatusLabel();
    }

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

    private async void BtnRefreshModels_Click(object sender, RoutedEventArgs e)
    {
        var draft = BuildDraftSettings();
        string currentText = CmbModelAlias.Text;
        BtnRefreshModels.IsEnabled = false;
        LblModelStatus.Text = "Querying available models...";

        try
        {
            if (draft.Mode == FoundryExecutionMode.Rest && _restService != null)
            {
                var restModels = await _restService.ListModelsAsync(draft);
                if (restModels.Count > 0)
                {
                    CmbModelAlias.Items.Clear();
                    foreach (var m in restModels)
                    {
                        CmbModelAlias.Items.Add(m);
                    }
                    CmbModelAlias.Text = string.IsNullOrWhiteSpace(currentText) ? restModels[0] : currentText;
                    LblModelStatus.Text = $"Loaded {restModels.Count} model(s) from REST endpoint.";
                }
                else
                {
                    LblModelStatus.Text = "No models returned by REST endpoint (check URL or server status).";
                }
                return;
            }

            if (_catalogService != null)
            {
                var catalogModels = await _catalogService.ListAvailableModelsAsync();
                _sdkModels.Clear();

                if (catalogModels.Count > 0)
                {
                    CmbModelAlias.Items.Clear();
                    foreach (var m in catalogModels)
                    {
                        _sdkModels[m.Alias] = m;
                        CmbModelAlias.Items.Add(m.Alias);
                    }
                    CmbModelAlias.Text = string.IsNullOrWhiteSpace(currentText) ? catalogModels[0].Alias : currentText;
                    UpdateSelectedModelStatus(CmbModelAlias.Text);
                }
                else
                {
                    LblModelStatus.Text = "Foundry Local SDK catalog unavailable on this device.";
                }
            }
        }
        catch (Exception ex)
        {
            LblModelStatus.Text = $"Model query failed: {ex.Message}";
        }
        finally
        {
            BtnRefreshModels.IsEnabled = true;
        }
    }

    private void CmbModelAlias_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbModelAlias.SelectedItem is string alias)
        {
            UpdateSelectedModelStatus(alias);
        }
    }

    private void UpdateSelectedModelStatus(string alias)
    {
        if (_sdkModels.TryGetValue(alias.Trim(), out var info))
        {
            string state = info.IsLoaded
                ? "Loaded in memory"
                : info.IsCached
                    ? "Cached locally (ready)"
                    : "Catalog model (not yet downloaded)";
            LblModelStatus.Text = $"{info.Alias} ({info.Id}) — {state}";
        }
    }

    private async void BtnDownloadModel_Click(object sender, RoutedEventArgs e)
    {
        if (_catalogService == null)
            return;

        string alias = CmbModelAlias.Text.Trim();
        if (string.IsNullOrWhiteSpace(alias))
        {
            LblModelStatus.Text = "Enter or select a model alias to download.";
            return;
        }

        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();

        BtnDownloadModel.IsEnabled = false;
        BtnRefreshModels.IsEnabled = false;
        PbModelDownload.Visibility = Visibility.Visible;
        PbModelDownload.Value = 0;
        LblModelStatus.Text = $"Downloading & loading '{alias}'...";

        var progress = new Progress<double>(pct =>
        {
            PbModelDownload.Value = Math.Clamp(pct, 0, 100);
            LblModelStatus.Text = $"Downloading '{alias}': {pct:0}%";
        });

        try
        {
            await _catalogService.DownloadAndLoadModelAsync(alias, progress, _downloadCts.Token);
            PbModelDownload.Value = 100;
            LblModelStatus.Text = $"Model '{alias}' downloaded and loaded.";
        }
        catch (OperationCanceledException)
        {
            LblModelStatus.Text = $"Download cancelled for '{alias}'.";
        }
        catch (Exception ex)
        {
            LblModelStatus.Text = $"Download failed: {ex.Message}";
        }
        finally
        {
            PbModelDownload.Visibility = Visibility.Collapsed;
            BtnDownloadModel.IsEnabled = true;
            BtnRefreshModels.IsEnabled = true;
        }
    }

    private void SliderTemp_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LblTempValue != null)
        {
            LblTempValue.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    private void SliderTopP_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LblTopPValue != null)
        {
            LblTopPValue.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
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
        if (string.IsNullOrWhiteSpace(CmbModelAlias.Text))
        {
            MessageBox.Show(this, "Model Alias cannot be empty.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            CmbModelAlias.Focus();
            return;
        }

        if (!int.TryParse(TxtMaxTokens.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxTokens) ||
            maxTokens < FoundrySettings.MinMaxTokens ||
            maxTokens > FoundrySettings.MaxMaxTokens)
        {
            MessageBox.Show(
                this,
                $"Max Output Tokens must be an integer between {FoundrySettings.MinMaxTokens} and {FoundrySettings.MaxMaxTokens}.",
                "Validation Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            TxtMaxTokens.Focus();
            return;
        }

        var draft = BuildDraftSettings();
        if (draft.Mode == FoundryExecutionMode.Rest &&
            (!Uri.TryCreate(draft.RestEndpoint, UriKind.Absolute, out var uri) ||
             (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            MessageBox.Show(this, "Please enter a valid HTTP or HTTPS REST endpoint URL.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtRestEndpoint.Focus();
            return;
        }

        draft.Normalize();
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
