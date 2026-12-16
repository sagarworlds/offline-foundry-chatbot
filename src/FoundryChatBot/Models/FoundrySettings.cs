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
    public FoundryExecutionMode Mode { get; set; } = FoundryExecutionMode.Demo;
    public string RestEndpoint { get; set; } = "http://localhost:5272/v1";
    public string ModelAlias { get; set; } = "phi-3.5-mini";
    public double Temperature { get; set; } = 0.7;
    public string SystemPrompt { get; set; } = "You are Foundry AI, an intelligent, helpful, and friendly desktop assistant powered by Microsoft AI Foundry Local. Answer clearly and concisely.";
    public string DatabasePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FoundryChatBot",
        "chat_history.db");
    public bool AutoScroll { get; set; } = true;

    public static string DefaultSettingsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FoundryChatBot",
        "settings.json");
}

public sealed record SettingsDialogResult(FoundrySettings? UpdatedSettings, bool HistoryCleared);
