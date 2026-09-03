using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using Microsoft.Data.Sqlite;

namespace FoundryChatBot.Services;

public class SqliteHistoryService : ISqliteHistoryService
{
    private string _connectionString = string.Empty;
    private bool _isInitialized = false;

    public async Task InitializeAsync(string? customDbPath = null)
    {
        string dbPath = customDbPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FoundryChatBot",
            "chat_history.db");

        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
        await pragmaCmd.ExecuteNonQueryAsync();

        var createTablesCmd = connection.CreateCommand();
        createTablesCmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Sessions (
                Id TEXT PRIMARY KEY,
                Title TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL,
                ModelAlias TEXT
            );

            CREATE TABLE IF NOT EXISTS Messages (
                Id TEXT PRIMARY KEY,
                SessionId TEXT NOT NULL,
                Role TEXT NOT NULL,
                Content TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                Status TEXT NOT NULL,
                FOREIGN KEY(SessionId) REFERENCES Sessions(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_messages_session ON Messages(SessionId, Timestamp ASC);
        ";
        await createTablesCmd.ExecuteNonQueryAsync();
        _isInitialized = true;
    }

    private void EnsureInitialized()
    {
        if (!_isInitialized)
        {
            InitializeAsync().GetAwaiter().GetResult();
        }
    }

    public async Task<List<ConversationSession>> GetSessionsAsync()
    {
        EnsureInitialized();
        var sessions = new List<ConversationSession>();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Id, Title, CreatedAt, UpdatedAt, ModelAlias FROM Sessions ORDER BY UpdatedAt DESC;";

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            sessions.Add(new ConversationSession
            {
                Id = reader.GetString(0),
                Title = reader.GetString(1),
                CreatedAt = DateTime.Parse(reader.GetString(2)),
                UpdatedAt = DateTime.Parse(reader.GetString(3)),
                ModelAlias = reader.IsDBNull(4) ? "phi-3.5-mini" : reader.GetString(4)
            });
        }

        return sessions;
    }

    public async Task<ConversationSession> CreateSessionAsync(string title, string modelAlias)
    {
        EnsureInitialized();
        var session = new ConversationSession
        {
            Id = Guid.NewGuid().ToString(),
            Title = title,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            ModelAlias = modelAlias
        };

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO Sessions (Id, Title, CreatedAt, UpdatedAt, ModelAlias)
            VALUES ($id, $title, $createdAt, $updatedAt, $modelAlias);
        ";
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$title", session.Title);
        cmd.Parameters.AddWithValue("$createdAt", session.CreatedAt.ToString("o"));
        cmd.Parameters.AddWithValue("$updatedAt", session.UpdatedAt.ToString("o"));
        cmd.Parameters.AddWithValue("$modelAlias", session.ModelAlias);

        await cmd.ExecuteNonQueryAsync();
        return session;
    }

    public async Task UpdateSessionTitleAsync(string sessionId, string newTitle)
    {
        EnsureInitialized();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Sessions SET Title = $title, UpdatedAt = $updatedAt WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$title", newTitle);
        cmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task TouchSessionAsync(string sessionId)
    {
        EnsureInitialized();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Sessions SET UpdatedAt = $updatedAt WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteSessionAsync(string sessionId)
    {
        EnsureInitialized();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        await pragma.ExecuteNonQueryAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM Sessions WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<ChatMessage>> GetMessagesAsync(string sessionId)
    {
        EnsureInitialized();
        var messages = new List<ChatMessage>();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Id, SessionId, Role, Content, Timestamp, Status FROM Messages WHERE SessionId = $sessionId ORDER BY Timestamp ASC;";
        cmd.Parameters.AddWithValue("$sessionId", sessionId);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            messages.Add(new ChatMessage
            {
                Id = reader.GetString(0),
                SessionId = reader.GetString(1),
                Role = Enum.TryParse<MessageRole>(reader.GetString(2), out var role) ? role : MessageRole.User,
                Content = reader.GetString(3),
                Timestamp = DateTime.Parse(reader.GetString(4)),
                Status = Enum.TryParse<MessageStatus>(reader.GetString(5), out var status) ? status : MessageStatus.Completed
            });
        }

        return messages;
    }

    public async Task SaveMessageAsync(string sessionId, ChatMessage message)
    {
        EnsureInitialized();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            INSERT OR REPLACE INTO Messages (Id, SessionId, Role, Content, Timestamp, Status)
            VALUES ($id, $sessionId, $role, $content, $timestamp, $status);
        ";
        cmd.Parameters.AddWithValue("$id", message.Id);
        cmd.Parameters.AddWithValue("$sessionId", sessionId);
        cmd.Parameters.AddWithValue("$role", message.Role.ToString());
        cmd.Parameters.AddWithValue("$content", message.Content ?? string.Empty);
        cmd.Parameters.AddWithValue("$timestamp", message.Timestamp.ToString("o"));
        cmd.Parameters.AddWithValue("$status", message.Status.ToString());

        await cmd.ExecuteNonQueryAsync();
        await TouchSessionAsync(sessionId);
    }

    public async Task UpdateMessageContentAsync(string messageId, string content, MessageStatus status)
    {
        EnsureInitialized();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Messages SET Content = $content, Status = $status WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$content", content ?? string.Empty);
        cmd.Parameters.AddWithValue("$status", status.ToString());
        cmd.Parameters.AddWithValue("$id", messageId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task ClearAllHistoryAsync()
    {
        EnsureInitialized();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM Messages; DELETE FROM Sessions;";
        await cmd.ExecuteNonQueryAsync();
    }
}
