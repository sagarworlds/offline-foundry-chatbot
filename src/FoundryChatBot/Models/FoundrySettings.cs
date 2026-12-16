using System;
using System.IO;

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
    public string SystemPrompt { get; set; } = DefaultSystemPrompt;
    public string DatabasePath { get; set; } = DefaultDatabasePath;
    public bool AutoScroll { get; set; } = DefaultAutoScroll;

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

        SystemPrompt ??= DefaultSystemPrompt;

        if (string.IsNullOrWhiteSpace(DatabasePath))
        {
            DatabasePath = DefaultDatabasePath;
        }
    }
}

public sealed record SettingsDialogResult(FoundrySettings? UpdatedSettings, bool HistoryCleared);
