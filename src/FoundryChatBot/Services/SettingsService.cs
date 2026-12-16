using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

public class SettingsService
{
    private readonly string _filePath;

    public SettingsService(string? customPath = null)
    {
        _filePath = customPath ?? FoundrySettings.DefaultSettingsFilePath;
    }

    public async Task<FoundrySettings> LoadSettingsAsync()
    {
        bool fileExists = File.Exists(_filePath);
        try
        {
            if (fileExists)
            {
                var json = await File.ReadAllTextAsync(_filePath);
                var settings = JsonSerializer.Deserialize<FoundrySettings>(json);
                if (settings != null)
                {
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            LogError("LoadSettings", ex);
        }

        var defaultSettings = new FoundrySettings();
        // Do not overwrite an existing malformed settings file so the user can inspect/recover it
        if (!fileExists)
        {
            await SaveSettingsAsync(defaultSettings);
        }
        return defaultSettings;
    }

    public async Task SaveSettingsAsync(FoundrySettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(_filePath, json);
        }
        catch (Exception ex)
        {
            LogError("SaveSettings", ex);
        }
    }

    private static void LogError(string context, Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FoundryChatBot");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string logFile = Path.Combine(dir, "crash.log");
            File.AppendAllText(logFile, $"[{DateTime.UtcNow:u}] [SettingsService:{context}] {ex}\n\n");
        }
        catch
        {
            // Ignore logging failures
        }
    }
}
