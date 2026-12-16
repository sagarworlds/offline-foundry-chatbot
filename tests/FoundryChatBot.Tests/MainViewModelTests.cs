using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using FoundryChatBot.ViewModels;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FoundryChatBot.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly string _settingsPath;

    public MainViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "FoundryVmTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "vm_test.db");
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeAiService : IFoundryAiService
    {
        private readonly Func<CancellationToken, IAsyncEnumerable<string>> _streamFactory;

        public FakeAiService(Func<CancellationToken, IAsyncEnumerable<string>> streamFactory)
        {
            _streamFactory = streamFactory;
        }

        public string ProviderName => "Fake AI";

        public IAsyncEnumerable<string> StreamResponseAsync(
            IEnumerable<ChatMessage> history,
            string userPrompt,
            FoundrySettings settings,
            CancellationToken cancellationToken = default)
            => _streamFactory(cancellationToken);

        public Task<bool> TestConnectionAsync(FoundrySettings settings) => Task.FromResult(true);
    }

    private MainViewModel CreateViewModel(IFoundryAiService? demoService = null, Action<string>? copyAction = null)
    {
        var history = new SqliteHistoryService();
        var settingsService = new SettingsService(_settingsPath);
        var defaultSettings = new FoundrySettings
        {
            Mode = FoundryExecutionMode.Demo,
            DatabasePath = _dbPath
        };
        settingsService.SaveSettingsAsync(defaultSettings).GetAwaiter().GetResult();

        var ai = demoService ?? new FakeAiService(_ => SimpleStream("Hello", " world"));
        return new MainViewModel(history, settingsService, ai, ai, ai, copyAction);
    }

    private static async IAsyncEnumerable<string> SimpleStream(params string[] tokens)
    {
        foreach (var t in tokens)
        {
            await Task.Yield();
            yield return t;
        }
    }

    [Fact]
    public async Task SendMessageAsync_AutoTitlesFirstMessageOnly_AndPersists()
    {
        var vm = CreateViewModel();
        await vm.InitializeAsync();

        vm.UserInput = "First prompt question";
        await vm.SendMessageAsync();

        Assert.Equal("First prompt question", vm.CurrentSession!.Title);
        Assert.Equal(2, vm.Messages.Count);
        Assert.Equal("Hello world", vm.Messages[1].Content);
        Assert.Equal(MessageStatus.Completed, vm.Messages[1].Status);

        vm.UserInput = "Second follow up";
        await vm.SendMessageAsync();

        Assert.Equal("First prompt question", vm.CurrentSession.Title);
        Assert.Equal(4, vm.Messages.Count);
    }

    [Fact]
    public async Task SwitchingSessionMidStream_CancelsStreamAndSavesToOriginalSession()
    {
        var firstTokenSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<string> ControlledStream([EnumeratorCancellation] CancellationToken ct)
        {
            yield return "Partial";
            firstTokenSent.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }

        var vm = CreateViewModel(new FakeAiService(ControlledStream));
        await vm.InitializeAsync();

        var sessionA = vm.CurrentSession!;
        await vm.CreateNewSessionAsync();
        var sessionB = vm.CurrentSession!;
        Assert.NotEqual(sessionA.Id, sessionB.Id);

        vm.UserInput = "Trigger slow stream";
        var generationTask = vm.SendMessageAsync();
        await firstTokenSent.Task;

        // Switch back to sessionA mid-stream
        vm.CurrentSession = sessionA;
        await generationTask;

        // Allow LoadSessionMessagesSafeAsync to finish
        await Task.Delay(100);

        Assert.Equal(sessionA.Id, vm.CurrentSession.Id);
        Assert.Empty(vm.Messages); // sessionA had no messages

        var historyCheck = new SqliteHistoryService();
        await historyCheck.InitializeAsync(_dbPath);
        var sessionBMessages = await historyCheck.GetMessagesAsync(sessionB.Id);
        Assert.Equal(2, sessionBMessages.Count);
        Assert.Equal("Partial", sessionBMessages[1].Content);
    }

    [Fact]
    public async Task OpenSettingsAsync_WhenHistoryCleared_ResetsSessionsAndMessages()
    {
        var vm = CreateViewModel();
        await vm.InitializeAsync();

        vm.UserInput = "Message to clear";
        await vm.SendMessageAsync();
        Assert.Equal(2, vm.Messages.Count);

        vm.RequestOpenSettingsDialog += _ => Task.FromResult<SettingsDialogResult?>(
            new SettingsDialogResult(null, HistoryCleared: true));

        await vm.OpenSettingsAsync();

        Assert.Single(vm.Sessions);
        Assert.Empty(vm.Messages);
        Assert.Equal("SQLite history cleared", vm.StatusText);
    }

    [Fact]
    public void CopyMessageCommand_WhenClipboardThrowsExternalException_ShowsRetryNotice()
    {
        var vm = CreateViewModel(copyAction: _ => throw new ExternalException("Clipboard locked"));
        var msg = new ChatMessage { Role = MessageRole.Assistant, Content = "Copy me" };

        vm.CopyMessageCommand.Execute(msg);

        Assert.Equal("Clipboard busy, please retry", vm.CopyNotification);
    }
}
