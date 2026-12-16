using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using FoundryChatBot.Models;
using FoundryChatBot.Services;

namespace FoundryChatBot.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly ISqliteHistoryService _historyService;
    private readonly SettingsService _settingsService;
    private readonly IFoundryAiService _localSdkService;
    private readonly IFoundryAiService _restService;
    private readonly IFoundryAiService _demoService;
    private readonly Action<string> _copyToClipboard;

    private FoundrySettings _settings = new();
    private ConversationSession? _currentSession;
    private string _userInput = string.Empty;
    private bool _isGenerating = false;
    private bool _isThinking = false;
    private string _statusText = "Ready";
    private bool _isSidebarOpen = true;
    private string? _copyNotification = null;

    private CancellationTokenSource? _generationCts;
    private Task? _activeGenerationTask;
    private int _sessionLoadVersion = 0;
    private int _copyToastVersion = 0;
    private bool _suppressSessionLoad = false;

    public ObservableCollection<ChatMessage> Messages { get; } = new();
    public ObservableCollection<ConversationSession> Sessions { get; } = new();

    public FoundrySettings Settings
    {
        get => _settings;
        set => SetProperty(ref _settings, value);
    }

    public ConversationSession? CurrentSession
    {
        get => _currentSession;
        set
        {
            if (SetProperty(ref _currentSession, value))
            {
                OnPropertyChanged(nameof(CanSend));
                CommandManager.InvalidateRequerySuggested();
                if (value != null && !_suppressSessionLoad)
                {
                    int version = ++_sessionLoadVersion;
                    _ = LoadSessionMessagesSafeAsync(value.Id, version);
                }
            }
        }
    }

    public string UserInput
    {
        get => _userInput;
        set
        {
            if (SetProperty(ref _userInput, value))
            {
                OnPropertyChanged(nameof(CanSend));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool IsGenerating
    {
        get => _isGenerating;
        set
        {
            if (SetProperty(ref _isGenerating, value))
            {
                OnPropertyChanged(nameof(CanSend));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool IsThinking
    {
        get => _isThinking;
        set => SetProperty(ref _isThinking, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public bool IsSidebarOpen
    {
        get => _isSidebarOpen;
        set => SetProperty(ref _isSidebarOpen, value);
    }

    public string? CopyNotification
    {
        get => _copyNotification;
        set => SetProperty(ref _copyNotification, value);
    }

    public bool HasMessages => Messages.Count > 0;
    public bool CanSend => !IsGenerating && !string.IsNullOrWhiteSpace(UserInput) && CurrentSession != null;

    public string CurrentEngineName => Settings.Mode switch
    {
        FoundryExecutionMode.Sdk => "Foundry Local SDK",
        FoundryExecutionMode.Rest => "Foundry Local REST",
        _ => "Foundry Local Demo"
    };

    public ICommand SendMessageCommand { get; }
    public ICommand StopGenerationCommand { get; }
    public ICommand NewSessionCommand { get; }
    public ICommand SelectSessionCommand { get; }
    public ICommand DeleteSessionCommand { get; }
    public ICommand ClearCurrentChatCommand { get; }
    public ICommand CopyMessageCommand { get; }
    public ICommand SendQuickPromptCommand { get; }
    public ICommand ToggleSidebarCommand { get; }

    public event Action? RequestScrollToBottom;
    public event Func<FoundrySettings, Task<SettingsDialogResult?>>? RequestOpenSettingsDialog;

    public MainViewModel(
        ISqliteHistoryService historyService,
        SettingsService settingsService,
        IFoundryAiService localSdkService,
        IFoundryAiService restService,
        IFoundryAiService demoService,
        Action<string>? copyToClipboard = null)
    {
        _historyService = historyService;
        _settingsService = settingsService;
        _localSdkService = localSdkService;
        _restService = restService;
        _demoService = demoService;
        _copyToClipboard = copyToClipboard ?? (text => Clipboard.SetText(text));

        SendMessageCommand = new AsyncRelayCommand(SendMessageAsync, () => CanSend, HandleCommandError);
        StopGenerationCommand = new RelayCommand(StopGeneration, () => IsGenerating);
        NewSessionCommand = new AsyncRelayCommand(CreateNewSessionAsync, onError: HandleCommandError);
        SelectSessionCommand = new RelayCommand(param =>
        {
            if (param is ConversationSession session)
            {
                CurrentSession = session;
            }
        });
        DeleteSessionCommand = new AsyncRelayCommand(async param =>
        {
            if (param is ConversationSession session)
            {
                await DeleteSessionAsync(session);
            }
        }, onError: HandleCommandError);
        ClearCurrentChatCommand = new AsyncRelayCommand(ClearCurrentChatAsync, onError: HandleCommandError);
        CopyMessageCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg && !string.IsNullOrEmpty(msg.Content))
            {
                try
                {
                    _copyToClipboard(msg.Content);
                    _ = ShowCopyFeedbackAsync("Copied to clipboard!");
                }
                catch (ExternalException)
                {
                    _ = ShowCopyFeedbackAsync("Clipboard busy, please retry");
                }
            }
        });
        SendQuickPromptCommand = new AsyncRelayCommand(async param =>
        {
            if (!IsGenerating && param is string prompt && !string.IsNullOrWhiteSpace(prompt))
            {
                UserInput = prompt;
                await SendMessageAsync();
            }
        }, param => !IsGenerating && param is string p && !string.IsNullOrWhiteSpace(p), HandleCommandError);
        ToggleSidebarCommand = new RelayCommand(() => IsSidebarOpen = !IsSidebarOpen);

        Messages.CollectionChanged += (s, e) => OnPropertyChanged(nameof(HasMessages));
    }

    private void HandleCommandError(Exception ex)
    {
        StatusText = $"Error: {ex.Message}";
    }

    public async Task InitializeAsync()
    {
        StatusText = "Loading settings & history...";
        Settings = await _settingsService.LoadSettingsAsync();

        await _historyService.InitializeAsync(Settings.DatabasePath);

        var sessions = await _historyService.GetSessionsAsync();
        Sessions.Clear();
        foreach (var s in sessions)
        {
            Sessions.Add(s);
        }

        if (Sessions.Count > 0)
        {
            var first = Sessions.First();
            _suppressSessionLoad = true;
            try
            {
                CurrentSession = first;
            }
            finally
            {
                _suppressSessionLoad = false;
            }
            await LoadSessionMessagesAsync(first.Id, ++_sessionLoadVersion);
        }
        else
        {
            await CreateNewSessionAsync();
        }

        StatusText = $"{CurrentEngineName} Ready";
        OnPropertyChanged(nameof(CurrentEngineName));
    }

    public async Task CreateNewSessionAsync()
    {
        await StopAndWaitForGenerationAsync();

        var newSession = await _historyService.CreateSessionAsync("New Conversation", Settings.ModelAlias);
        Sessions.Insert(0, newSession);
        _suppressSessionLoad = true;
        try
        {
            CurrentSession = newSession;
        }
        finally
        {
            _suppressSessionLoad = false;
        }
        Messages.Clear();
        StatusText = "New conversation started";
    }

    private async Task LoadSessionMessagesSafeAsync(string sessionId, int version)
    {
        try
        {
            await LoadSessionMessagesAsync(sessionId, version);
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to load messages: {ex.Message}";
        }
    }

    private async Task LoadSessionMessagesAsync(string sessionId, int version)
    {
        await StopAndWaitForGenerationAsync();

        if (version != _sessionLoadVersion || CurrentSession?.Id != sessionId)
            return;

        var msgs = await _historyService.GetMessagesAsync(sessionId);

        if (version != _sessionLoadVersion || CurrentSession?.Id != sessionId)
            return;

        Messages.Clear();
        foreach (var m in msgs)
        {
            Messages.Add(m);
        }
        RequestScrollToBottom?.Invoke();
    }

    public Task SendMessageAsync()
    {
        if (string.IsNullOrWhiteSpace(UserInput) || IsGenerating || CurrentSession == null)
            return Task.CompletedTask;

        var task = SendMessageInternalAsync(CurrentSession, UserInput.Trim());
        _activeGenerationTask = task;
        return task;
    }

    private async Task SendMessageInternalAsync(ConversationSession targetSession, string prompt)
    {
        UserInput = string.Empty;

        // Auto-title session on its first message if it still has a default title
        if (Messages.Count == 0 && (targetSession.Title == "New Conversation" || targetSession.Title == "New Chat"))
        {
            string newTitle = prompt.Length > 28 ? prompt.Substring(0, 28) + "..." : prompt;
            targetSession.Title = newTitle;
            await _historyService.UpdateSessionTitleAsync(targetSession.Id, newTitle);
        }

        var userMessage = new ChatMessage
        {
            SessionId = targetSession.Id,
            Role = MessageRole.User,
            Content = prompt,
            Timestamp = DateTime.UtcNow,
            Status = MessageStatus.Completed
        };

        if (CurrentSession?.Id == targetSession.Id)
        {
            Messages.Add(userMessage);
            RequestScrollToBottom?.Invoke();
        }
        await _historyService.SaveMessageAsync(targetSession.Id, userMessage);
        targetSession.UpdatedAt = DateTime.UtcNow;
        MoveSessionToTop(targetSession);

        var historySnapshot = Messages
            .Where(m => m.SessionId == targetSession.Id && m.Id != userMessage.Id)
            .ToList();

        var assistantMessage = new ChatMessage
        {
            SessionId = targetSession.Id,
            Role = MessageRole.Assistant,
            Content = string.Empty,
            Timestamp = DateTime.UtcNow,
            Status = MessageStatus.Streaming
        };

        if (CurrentSession?.Id == targetSession.Id)
        {
            Messages.Add(assistantMessage);
            RequestScrollToBottom?.Invoke();
        }

        IsGenerating = true;
        IsThinking = true;
        StatusText = "Thinking...";

        _generationCts = new CancellationTokenSource();
        var ct = _generationCts.Token;

        var aiService = GetActiveAiService();
        var contentBuilder = new StringBuilder();

        try
        {
            var tokenStream = aiService.StreamResponseAsync(historySnapshot, prompt, Settings, ct);

            bool isFirstToken = true;
            await foreach (var token in tokenStream.WithCancellation(ct))
            {
                if (isFirstToken)
                {
                    IsThinking = false;
                    if (CurrentSession?.Id == targetSession.Id)
                        StatusText = "Streaming response...";
                    isFirstToken = false;
                }

                contentBuilder.Append(token);
                assistantMessage.Content = contentBuilder.ToString();
                if (Settings.AutoScroll && CurrentSession?.Id == targetSession.Id)
                {
                    RequestScrollToBottom?.Invoke();
                }
            }

            assistantMessage.Status = MessageStatus.Completed;
            if (CurrentSession?.Id == targetSession.Id)
                StatusText = "Response complete";
        }
        catch (OperationCanceledException)
        {
            assistantMessage.Status = MessageStatus.Completed;
            if (CurrentSession?.Id == targetSession.Id)
                StatusText = "Generation stopped";
        }
        catch (Exception ex)
        {
            assistantMessage.Content = (contentBuilder.Length > 0 ? contentBuilder.ToString() + "\n\n" : "") +
                                       $"[Error: {ex.Message}]";
            assistantMessage.Status = MessageStatus.Error;
            if (CurrentSession?.Id == targetSession.Id)
                StatusText = "Generation failed";
        }
        finally
        {
            IsThinking = false;
            IsGenerating = false;
            await _historyService.SaveMessageAsync(targetSession.Id, assistantMessage);
            targetSession.UpdatedAt = DateTime.UtcNow;
            _generationCts?.Dispose();
            _generationCts = null;
            _activeGenerationTask = null;
            if (Settings.AutoScroll && CurrentSession?.Id == targetSession.Id)
            {
                RequestScrollToBottom?.Invoke();
            }
        }
    }

    private void MoveSessionToTop(ConversationSession session)
    {
        int idx = Sessions.IndexOf(session);
        if (idx > 0)
        {
            _suppressSessionLoad = true;
            try
            {
                Sessions.Move(idx, 0);
                if (_currentSession != session)
                {
                    _currentSession = session;
                    OnPropertyChanged(nameof(CurrentSession));
                }
            }
            finally
            {
                _suppressSessionLoad = false;
            }
        }
    }

    private void StopGeneration()
    {
        _generationCts?.Cancel();
    }

    private async Task StopAndWaitForGenerationAsync()
    {
        _generationCts?.Cancel();
        var task = _activeGenerationTask;
        if (task != null)
        {
            try
            {
                await task;
            }
            catch
            {
                // Generation exceptions are already handled in SendMessageInternalAsync
            }
        }
    }

    public async Task ClearCurrentChatAsync()
    {
        if (CurrentSession == null)
            return;

        await StopAndWaitForGenerationAsync();

        var sessionToReplace = CurrentSession;
        Messages.Clear();
        await _historyService.DeleteSessionAsync(sessionToReplace.Id);
        var freshSession = await _historyService.CreateSessionAsync("New Conversation", Settings.ModelAlias);

        _suppressSessionLoad = true;
        try
        {
            int index = Sessions.IndexOf(sessionToReplace);
            if (index >= 0)
            {
                Sessions[index] = freshSession;
            }
            else
            {
                Sessions.Insert(0, freshSession);
            }
            CurrentSession = freshSession;
        }
        finally
        {
            _suppressSessionLoad = false;
        }
        StatusText = "Chat cleared";
    }

    public async Task DeleteSessionAsync(ConversationSession session)
    {
        if (CurrentSession?.Id == session.Id)
        {
            await StopAndWaitForGenerationAsync();
        }

        await _historyService.DeleteSessionAsync(session.Id);
        Sessions.Remove(session);

        if (CurrentSession?.Id == session.Id)
        {
            if (Sessions.Count > 0)
            {
                CurrentSession = Sessions.First();
            }
            else
            {
                await CreateNewSessionAsync();
            }
        }
    }

    public async Task OpenSettingsAsync()
    {
        if (RequestOpenSettingsDialog != null)
        {
            var result = await RequestOpenSettingsDialog(Settings);
            if (result == null)
                return;

            if (result.HistoryCleared)
            {
                await StopAndWaitForGenerationAsync();
                Messages.Clear();
                Sessions.Clear();
                await CreateNewSessionAsync();
                StatusText = "SQLite history cleared";
            }

            if (result.UpdatedSettings != null)
            {
                Settings = result.UpdatedSettings;
                await _settingsService.SaveSettingsAsync(Settings);
                OnPropertyChanged(nameof(CurrentEngineName));
                StatusText = $"{CurrentEngineName} configured";
            }
        }
    }

    public IFoundryAiService GetActiveAiService(FoundryExecutionMode? modeOverride = null) =>
        (modeOverride ?? Settings.Mode) switch
        {
            FoundryExecutionMode.Sdk => _localSdkService,
            FoundryExecutionMode.Rest => _restService,
            _ => _demoService
        };

    private async Task ShowCopyFeedbackAsync(string message)
    {
        int version = ++_copyToastVersion;
        CopyNotification = message;
        await Task.Delay(2000);
        if (version == _copyToastVersion)
        {
            CopyNotification = null;
        }
    }
}
