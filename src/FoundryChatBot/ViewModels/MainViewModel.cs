using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using Microsoft.Data.Sqlite;

namespace FoundryChatBot.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly ISqliteHistoryService _historyService;
    private readonly SettingsService _settingsService;
    private readonly IFoundryAiService _localSdkService;
    private readonly IFoundryAiService _restService;
    private readonly IFoundryAiService _demoService;
    private readonly Action<string> _copyToClipboard;
    private readonly object _ctsLock = new();

    private FoundrySettings _settings = new();
    private ConversationSession? _currentSession;
    private string _userInput = string.Empty;
    private string _searchQuery = string.Empty;
    private bool _isGenerating = false;
    private bool _isThinking = false;
    private string _statusText = "Ready";
    private bool _isSidebarOpen = true;
    private string? _copyNotification = null;

    private CancellationTokenSource? _generationCts;
    private Task? _activeGenerationTask;
    private string? _activeGenerationSessionId;
    private long _generationSequence;
    private long _currentGenerationId;

    private int _sessionLoadVersion = 0;
    private CancellationTokenSource? _sessionLoadCts;
    private Task? _activeSessionLoadTask;
    private bool _isLoadingSession;

    private CancellationTokenSource? _searchCts;
    private int _searchVersion;

    private int _isWaitingToSend;
    private long _pendingSendEpoch;
    private int _isClearingChat;
    private int _isOpeningSettings;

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
            if (Equals(_currentSession, value))
                return;

            _currentSession = value;
            if (!_suppressSessionLoad)
            {
                CancelPendingSessionLoad();
                Messages.Clear();
                if (value != null)
                {
                    _ = StartTrackedSessionLoadAsync(value.Id, swallowErrors: true);
                }
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSend));
            RelayCommand.InvalidateRequerySuggested();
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
                RelayCommand.InvalidateRequerySuggested();
            }
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                OnPropertyChanged(nameof(HasSearchQuery));
                _ = DebouncedSearchSessionsAsync(value);
            }
        }
    }

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool IsGenerating
    {
        get => _isGenerating;
        set
        {
            if (SetProperty(ref _isGenerating, value))
            {
                OnPropertyChanged(nameof(CanSend));
                RelayCommand.InvalidateRequerySuggested();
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
    public ICommand RenameSessionCommand { get; }
    public ICommand ClearCurrentChatCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand CopyMessageCommand { get; }
    public ICommand CopyTextCommand { get; }
    public ICommand RegenerateResponseCommand { get; }
    public ICommand BeginEditMessageCommand { get; }
    public ICommand CommitEditMessageCommand { get; }
    public ICommand CancelEditMessageCommand { get; }
    public ICommand ExportConversationCommand { get; }
    public ICommand SendQuickPromptCommand { get; }
    public ICommand ToggleSidebarCommand { get; }

    public event Action? RequestScrollToBottom;
    public event Func<FoundrySettings, Task<SettingsDialogResult?>>? RequestOpenSettingsDialog;
    public event Func<ConversationSession, Task<string?>>? RequestRenameSessionDialog;
    public event Func<string, string, Task<string?>>? RequestExportMarkdownDialog;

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
        RenameSessionCommand = new AsyncRelayCommand(async param =>
        {
            if (param is ConversationSession session && RequestRenameSessionDialog != null)
            {
                string? newTitle = await RequestRenameSessionDialog(session);
                if (!string.IsNullOrWhiteSpace(newTitle))
                {
                    await RenameSessionAsync(session, newTitle);
                }
            }
        }, onError: HandleCommandError);
        ClearCurrentChatCommand = new AsyncRelayCommand(ClearCurrentChatAsync, onError: HandleCommandError);
        ClearSearchCommand = new RelayCommand(() => SearchQuery = string.Empty, () => HasSearchQuery);
        CopyMessageCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg && !string.IsNullOrEmpty(msg.Content))
            {
                CopyTextToClipboard(msg.Content);
            }
        });
        CopyTextCommand = new RelayCommand(param =>
        {
            if (param is string text && !string.IsNullOrEmpty(text))
            {
                CopyTextToClipboard(text);
            }
        });
        RegenerateResponseCommand = new AsyncRelayCommand(
            async param => await RegenerateResponseAsync(param as ChatMessage),
            param => !IsGenerating && CurrentSession != null && HasMessages,
            HandleCommandError);
        BeginEditMessageCommand = new RelayCommand(param =>
        {
            if (!IsGenerating && param is ChatMessage msg && msg.IsUser)
            {
                foreach (var m in Messages)
                {
                    m.IsEditing = false;
                }
                msg.EditDraft = msg.Content;
                msg.IsEditing = true;
            }
        }, param => !IsGenerating && param is ChatMessage m && m.IsUser);
        CommitEditMessageCommand = new AsyncRelayCommand(
            async param =>
            {
                if (param is ChatMessage msg)
                {
                    string updated = msg.EditDraft;
                    msg.IsEditing = false;
                    await EditAndResendAsync(msg, updated);
                }
            },
            param => !IsGenerating && param is ChatMessage m && m.IsUser && !string.IsNullOrWhiteSpace(m.EditDraft),
            HandleCommandError);
        CancelEditMessageCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg)
            {
                msg.IsEditing = false;
                msg.EditDraft = string.Empty;
            }
        });
        ExportConversationCommand = new AsyncRelayCommand(ExportCurrentConversationAsync, () => CurrentSession != null && HasMessages, HandleCommandError);
        SendQuickPromptCommand = new AsyncRelayCommand(async param =>
        {
            if (!IsGenerating && CurrentSession != null && param is string prompt && !string.IsNullOrWhiteSpace(prompt))
            {
                UserInput = prompt;
                await SendMessageAsync();
            }
        }, param => !IsGenerating && CurrentSession != null && param is string p && !string.IsNullOrWhiteSpace(p), HandleCommandError);
        ToggleSidebarCommand = new RelayCommand(() => IsSidebarOpen = !IsSidebarOpen);

        Messages.CollectionChanged += (s, e) =>
        {
            OnPropertyChanged(nameof(HasMessages));
            RelayCommand.InvalidateRequerySuggested();
        };
    }

    private void CopyTextToClipboard(string text)
    {
        try
        {
            _copyToClipboard(text);
            _ = ShowCopyFeedbackAsync("Copied to clipboard!");
        }
        catch (ExternalException)
        {
            _ = ShowCopyFeedbackAsync("Clipboard busy, please retry");
        }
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
            SetCurrentSessionWithoutLoading(first);
            await StartTrackedSessionLoadAsync(first.Id, swallowErrors: false);
        }
        else
        {
            await CreateNewSessionAsync();
        }

        StatusText = $"{CurrentEngineName} Ready";
        OnPropertyChanged(nameof(CurrentEngineName));
    }

    private async Task DebouncedSearchSessionsAsync(string query)
    {
        int version = ++_searchVersion;
        var cts = new CancellationTokenSource();
        var prev = Interlocked.Exchange(ref _searchCts, cts);
        if (prev != null)
        {
            try { prev.Cancel(); } catch (ObjectDisposedException) { }
            prev.Dispose();
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(query))
            {
                await Task.Delay(150, cts.Token);
            }

            if (version != _searchVersion || cts.IsCancellationRequested)
                return;

            await SearchSessionsAsync(query);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer search query
        }
        catch (Exception ex)
        {
            StatusText = $"Search failed: {ex.Message}";
        }
        finally
        {
            Interlocked.CompareExchange(ref _searchCts, null, cts);
            cts.Dispose();
        }
    }

    public async Task SearchSessionsAsync(string query)
    {
        var results = await _historyService.SearchSessionsAsync(query);
        var activeSession = CurrentSession;

        _suppressSessionLoad = true;
        try
        {
            Sessions.Clear();
            foreach (var s in results)
            {
                if (activeSession != null && string.Equals(s.Id, activeSession.Id, StringComparison.Ordinal))
                {
                    // Reuse existing active instance so bindings and selection stay synchronized
                    activeSession.Title = s.Title;
                    activeSession.UpdatedAt = s.UpdatedAt;
                    activeSession.ModelAlias = s.ModelAlias;
                    Sessions.Add(activeSession);
                }
                else
                {
                    Sessions.Add(s);
                }
            }

            if (activeSession != null && Sessions.Contains(activeSession))
            {
                _currentSession = activeSession;
                OnPropertyChanged(nameof(CurrentSession));
            }
        }
        finally
        {
            _suppressSessionLoad = false;
        }
    }

    public async Task RenameSessionAsync(ConversationSession session, string newTitle)
    {
        if (session == null || string.IsNullOrWhiteSpace(newTitle))
            return;

        string trimmed = newTitle.Trim();
        session.Title = trimmed;
        await _historyService.UpdateSessionTitleAsync(session.Id, trimmed);
        session.UpdatedAt = DateTime.UtcNow;
        StatusText = "Conversation renamed";
    }

    public async Task CreateNewSessionAsync()
    {
        Interlocked.Increment(ref _pendingSendEpoch);
        await StopAndWaitForGenerationAsync();
        CancelPendingSessionLoad();

        var newSession = await _historyService.CreateSessionAsync("New Conversation", Settings.ModelAlias);
        CancelPendingSessionLoad();
        Sessions.Insert(0, newSession);
        SetCurrentSessionWithoutLoading(newSession);
        Messages.Clear();
        StatusText = "New conversation started";
    }

    private void SetCurrentSessionWithoutLoading(ConversationSession? session)
    {
        _suppressSessionLoad = true;
        try
        {
            CurrentSession = session;
        }
        finally
        {
            _suppressSessionLoad = false;
        }
    }

    private void CancelPendingSessionLoad()
    {
        ++_sessionLoadVersion;
        _isLoadingSession = false;
        _activeSessionLoadTask = null;

        var cts = Interlocked.Exchange(ref _sessionLoadCts, null);
        if (cts != null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by completing load task
            }
        }
    }

    private Task StartTrackedSessionLoadAsync(string sessionId, bool swallowErrors)
    {
        CancelPendingSessionLoad();
        int version = _sessionLoadVersion;
        var cts = new CancellationTokenSource();
        _sessionLoadCts = cts;
        _isLoadingSession = true;

        var task = LoadSessionMessagesTrackedAsync(sessionId, version, cts, swallowErrors);
        if (!task.IsCompleted && version == _sessionLoadVersion)
        {
            _activeSessionLoadTask = task;
        }
        return task;
    }

    private async Task LoadSessionMessagesTrackedAsync(
        string sessionId,
        int version,
        CancellationTokenSource cts,
        bool swallowErrors)
    {
        var ct = cts.Token;
        try
        {
            if (swallowErrors)
            {
                await LoadSessionMessagesSafeAsync(sessionId, version, ct);
            }
            else
            {
                await LoadSessionMessagesAsync(sessionId, version, ct);
            }
        }
        finally
        {
            if (version == _sessionLoadVersion)
            {
                _isLoadingSession = false;
                _activeSessionLoadTask = null;
            }
            Interlocked.CompareExchange(ref _sessionLoadCts, null, cts);
            cts.Dispose();
        }
    }

    private async Task LoadSessionMessagesSafeAsync(string sessionId, int version, CancellationToken ct)
    {
        try
        {
            await LoadSessionMessagesAsync(sessionId, version, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || version != _sessionLoadVersion)
        {
            // Stale load was cancelled by a newer session switch or reset.
        }
        catch (Exception ex)
        {
            if (version == _sessionLoadVersion && CurrentSession?.Id == sessionId)
            {
                StatusText = $"Failed to load messages: {ex.Message}";
            }
        }
    }

    private async Task LoadSessionMessagesAsync(string sessionId, int version, CancellationToken ct)
    {
        await StopAndWaitForGenerationAsync();

        if (ct.IsCancellationRequested || version != _sessionLoadVersion || CurrentSession?.Id != sessionId)
            return;

        var msgs = await _historyService.GetMessagesAsync(sessionId);

        if (ct.IsCancellationRequested || version != _sessionLoadVersion || CurrentSession?.Id != sessionId)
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

        if (_activeSessionLoadTask is { IsCompleted: false } || _isLoadingSession)
            return SendMessageAfterLoadAsync();

        return StartGenerationTask();
    }

    private async Task SendMessageAfterLoadAsync()
    {
        if (Interlocked.CompareExchange(ref _isWaitingToSend, 1, 0) != 0)
            return;

        string? requestedSessionId = CurrentSession?.Id;
        long sendEpoch = Interlocked.Read(ref _pendingSendEpoch);
        Task generationTask;

        try
        {
            while (_activeSessionLoadTask is { IsCompleted: false } pendingLoad)
            {
                try
                {
                    await pendingLoad;
                }
                catch
                {
                    // Load errors are handled by LoadSessionMessagesSafeAsync or propagated to their direct caller.
                }
            }

            if (sendEpoch != Interlocked.Read(ref _pendingSendEpoch) ||
                requestedSessionId == null ||
                CurrentSession == null ||
                !string.Equals(CurrentSession.Id, requestedSessionId, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(UserInput) ||
                IsGenerating)
            {
                return;
            }

            generationTask = StartGenerationTask();
        }
        finally
        {
            Interlocked.Exchange(ref _isWaitingToSend, 0);
        }

        await generationTask;
    }

    private Task StartGenerationTask()
    {
        if (string.IsNullOrWhiteSpace(UserInput) || IsGenerating || CurrentSession == null)
            return Task.CompletedTask;

        var targetSession = CurrentSession;
        var prompt = UserInput.Trim();
        UserInput = string.Empty;

        return LaunchGenerationPipelineAsync(targetSession, prompt, addNewUserMessage: true);
    }

    private Task LaunchGenerationPipelineAsync(
        ConversationSession targetSession,
        string prompt,
        bool addNewUserMessage)
    {
        long generationId = Interlocked.Increment(ref _generationSequence);
        var task = ExecuteGenerationAsync(targetSession, prompt, addNewUserMessage, generationId);
        lock (_ctsLock)
        {
            if (_currentGenerationId == generationId && !task.IsCompleted)
            {
                _activeGenerationTask = task;
            }
        }
        return task;
    }

    private async Task ExecuteGenerationAsync(
        ConversationSession targetSession,
        string prompt,
        bool addNewUserMessage,
        long generationId)
    {
        var newCts = new CancellationTokenSource();
        CancellationTokenSource? previousCts;
        lock (_ctsLock)
        {
            _currentGenerationId = generationId;
            _activeGenerationSessionId = targetSession.Id;
            previousCts = Interlocked.Exchange(ref _generationCts, newCts);
        }
        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Previous CTS already disposed
            }
            previousCts.Dispose();
        }

        var ct = newCts.Token;

        bool shouldAutoTitle = addNewUserMessage &&
                               !Messages.Any(m => m.SessionId == targetSession.Id) &&
                               (targetSession.Title == "New Conversation" || targetSession.Title == "New Chat");

        List<ChatMessage> historySnapshot;
        if (addNewUserMessage)
        {
            historySnapshot = Messages
                .Where(m => m.SessionId == targetSession.Id)
                .ToList();
        }
        else
        {
            // When regenerating an assistant response, exclude the last user message that acts as userPrompt
            var sessionMsgs = Messages.Where(m => m.SessionId == targetSession.Id).ToList();
            if (sessionMsgs.Count > 0 && sessionMsgs[^1].Role == MessageRole.User)
            {
                sessionMsgs.RemoveAt(sessionMsgs.Count - 1);
            }
            historySnapshot = sessionMsgs;
        }

        IsGenerating = true;
        IsThinking = true;
        StatusText = "Thinking...";

        ChatMessage? assistantMessage = null;
        var contentBuilder = new StringBuilder();

        try
        {
            ct.ThrowIfCancellationRequested();

            if (shouldAutoTitle)
            {
                string newTitle = prompt.Length > 28 ? prompt.Substring(0, 28) + "..." : prompt;
                targetSession.Title = newTitle;
                await _historyService.UpdateSessionTitleAsync(targetSession.Id, newTitle);
            }

            ct.ThrowIfCancellationRequested();

            if (addNewUserMessage)
            {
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
            }

            ct.ThrowIfCancellationRequested();

            assistantMessage = new ChatMessage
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

            var aiService = GetActiveAiService();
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
            if (assistantMessage != null)
            {
                assistantMessage.Status = MessageStatus.Completed;
            }
            if (CurrentSession?.Id == targetSession.Id)
                StatusText = "Generation stopped";
        }
        catch (Exception ex)
        {
            if (assistantMessage != null)
            {
                assistantMessage.Content = (contentBuilder.Length > 0 ? contentBuilder.ToString() + "\n\n" : "") +
                                           $"[Error: {ex.Message}]";
                assistantMessage.Status = MessageStatus.Error;
            }
            if (CurrentSession?.Id == targetSession.Id)
                StatusText = assistantMessage != null ? "Generation failed" : $"Error: {ex.Message}";
        }
        finally
        {
            IsThinking = false;

            if (assistantMessage != null)
            {
                try
                {
                    await _historyService.SaveMessageAsync(targetSession.Id, assistantMessage);
                    targetSession.UpdatedAt = DateTime.UtcNow;
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
                {
                    Trace.TraceWarning($"Skipped saving assistant message for deleted session {targetSession.Id}: {ex.Message}");
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"Failed to save assistant message for session {targetSession.Id}: {ex}");
                    if (CurrentSession?.Id == targetSession.Id)
                        StatusText = $"Failed to save message: {ex.Message}";
                }
            }

            CancellationTokenSource? ctsToDispose;
            lock (_ctsLock)
            {
                ctsToDispose = ReferenceEquals(_generationCts, newCts)
                    ? Interlocked.Exchange(ref _generationCts, null)
                    : null;

                if (_currentGenerationId == generationId)
                {
                    _currentGenerationId = 0;
                    _activeGenerationSessionId = null;
                    _activeGenerationTask = null;
                }
            }
            ctsToDispose?.Dispose();

            IsGenerating = false;

            if (Settings.AutoScroll && CurrentSession?.Id == targetSession.Id)
            {
                RequestScrollToBottom?.Invoke();
            }
        }
    }

    public async Task RegenerateResponseAsync(ChatMessage? assistantMessage = null)
    {
        if (IsGenerating || CurrentSession == null || _isLoadingSession)
            return;

        var targetAssistant = assistantMessage ?? Messages.LastOrDefault(m => m.IsAssistant);
        if (targetAssistant == null)
            return;

        int assistantIdx = Messages.IndexOf(targetAssistant);
        if (assistantIdx < 0)
            return;

        ChatMessage? precedingUser = null;
        for (int i = assistantIdx - 1; i >= 0; i--)
        {
            if (Messages[i].IsUser)
            {
                precedingUser = Messages[i];
                break;
            }
        }

        if (precedingUser == null || string.IsNullOrWhiteSpace(precedingUser.Content))
            return;

        var session = CurrentSession;
        var toRemove = Messages.Skip(assistantIdx).ToList();
        foreach (var msg in toRemove)
        {
            Messages.Remove(msg);
        }

        await _historyService.DeleteMessagesByIdsAsync(session.Id, toRemove.Select(m => m.Id));
        await LaunchGenerationPipelineAsync(session, precedingUser.Content, addNewUserMessage: false);
    }

    public async Task EditAndResendAsync(ChatMessage userMessage, string updatedPrompt)
    {
        if (IsGenerating || CurrentSession == null || _isLoadingSession)
            return;

        if (userMessage == null || !userMessage.IsUser || string.IsNullOrWhiteSpace(updatedPrompt))
            return;

        int userIdx = Messages.IndexOf(userMessage);
        if (userIdx < 0)
            return;

        var session = CurrentSession;
        var toRemove = Messages.Skip(userIdx).ToList();
        foreach (var msg in toRemove)
        {
            Messages.Remove(msg);
        }

        await _historyService.DeleteMessagesByIdsAsync(session.Id, toRemove.Select(m => m.Id));
        await LaunchGenerationPipelineAsync(session, updatedPrompt.Trim(), addNewUserMessage: true);
    }

    public static string BuildMarkdownExport(ConversationSession session, IReadOnlyList<ChatMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(messages);

        var sb = new StringBuilder();
        sb.AppendLine($"# {session.Title}");
        sb.AppendLine();
        sb.AppendLine($"- **Model:** `{session.ModelAlias}`");
        sb.AppendLine($"- **Created:** {session.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"- **Updated:** {session.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        foreach (var msg in messages)
        {
            string speaker = msg.Role switch
            {
                MessageRole.User => "User",
                MessageRole.Assistant => "Foundry Assistant",
                _ => "System"
            };
            sb.AppendLine($"### {speaker} ({msg.FormattedTime})");
            sb.AppendLine();
            sb.AppendLine(msg.Content);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public async Task ExportCurrentConversationAsync()
    {
        if (CurrentSession == null || Messages.Count == 0 || RequestExportMarkdownDialog == null)
            return;

        string safeName = string.Concat(CurrentSession.Title.Select(c =>
            System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = "conversation";

        string markdown = BuildMarkdownExport(CurrentSession, Messages.ToList());
        string? savedPath = await RequestExportMarkdownDialog($"{safeName}.md", markdown);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            StatusText = $"Exported to {System.IO.Path.GetFileName(savedPath)}";
        }
    }

    private void MoveSessionToTop(ConversationSession session)
    {
        int idx = Sessions.IndexOf(session);
        if (idx > 0)
        {
            bool wasCurrent = string.Equals(_currentSession?.Id, session.Id, StringComparison.Ordinal);
            _suppressSessionLoad = true;
            try
            {
                Sessions.Move(idx, 0);
                if (wasCurrent && _currentSession == null)
                {
                    _currentSession = session;
                    OnPropertyChanged(nameof(CurrentSession));
                    OnPropertyChanged(nameof(CanSend));
                    RelayCommand.InvalidateRequerySuggested();
                }
            }
            finally
            {
                _suppressSessionLoad = false;
            }
        }
    }

    private void CancelGeneration()
    {
        lock (_ctsLock)
        {
            var cts = _generationCts;
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // CTS already disposed concurrently
                }
            }
        }
    }

    private void StopGeneration()
    {
        CancelGeneration();
    }

    private async Task StopAndWaitForGenerationAsync()
    {
        CancelGeneration();

        Task? task;
        lock (_ctsLock)
        {
            task = _activeGenerationTask;
        }

        if (task != null)
        {
            try
            {
                await task;
            }
            catch
            {
                // Generation exceptions are already handled in ExecuteGenerationAsync
            }
        }
    }

    public async Task ClearCurrentChatAsync()
    {
        if (CurrentSession == null)
            return;

        if (Interlocked.CompareExchange(ref _isClearingChat, 1, 0) != 0)
            return;

        try
        {
            Interlocked.Increment(ref _pendingSendEpoch);
            await StopAndWaitForGenerationAsync();

            var sessionToReplace = CurrentSession;
            if (sessionToReplace == null)
                return;

            CancelPendingSessionLoad();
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
        finally
        {
            Interlocked.Exchange(ref _isClearingChat, 0);
        }
    }

    public async Task DeleteSessionAsync(ConversationSession session)
    {
        if (session == null)
            return;

        bool isGeneratingForSession;
        lock (_ctsLock)
        {
            isGeneratingForSession = string.Equals(_activeGenerationSessionId, session.Id, StringComparison.Ordinal);
        }

        if (isGeneratingForSession || string.Equals(CurrentSession?.Id, session.Id, StringComparison.Ordinal))
        {
            await StopAndWaitForGenerationAsync();
        }

        if (string.Equals(CurrentSession?.Id, session.Id, StringComparison.Ordinal))
        {
            CancelPendingSessionLoad();
        }

        await _historyService.DeleteSessionAsync(session.Id);

        bool wasCurrent = string.Equals(CurrentSession?.Id, session.Id, StringComparison.Ordinal);
        Sessions.Remove(session);

        if (wasCurrent)
        {
            Interlocked.Increment(ref _pendingSendEpoch);
            CancelPendingSessionLoad();
            Messages.Clear();

            if (Sessions.Count > 0)
            {
                var nextSession = Sessions.First();
                SetCurrentSessionWithoutLoading(nextSession);
                await StartTrackedSessionLoadAsync(nextSession.Id, swallowErrors: false);
            }
            else
            {
                await CreateNewSessionAsync();
            }
        }
    }

    public async Task OpenSettingsAsync()
    {
        if (RequestOpenSettingsDialog == null)
            return;

        if (Interlocked.CompareExchange(ref _isOpeningSettings, 1, 0) != 0)
            return;

        try
        {
            Interlocked.Increment(ref _pendingSendEpoch);
            await StopAndWaitForGenerationAsync();
            CancelPendingSessionLoad();

            var result = await RequestOpenSettingsDialog(Settings);
            if (result == null)
                return;

            if (result.HistoryCleared)
            {
                await StopAndWaitForGenerationAsync();
                CancelPendingSessionLoad();
                Messages.Clear();
                Sessions.Clear();
                SearchQuery = string.Empty;
                await CreateNewSessionAsync();
                StatusText = "SQLite history cleared";
            }

            if (result.UpdatedSettings != null)
            {
                try
                {
                    await _settingsService.SaveSettingsAsync(result.UpdatedSettings);
                    Settings = result.UpdatedSettings;
                    if (CurrentSession != null && !string.Equals(CurrentSession.ModelAlias, Settings.ModelAlias, StringComparison.Ordinal))
                    {
                        CurrentSession.ModelAlias = Settings.ModelAlias;
                        await _historyService.UpdateSessionModelAsync(CurrentSession.Id, Settings.ModelAlias);
                    }
                    OnPropertyChanged(nameof(CurrentEngineName));
                    StatusText = $"{CurrentEngineName} configured";
                }
                catch (Exception ex)
                {
                    StatusText = $"Failed to save settings: {ex.Message}";
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isOpeningSettings, 0);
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
