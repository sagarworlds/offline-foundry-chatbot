using System;
using System.IO;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FoundryChatBot.Tests;

public sealed class SqliteHistoryServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public SqliteHistoryServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "FoundryChatBotTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "test_history.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task InitializeAndCrud_WorksEndToEnd()
    {
        var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var session = await service.CreateSessionAsync("Initial Title", "phi-3.5-mini");
        await service.UpdateSessionTitleAsync(session.Id, "Renamed Title");

        var userMsg = new ChatMessage
        {
            SessionId = session.Id,
            Role = MessageRole.User,
            Content = "Hello",
            Timestamp = DateTime.UtcNow.AddSeconds(-2),
            Status = MessageStatus.Completed
        };
        var botMsg = new ChatMessage
        {
            SessionId = session.Id,
            Role = MessageRole.Assistant,
            Content = "Hi there!",
            Timestamp = DateTime.UtcNow.AddSeconds(-1),
            Status = MessageStatus.Completed
        };

        await service.SaveMessageAsync(session.Id, userMsg);
        await service.SaveMessageAsync(session.Id, botMsg);

        var sessions = await service.GetSessionsAsync();
        Assert.Single(sessions);
        Assert.Equal("Renamed Title", sessions[0].Title);
        Assert.Equal(DateTimeKind.Utc, sessions[0].CreatedAt.Kind);

        var messages = await service.GetMessagesAsync(session.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal("Hello", messages[0].Content);
        Assert.Equal("Hi there!", messages[1].Content);

        await service.DeleteSessionAsync(session.Id);
        Assert.Empty(await service.GetSessionsAsync());
        Assert.Empty(await service.GetMessagesAsync(session.Id));
    }

    [Fact]
    public async Task SaveMessage_EnforcesForeignKeyConstraint()
    {
        var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var orphanMessage = new ChatMessage
        {
            SessionId = "missing-session",
            Role = MessageRole.User,
            Content = "Orphan"
        };

        await Assert.ThrowsAsync<SqliteException>(() => service.SaveMessageAsync("missing-session", orphanMessage));
    }

    [Fact]
    public async Task ClearAllHistory_RemovesAllSessionsAndMessages()
    {
        var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var s1 = await service.CreateSessionAsync("One", "phi-3.5-mini");
        await service.SaveMessageAsync(s1.Id, new ChatMessage { SessionId = s1.Id, Content = "Msg 1" });

        await service.ClearAllHistoryAsync();

        Assert.Empty(await service.GetSessionsAsync());
        Assert.Empty(await service.GetMessagesAsync(s1.Id));
    }
}
