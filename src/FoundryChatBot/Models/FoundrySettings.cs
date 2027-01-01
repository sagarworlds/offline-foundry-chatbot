using System;
using System.IO;
using System.Text.Json.Serialization;
using FoundryChatBot.Services;

namespace FoundryChatBot.Models;

public enum FoundryExecutionMode
{
    Sdk,    // In-process Microsoft.AI.Foundry.Local SDK
    Rest,   // Local Foundry REST Service (e.g. http://localhost:5272/v1)
    Demo    // Instant Smart Demo / Offline Mode
}

public class FoundrySettings
{
    public const FoundryExecutionMode DefaultMode = FoundryExecutionMode.Demo;
    public const string DefaultRestEndpoint = "http://localhost:5272/v1";
    public const string DefaultModelAlias = "phi-3.5-mini";
    public const double DefaultTemperature = 0.7;
    public const double MinTemperature = 0.0;
    public const double MaxTemperature = 1.0;
    public const double DefaultTopP = 0.95;
    public const double MinTopP = 0.05;
    public const double MaxTopP = 1.0;
    public const int DefaultMaxTokens = 2048;
    public const int MinMaxTokens = 64;
    public const int MaxMaxTokens = 32768;
    public const string DefaultSystemPrompt = "You are Foundry AI, an intelligent, helpful, and friendly desktop assistant powered by Microsoft AI Foundry Local. Answer clearly and concisely.";
    public const bool DefaultAutoScroll = true;

    public static string DefaultAppDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FoundryChatBot");

    public static string DefaultDatabasePath => Path.Combine(
        DefaultAppDataDirectory,
        "chat_history.db");

    public static string DefaultSettingsFilePath => Path.Combine(
        DefaultAppDataDirectory,
        "settings.json");

    public FoundryExecutionMode Mode { get; set; } = DefaultMode;
    public string RestEndpoint { get; set; } = DefaultRestEndpoint;
    public string ModelAlias { get; set; } = DefaultModelAlias;
    public double Temperature { get; set; } = DefaultTemperature;
    public double TopP { get; set; } = DefaultTopP;
    public int MaxTokens { get; set; } = DefaultMaxTokens;
    public string EncryptedRestApiKey { get; set; } = string.Empty;
    public string SystemPrompt { get; set; } = DefaultSystemPrompt;
    public string DatabasePath { get; set; } = DefaultDatabasePath;
    public bool AutoScroll { get; set; } = DefaultAutoScroll;

    [JsonIgnore]
    public bool HasRestApiKey => !string.IsNullOrWhiteSpace(EncryptedRestApiKey);

    public void SetRestApiKey(string? plainTextApiKey)
    {
        EncryptedRestApiKey = string.IsNullOrWhiteSpace(plainTextApiKey)
            ? string.Empty
            : DpapiSecretProtector.Protect(plainTextApiKey.Trim());
    }

    public string GetDecryptedRestApiKey()
    {
        return DpapiSecretProtector.Unprotect(EncryptedRestApiKey);
    }

    /// <summary>
    /// Ensures all settings properties are valid, non-empty where required, and within supported bounds.
    /// </summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(Mode))
        {
            Mode = DefaultMode;
        }

        if (string.IsNullOrWhiteSpace(RestEndpoint))
        {
            RestEndpoint = DefaultRestEndpoint;
        }

        if (string.IsNullOrWhiteSpace(ModelAlias))
        {
            ModelAlias = DefaultModelAlias;
        }

        if (double.IsNaN(Temperature) || double.IsInfinity(Temperature))
        {
            Temperature = DefaultTemperature;
        }
        else
        {
            Temperature = Math.Clamp(Temperature, MinTemperature, MaxTemperature);
            if (Temperature == 0.0)
            {
                Temperature = 0.0;
            }
        }

        if (double.IsNaN(TopP) || double.IsInfinity(TopP))
        {
            TopP = DefaultTopP;
        }
        else
        {
            TopP = Math.Clamp(TopP, MinTopP, MaxTopP);
        }

        MaxTokens = Math.Clamp(MaxTokens, MinMaxTokens, MaxMaxTokens);

        if (string.IsNullOrWhiteSpace(EncryptedRestApiKey))
        {
            EncryptedRestApiKey = string.Empty;
        }
        else if (!EncryptedRestApiKey.StartsWith("dpapi:", StringComparison.Ordinal))
        {
            // Automatically protect any plaintext key inserted manually into settings.json
            SetRestApiKey(EncryptedRestApiKey);
        }

        SystemPrompt ??= DefaultSystemPrompt;

        if (string.IsNullOrWhiteSpace(DatabasePath))
        {
            DatabasePath = DefaultDatabasePath;
        }
    }
}

public sealed record SettingsDialogResult(FoundrySettings? UpdatedSettings, bool HistoryCleared);
