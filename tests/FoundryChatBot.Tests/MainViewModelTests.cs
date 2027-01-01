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

[CollectionDefinition("Sqlite", DisableParallelization = true)]
public sealed class SqliteTestCollection
{
}

[Collection("Sqlite")]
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
        public string ProviderName { get; }

        public FakeAiService(
            Func<CancellationToken, IAsyncEnumerable<string>> streamFactory,
            string providerName = "Fake AI")
        {
            _streamFactory = streamFactory;
            ProviderName = providerName;
        }

        public IAsyncEnumerable<string> StreamResponseAsync(
            IEnumerable<ChatMessage> history,
            string userPrompt,
            FoundrySettings settings,
            CancellationToken cancellationToken = default)
            => _streamFactory(cancellationToken);

        public Task<bool> TestConnectionAsync(FoundrySettings settings) => Task.FromResult(true);
    }

    private (MainViewModel ViewModel, SqliteHistoryService History) CreateViewModel(
        IFoundryAiService? demoService = null,
        IFoundryAiService? sdkService = null,
        IFoundryAiService? restService = null,
        Action<string>? copyAction = null)
    {
        var history = new SqliteHistoryService();
        var settingsService = new SettingsService(_settingsPath);
        var defaultSettings = new FoundrySettings
        {
            Mode = FoundryExecutionMode.Demo,
            DatabasePath = _dbPath
        };
        settingsService.SaveSettingsAsync(defaultSettings).GetAwaiter().GetResult();

        var demo = demoService ?? new FakeAiService(_ => SimpleStream("Hello", " world"), "Demo");
        var sdk = sdkService ?? demo;
        var rest = restService ?? demo;
        var vm = new MainViewModel(history, settingsService, sdk, rest, demo, copyAction);
        return (vm, history);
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
        var (vm, _) = CreateViewModel();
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

        var (vm, _) = CreateViewModel(new FakeAiService(ControlledStream));
        await vm.InitializeAsync();

        var sessionA = vm.CurrentSession!;
        await vm.CreateNewSessionAsync();
        var sessionB = vm.CurrentSession!;
        Assert.NotEqual(sessionA.Id, sessionB.Id);

        vm.UserInput = "Trigger slow stream";
        var generationTask = vm.SendMessageAsync();
        await firstTokenSent.Task;

        var sessionALoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.RequestScrollToBottom += () => sessionALoaded.TrySetResult();

        // Switch back to sessionA mid-stream
        vm.CurrentSession = sessionA;
        await generationTask;
        await sessionALoaded.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(sessionA.Id, vm.CurrentSession.Id);
        Assert.Empty(vm.Messages); // sessionA had no messages

        using var historyCheck = new SqliteHistoryService();
        await historyCheck.InitializeAsync(_dbPath);
        var sessionBMessages = await historyCheck.GetMessagesAsync(sessionB.Id);
        Assert.Equal(2, sessionBMessages.Count);
        Assert.Equal("Partial", sessionBMessages[1].Content);
    }

    [Fact]
    public async Task OpenSettingsAsync_WhenHistoryCleared_ClearsSqliteAndResetsSessionsAndMessages()
    {
        var (vm, history) = CreateViewModel();
        await vm.InitializeAsync();

        vm.UserInput = "Message to clear";
        await vm.SendMessageAsync();
        Assert.Equal(2, vm.Messages.Count);
        string oldSessionId = vm.CurrentSession!.Id;

        vm.RequestOpenSettingsDialog += async _ =>
        {
            await history.ClearAllHistoryAsync();
            return new SettingsDialogResult(null, HistoryCleared: true);
        };

        await vm.OpenSettingsAsync();

        Assert.Single(vm.Sessions);
        Assert.NotEqual(oldSessionId, vm.CurrentSession!.Id);
        Assert.Empty(vm.Messages);
        Assert.Equal("SQLite history cleared", vm.StatusText);

        var persistedSessions = await history.GetSessionsAsync();
        Assert.Single(persistedSessions);
        Assert.Equal(vm.CurrentSession.Id, persistedSessions[0].Id);
        Assert.Empty(await history.GetMessagesAsync(oldSessionId));
    }

    [Fact]
    public async Task DeleteSessionAsync_WhenSelectedItemResetsToNullOnRemove_SelectsNextOrCreatesFresh()
    {
        var (vm, _) = CreateViewModel();
        await vm.InitializeAsync();

        var sessionA = vm.CurrentSession!;
        await vm.CreateNewSessionAsync();
        var sessionB = vm.CurrentSession!;

        // Simulate WPF ListBox TwoWay SelectedItem binding clearing CurrentSession when selected item is removed.
        vm.Sessions.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove &&
                e.OldItems != null &&
                e.OldItems.Contains(vm.CurrentSession))
            {
                vm.CurrentSession = null;
            }
        };

        await vm.DeleteSessionAsync(sessionB);

        Assert.NotNull(vm.CurrentSession);
        Assert.Equal(sessionA.Id, vm.CurrentSession!.Id);
        Assert.Single(vm.Sessions);

        await vm.DeleteSessionAsync(sessionA);

        Assert.NotNull(vm.CurrentSession);
        Assert.Single(vm.Sessions);
        Assert.NotEqual(sessionA.Id, vm.CurrentSession!.Id);
    }

    [Fact]
    public async Task StopGenerationCommand_StopsActiveStreamAndMarksCompleted()
    {
        var firstToken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<string> SlowStream([EnumeratorCancellation] CancellationToken ct)
        {
            yield return "Chunk1";
            firstToken.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }

        var (vm, _) = CreateViewModel(new FakeAiService(SlowStream));
        await vm.InitializeAsync();

        vm.UserInput = "Start";
        var task = vm.SendMessageAsync();
        await firstToken.Task;

        Assert.True(vm.StopGenerationCommand.CanExecute(null));
        vm.StopGenerationCommand.Execute(null);
        await task;

        Assert.False(vm.IsGenerating);
        Assert.Equal("Generation stopped", vm.StatusText);
        Assert.Equal(MessageStatus.Completed, vm.Messages[1].Status);
        Assert.Equal("Chunk1", vm.Messages[1].Content);
    }

    [Fact]
    public async Task ClearCurrentChatAsync_ReplacesSessionAndClearsMessages()
    {
        var (vm, _) = CreateViewModel();
        await vm.InitializeAsync();

        string originalId = vm.CurrentSession!.Id;
        vm.UserInput = "Some message";
        await vm.SendMessageAsync();
        Assert.Equal(2, vm.Messages.Count);

        await vm.ClearCurrentChatAsync();

        Assert.Empty(vm.Messages);
        Assert.Single(vm.Sessions);
        Assert.NotEqual(originalId, vm.CurrentSession!.Id);
        Assert.Equal("Chat cleared", vm.StatusText);
    }

    [Fact]
    public async Task SendQuickPromptCommand_DisabledWhenNoCurrentSession_AndSendsWhenSessionExists()
    {
        var (vm, _) = CreateViewModel();
        Assert.False(vm.SendQuickPromptCommand.CanExecute("Quick question"));

        await vm.InitializeAsync();
        Assert.True(vm.SendQuickPromptCommand.CanExecute("Quick question"));

        var asyncCmd = Assert.IsType<AsyncRelayCommand>(vm.SendQuickPromptCommand);
        await asyncCmd.ExecuteAsync("Quick question");

        Assert.Equal(2, vm.Messages.Count);
        Assert.Equal("Quick question", vm.Messages[0].Content);
        Assert.Equal("Hello world", vm.Messages[1].Content);
    }

    [Fact]
    public async Task SendMessageAsync_WhenAiServiceThrows_SetsErrorStatusAndPersists()
    {
        async IAsyncEnumerable<string> FailingStream([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return "Before";
            throw new InvalidOperationException("Engine crashed");
        }

        var (vm, _) = CreateViewModel(new FakeAiService(FailingStream));
        await vm.InitializeAsync();

        vm.UserInput = "Trigger error";
        await vm.SendMessageAsync();

        Assert.False(vm.IsGenerating);
        Assert.Equal("Generation failed", vm.StatusText);
        Assert.Equal(MessageStatus.Error, vm.Messages[1].Status);
        Assert.Contains("Engine crashed", vm.Messages[1].Content);
    }

    [Fact]
    public void GetActiveAiService_RoutesToConfiguredExecutionMode()
    {
        var sdk = new FakeAiService(_ => SimpleStream("sdk"), "SDK");
        var rest = new FakeAiService(_ => SimpleStream("rest"), "REST");
        var demo = new FakeAiService(_ => SimpleStream("demo"), "DEMO");

        var (vm, _) = CreateViewModel(demoService: demo, sdkService: sdk, restService: rest);

        Assert.Same(demo, vm.GetActiveAiService(FoundryExecutionMode.Demo));
        Assert.Same(sdk, vm.GetActiveAiService(FoundryExecutionMode.Sdk));
        Assert.Same(rest, vm.GetActiveAiService(FoundryExecutionMode.Rest));
    }

    [Fact]
    public void CopyMessageCommand_WhenClipboardThrowsExternalException_ShowsRetryNotice()
    {
        var (vm, _) = CreateViewModel(copyAction: _ => throw new ExternalException("Clipboard locked"));
        var msg = new ChatMessage { Role = MessageRole.Assistant, Content = "Copy me" };

        vm.CopyMessageCommand.Execute(msg);

        Assert.Equal("Clipboard busy, please retry", vm.CopyNotification);
    }

    [Fact]
    public async Task SearchRenameRegenerateEditAndExport_WorkEndToEnd()
    {
        int callCount = 0;
        var (vm, history) = CreateViewModel(new FakeAiService(_ =>
        {
            int n = Interlocked.Increment(ref callCount);
            return SimpleStream($"Reply #{n}");
        }));
        await vm.InitializeAsync();

        var session1 = vm.CurrentSession!;
        vm.UserInput = "First topic";
        await vm.SendMessageAsync();
        await vm.RenameSessionAsync(session1, "Renamed Topic");
        Assert.Equal("Renamed Topic", session1.Title);

        await vm.CreateNewSessionAsync();
        var session2 = vm.CurrentSession!;
        vm.UserInput = "Second topic";
        await vm.SendMessageAsync();

        // Search filters sessions without breaking active selection
        await vm.SearchSessionsAsync("Renamed");
        Assert.Single(vm.Sessions);
        Assert.Equal(session1.Id, vm.Sessions[0].Id);

        await vm.SearchSessionsAsync("");
        Assert.Equal(2, vm.Sessions.Count);

        // Regenerate assistant message in session2
        vm.CurrentSession = session2;
        var assistantMsg = vm.Messages[1];
        await vm.RegenerateResponseAsync(assistantMsg);
        Assert.Equal(2, vm.Messages.Count);
        Assert.Equal("Reply #3", vm.Messages[1].Content);

        // Edit and resend user message in session2
        var userMsg = vm.Messages[0];
        await vm.EditAndResendAsync(userMsg, "Edited prompt");
        Assert.Equal(2, vm.Messages.Count);
        Assert.Equal("Edited prompt", vm.Messages[0].Content);
        Assert.Equal("Reply #4", vm.Messages[1].Content);

        var persisted = await history.GetMessagesAsync(session2.Id);
        Assert.Equal(2, persisted.Count);
        Assert.Equal("Edited prompt", persisted[0].Content);

        // Markdown export formatting
        string md = MainViewModel.BuildMarkdownExport(session2, vm.Messages);
        Assert.Contains("# ", md);
        Assert.Contains("Edited prompt", md);
        Assert.Contains("Reply #4", md);
    }
}
