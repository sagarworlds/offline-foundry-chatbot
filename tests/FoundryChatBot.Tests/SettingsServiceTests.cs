using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using Xunit;

namespace FoundryChatBot.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "FoundrySettingsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAndLoadSettingsAsync_RoundTripsAllProperties()
    {
        using var service = new SettingsService(_settingsPath);
        string customDb = Path.Combine(_tempDir, "custom.db");
        var input = new FoundrySettings
        {
            Mode = FoundryExecutionMode.Rest,
            RestEndpoint = "http://localhost:9999/v1",
            ModelAlias = "phi-4-mini",
            Temperature = 0.25,
            TopP = 0.85,
            MaxTokens = 4096,
            SystemPrompt = "Be terse.",
            DatabasePath = customDb,
            AutoScroll = false
        };
        input.SetRestApiKey("sk-secret-key-123");

        await service.SaveSettingsAsync(input);
        string rawJson = await File.ReadAllTextAsync(_settingsPath);
        Assert.DoesNotContain("sk-secret-key-123", rawJson);
        Assert.Contains("dpapi:", rawJson);

        var loaded = await service.LoadSettingsAsync();

        Assert.Equal(FoundryExecutionMode.Rest, loaded.Mode);
        Assert.Equal("http://localhost:9999/v1", loaded.RestEndpoint);
        Assert.Equal("phi-4-mini", loaded.ModelAlias);
        Assert.Equal(0.25, loaded.Temperature);
        Assert.Equal(0.85, loaded.TopP);
        Assert.Equal(4096, loaded.MaxTokens);
        Assert.Equal("sk-secret-key-123", loaded.GetDecryptedRestApiKey());
        Assert.Equal("Be terse.", loaded.SystemPrompt);
        Assert.Equal(customDb, loaded.DatabasePath);
        Assert.False(loaded.AutoScroll);
    }

    [Fact]
    public async Task LoadSettingsAsync_CreatesDefaultFileWhenMissing()
    {
        Assert.False(File.Exists(_settingsPath));
        using var service = new SettingsService(_settingsPath);

        var loaded = await service.LoadSettingsAsync();

        Assert.True(File.Exists(_settingsPath));
        Assert.Equal(FoundryExecutionMode.Demo, loaded.Mode);
        Assert.Equal(FoundrySettings.DefaultModelAlias, loaded.ModelAlias);
    }

    [Fact]
    public async Task LoadSettingsAsync_DoesNotOverwriteCorruptSettingsFile()
    {
        const string corruptJson = "{ not-valid-json ";
        await File.WriteAllTextAsync(_settingsPath, corruptJson);

        using var service = new SettingsService(_settingsPath);
        var loaded = await service.LoadSettingsAsync();

        Assert.Equal(FoundryExecutionMode.Demo, loaded.Mode);
        Assert.Equal(corruptJson, await File.ReadAllTextAsync(_settingsPath));
    }

    [Fact]
    public async Task LoadSettingsAsync_NormalizesNullAndOutOfBoundsValues()
    {
        const string json = """
            {
              "Mode": 999,
              "RestEndpoint": null,
              "ModelAlias": "   ",
              "Temperature": 4.2,
              "SystemPrompt": null,
              "DatabasePath": ""
            }
            """;
        await File.WriteAllTextAsync(_settingsPath, json);

        using var service = new SettingsService(_settingsPath);
        var loaded = await service.LoadSettingsAsync();

        Assert.Equal(FoundrySettings.DefaultMode, loaded.Mode);
        Assert.Equal(FoundrySettings.DefaultRestEndpoint, loaded.RestEndpoint);
        Assert.Equal(FoundrySettings.DefaultModelAlias, loaded.ModelAlias);
        Assert.Equal(FoundrySettings.MaxTemperature, loaded.Temperature);
        Assert.Equal(FoundrySettings.DefaultSystemPrompt, loaded.SystemPrompt);
        Assert.Equal(FoundrySettings.DefaultDatabasePath, loaded.DatabasePath);
    }

    [Fact]
    public async Task SaveSettingsAsync_ConcurrentSaves_ProduceValidJson()
    {
        using var service = new SettingsService(_settingsPath);
        var tasks = Enumerable.Range(0, 10).Select(i => service.SaveSettingsAsync(new FoundrySettings
        {
            ModelAlias = $"model-{i}",
            Temperature = 0.1 * (i % 10)
        }));

        await Task.WhenAll(tasks);

        var loaded = await service.LoadSettingsAsync();
        Assert.StartsWith("model-", loaded.ModelAlias);
    }
}
