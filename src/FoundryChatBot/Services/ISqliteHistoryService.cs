using System.Collections.Generic;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

public interface ISqliteHistoryService
{
    Task InitializeAsync(string? customDbPath = null);
    Task<List<ConversationSession>> GetSessionsAsync();
    Task<ConversationSession> CreateSessionAsync(string title, string modelAlias);
    Task UpdateSessionTitleAsync(string sessionId, string newTitle);
    Task TouchSessionAsync(string sessionId);
    Task DeleteSessionAsync(string sessionId);
    Task<List<ChatMessage>> GetMessagesAsync(string sessionId);
    Task SaveMessageAsync(string sessionId, ChatMessage message);
    Task UpdateMessageContentAsync(string messageId, string content, MessageStatus status);
    Task ClearAllHistoryAsync();
}
