using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FoundryChatBot.Models;

public enum MessageRole
{
    User,
    Assistant,
    System
}

public enum MessageStatus
{
    Pending,
    Streaming,
    Completed,
    Error
}

public class ChatMessage : INotifyPropertyChanged
{
    private string _content = string.Empty;
    private MessageStatus _status = MessageStatus.Completed;
    private bool _isEditing;
    private string _editDraft = string.Empty;

    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SessionId { get; set; } = string.Empty;
    public MessageRole Role { get; set; } = MessageRole.User;

    public string Content
    {
        get => _content;
        set
        {
            if (_content != value)
            {
                _content = value;
                OnPropertyChanged();
            }
        }
    }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    public MessageStatus Status
    {
        get => _status;
        set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStreaming));
                OnPropertyChanged(nameof(IsError));
            }
        }
    }

    public bool IsUser => Role == MessageRole.User;
    public bool IsAssistant => Role == MessageRole.Assistant;
    public bool IsStreaming => Status == MessageStatus.Streaming;
    public bool IsError => Status == MessageStatus.Error;
    public string FormattedTime => Timestamp.ToLocalTime().ToString("hh:mm tt");

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (_isEditing != value)
            {
                _isEditing = value;
                OnPropertyChanged();
            }
        }
    }

    public string EditDraft
    {
        get => _editDraft;
        set
        {
            if (_editDraft != value)
            {
                _editDraft = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
