using System;
using System.IO;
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
        var service = new SettingsService(_settingsPath);
        var input = new FoundrySettings
        {
            Mode = FoundryExecutionMode.Rest,
            RestEndpoint = "http://localhost:9999/v1",
            ModelAlias = "phi-4-mini",
            Temperature = 0.25,
            SystemPrompt = "Be terse.",
            AutoScroll = false
        };

        await service.SaveSettingsAsync(input);
        var loaded = await service.LoadSettingsAsync();

        Assert.Equal(FoundryExecutionMode.Rest, loaded.Mode);
        Assert.Equal("http://localhost:9999/v1", loaded.RestEndpoint);
        Assert.Equal("phi-4-mini", loaded.ModelAlias);
        Assert.Equal(0.25, loaded.Temperature);
        Assert.Equal("Be terse.", loaded.SystemPrompt);
        Assert.False(loaded.AutoScroll);
    }

    [Fact]
    public async Task LoadSettingsAsync_DoesNotOverwriteCorruptSettingsFile()
    {
        const string corruptJson = "{ not-valid-json ";
        await File.WriteAllTextAsync(_settingsPath, corruptJson);

        var service = new SettingsService(_settingsPath);
        var loaded = await service.LoadSettingsAsync();

        Assert.Equal(FoundryExecutionMode.Demo, loaded.Mode);
        Assert.Equal(corruptJson, await File.ReadAllTextAsync(_settingsPath));
    }
}
