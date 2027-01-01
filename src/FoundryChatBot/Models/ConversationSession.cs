using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FoundryChatBot.Models;

public class ConversationSession : INotifyPropertyChanged
{
    private string _title = "New Chat";
    private DateTime _updatedAt = DateTime.UtcNow;
    private string _modelAlias = "phi-3.5-mini";

    public string Id { get; set; } = Guid.NewGuid().ToString();

    public string Title
    {
        get => _title;
        set
        {
            if (_title != value)
            {
                _title = value;
                OnPropertyChanged();
            }
        }
    }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt
    {
        get => _updatedAt;
        set
        {
            if (_updatedAt != value)
            {
                _updatedAt = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FormattedDate));
            }
        }
    }

    public string ModelAlias
    {
        get => _modelAlias;
        set
        {
            if (_modelAlias != value)
            {
                _modelAlias = value;
                OnPropertyChanged();
            }
        }
    }

    public string FormattedDate
    {
        get
        {
            var local = UpdatedAt.ToLocalTime();
            if (local.Date == DateTime.Today)
                return "Today, " + local.ToString("hh:mm tt");
            if (local.Date == DateTime.Today.AddDays(-1))
                return "Yesterday, " + local.ToString("hh:mm tt");
            return local.ToString("MMM dd, yyyy");
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
