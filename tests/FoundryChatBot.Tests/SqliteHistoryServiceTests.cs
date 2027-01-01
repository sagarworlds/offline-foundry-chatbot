using System;
using System.IO;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FoundryChatBot.Tests;

[Collection("Sqlite")]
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
        using var service = new SqliteHistoryService();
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
        using var service = new SqliteHistoryService();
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
        using var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var s1 = await service.CreateSessionAsync("One", "phi-3.5-mini");
        await service.SaveMessageAsync(s1.Id, new ChatMessage { SessionId = s1.Id, Content = "Msg 1" });

        await service.ClearAllHistoryAsync();

        Assert.Empty(await service.GetSessionsAsync());
        Assert.Empty(await service.GetMessagesAsync(s1.Id));
    }

    [Fact]
    public async Task TouchSessionAndUpdateMessageContent_WorkAndPreserveOrdering()
    {
        using var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var older = await service.CreateSessionAsync("Older", "phi-3.5-mini");
        await Task.Delay(25);
        var newer = await service.CreateSessionAsync("Newer", "phi-3.5-mini");

        var initialOrder = await service.GetSessionsAsync();
        Assert.Equal(newer.Id, initialOrder[0].Id);

        await Task.Delay(25);
        await service.TouchSessionAsync(older.Id);

        var reordered = await service.GetSessionsAsync();
        Assert.Equal(older.Id, reordered[0].Id);

        var msg = new ChatMessage { SessionId = older.Id, Content = "Draft", Status = MessageStatus.Streaming };
        await service.SaveMessageAsync(older.Id, msg);
        await service.UpdateMessageContentAsync(msg.Id, "Finalized", MessageStatus.Completed);

        var loaded = await service.GetMessagesAsync(older.Id);
        Assert.Single(loaded);
        Assert.Equal("Finalized", loaded[0].Content);
        Assert.Equal(MessageStatus.Completed, loaded[0].Status);
    }

    [Fact]
    public async Task CreateSession_AllowsNullModelAlias_AndNormalizesLocalTimestamps()
    {
        using var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var session = await service.CreateSessionAsync("Null Model", null!);
        var sessions = await service.GetSessionsAsync();
        Assert.Single(sessions);
        Assert.Equal("phi-3.5-mini", sessions[0].ModelAlias);

        var t1Utc = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        var t2Local = t1Utc.AddMinutes(5).ToLocalTime();

        await service.SaveMessageAsync(session.Id, new ChatMessage
        {
            SessionId = session.Id,
            Content = "First",
            Timestamp = t1Utc
        });
        await service.SaveMessageAsync(session.Id, new ChatMessage
        {
            SessionId = session.Id,
            Content = "Second",
            Timestamp = t2Local
        });

        var msgs = await service.GetMessagesAsync(session.Id);
        Assert.Equal(2, msgs.Count);
        Assert.Equal("First", msgs[0].Content);
        Assert.Equal("Second", msgs[1].Content);
    }

    [Fact]
    public async Task InMemoryDatabase_PersistsAcrossOperationsUntilDisposed()
    {
        using var service = new SqliteHistoryService();
        await service.InitializeAsync(":memory:");

        var s = await service.CreateSessionAsync("Memory Chat", "phi-3.5-mini");
        await service.SaveMessageAsync(s.Id, new ChatMessage { SessionId = s.Id, Content = "Ephemeral" });

        var msgs = await service.GetMessagesAsync(s.Id);
        Assert.Single(msgs);
        Assert.Equal("Ephemeral", msgs[0].Content);
    }

    [Fact]
    public async Task SearchSessionsUpdateModelAndDeleteMessagesByIds_WorkCorrectly()
    {
        using var service = new SqliteHistoryService();
        await service.InitializeAsync(_dbPath);

        var s1 = await service.CreateSessionAsync("Architecture Notes", "phi-3.5-mini");
        var s2 = await service.CreateSessionAsync("Daily Log", "phi-3.5-mini");
        await service.UpdateSessionModelAsync(s1.Id, "phi-4-mini");

        var m1 = new ChatMessage { SessionId = s1.Id, Content = "100% private inference", Timestamp = DateTime.UtcNow.AddSeconds(-2) };
        var m2 = new ChatMessage { SessionId = s2.Id, Content = "Discuss SQLite WAL_mode details", Timestamp = DateTime.UtcNow.AddSeconds(-1) };
        await service.SaveMessageAsync(s1.Id, m1);
        await service.SaveMessageAsync(s2.Id, m2);

        // Search by title
        var byTitle = await service.SearchSessionsAsync("Architecture");
        Assert.Single(byTitle);
        Assert.Equal("phi-4-mini", byTitle[0].ModelAlias);

        // Search by message content including LIKE wildcard characters (% and _)
        var byWildcard = await service.SearchSessionsAsync("100%");
        Assert.Single(byWildcard);
        Assert.Equal(s1.Id, byWildcard[0].Id);

        var byUnderscore = await service.SearchSessionsAsync("WAL_mode");
        Assert.Single(byUnderscore);
        Assert.Equal(s2.Id, byUnderscore[0].Id);

        // Delete specific message IDs
        await service.DeleteMessagesByIdsAsync(s2.Id, [m2.Id]);
        Assert.Empty(await service.GetMessagesAsync(s2.Id));
    }
}
