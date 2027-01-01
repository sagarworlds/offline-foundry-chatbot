using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using Microsoft.Data.Sqlite;

namespace FoundryChatBot.Services;

public class SqliteHistoryService : ISqliteHistoryService, IDisposable
{
    private const string InMemoryDataSource = ":memory:";

    private string _connectionString = string.Empty;
    private volatile bool _isInitialized;
    private int _disposed;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private SqliteConnection? _memoryConnection;

    public async Task InitializeAsync(string? customDbPath = null)
    {
        ThrowIfDisposed();

        await _initLock.WaitAsync();
        try
        {
            ThrowIfDisposed();

            bool hasCustomPath = !string.IsNullOrWhiteSpace(customDbPath);
            if (_isInitialized && !hasCustomPath)
                return;

            // Reset initialization state while verifying or switching the target database schema.
            _isInitialized = false;

            string dbPath = hasCustomPath
                ? customDbPath!.Trim()
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FoundryChatBot",
                    "chat_history.db");

            bool isMemoryDb = string.Equals(dbPath, InMemoryDataSource, StringComparison.OrdinalIgnoreCase);
            string newConnectionString = BuildConnectionString(dbPath, isMemoryDb);

            SqliteConnection? connection = null;
            try
            {
                connection = new SqliteConnection(newConnectionString);
                await connection.OpenAsync();

                await using var pragmaCmd = connection.CreateCommand();
                pragmaCmd.CommandText = isMemoryDb
                    ? "PRAGMA foreign_keys = ON;"
                    : "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
                await pragmaCmd.ExecuteNonQueryAsync();

                await using var createTablesCmd = connection.CreateCommand();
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

                ThrowIfDisposed();

                // Keep one persistent connection open for :memory: so short-lived connections opened by
                // OpenConnectionAsync() share the same named shared-cache in-memory DB until switched or disposed.
                SqliteConnection? previousMemoryConnection = Interlocked.Exchange(
                    ref _memoryConnection,
                    isMemoryDb ? connection : null);

                if (isMemoryDb)
                {
                    connection = null;
                }

                if (Volatile.Read(ref _disposed) != 0)
                {
                    Interlocked.Exchange(ref _memoryConnection, null)?.Dispose();
                    if (previousMemoryConnection is not null)
                    {
                        await previousMemoryConnection.DisposeAsync();
                    }
                    ThrowIfDisposed();
                }

                _connectionString = newConnectionString;
                _isInitialized = true;

                if (previousMemoryConnection is not null)
                {
                    await previousMemoryConnection.DisposeAsync();
                }
            }
            finally
            {
                if (connection is not null)
                {
                    await connection.DisposeAsync();
                }
            }
        }
        finally
        {
            try
            {
                _initLock.Release();
            }
            catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
            {
                // Ignore if Dispose() ran concurrently while InitializeAsync held the lock.
            }
        }
    }

    private static string BuildConnectionString(string dbPath, bool isMemoryDb)
    {
        if (isMemoryDb)
        {
            return new SqliteConnectionStringBuilder
            {
                DataSource = $"FoundryChatBot_{Guid.NewGuid():N}",
                Mode = SqliteOpenMode.Memory,
                Cache = SqliteCacheMode.Shared,
                Pooling = false
            }.ToString();
        }

        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        return new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        ThrowIfDisposed();

        if (!_isInitialized)
        {
            await InitializeAsync();
        }

        ThrowIfDisposed();

        string connectionString = _connectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("SQLite history service is not initialized.");
        }

        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync();

            await using var pragmaCmd = connection.CreateCommand();
            pragmaCmd.CommandText = "PRAGMA foreign_keys = ON;";
            await pragmaCmd.ExecuteNonQueryAsync();

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<List<ConversationSession>> GetSessionsAsync()
    {
        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Id, Title, CreatedAt, UpdatedAt, ModelAlias FROM Sessions ORDER BY UpdatedAt DESC;";

        return await ReadSessionsAsync(cmd);
    }

    public async Task<List<ConversationSession>> SearchSessionsAsync(string query)
    {
        ThrowIfDisposed();

        if (string.IsNullOrWhiteSpace(query))
            return await GetSessionsAsync();

        string escaped = query.Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        string pattern = $"%{escaped}%";

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            SELECT DISTINCT s.Id, s.Title, s.CreatedAt, s.UpdatedAt, s.ModelAlias
            FROM Sessions s
            LEFT JOIN Messages m ON m.SessionId = s.Id
            WHERE s.Title LIKE $pattern ESCAPE '\' OR m.Content LIKE $pattern ESCAPE '\'
            ORDER BY s.UpdatedAt DESC;
        ";
        cmd.Parameters.AddWithValue("$pattern", pattern);

        return await ReadSessionsAsync(cmd);
    }

    private static async Task<List<ConversationSession>> ReadSessionsAsync(SqliteCommand cmd)
    {
        var sessions = new List<ConversationSession>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            sessions.Add(new ConversationSession
            {
                Id = reader.GetString(0),
                Title = reader.GetString(1),
                CreatedAt = DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                UpdatedAt = DateTime.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ModelAlias = reader.IsDBNull(4) ? "phi-3.5-mini" : reader.GetString(4)
            });
        }

        return sessions;
    }

    public async Task<ConversationSession> CreateSessionAsync(string title, string modelAlias)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var now = DateTime.UtcNow;
        var session = new ConversationSession
        {
            Id = Guid.NewGuid().ToString(),
            Title = title,
            CreatedAt = now,
            UpdatedAt = now,
            ModelAlias = modelAlias
        };

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO Sessions (Id, Title, CreatedAt, UpdatedAt, ModelAlias)
            VALUES ($id, $title, $createdAt, $updatedAt, $modelAlias);
        ";
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$title", session.Title);
        cmd.Parameters.AddWithValue("$createdAt", session.CreatedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$updatedAt", session.UpdatedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$modelAlias", (object?)session.ModelAlias ?? DBNull.Value);

        await cmd.ExecuteNonQueryAsync();
        return session;
    }

    public async Task UpdateSessionTitleAsync(string sessionId, string newTitle)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newTitle);

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Sessions SET Title = $title, UpdatedAt = $updatedAt WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$title", newTitle);
        cmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdateSessionModelAsync(string sessionId, string modelAlias)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Sessions SET ModelAlias = $modelAlias, UpdatedAt = $updatedAt WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$modelAlias", (object?)modelAlias ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task TouchSessionAsync(string sessionId)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Sessions SET UpdatedAt = $updatedAt WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteSessionAsync(string sessionId)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM Sessions WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<ChatMessage>> GetMessagesAsync(string sessionId)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var messages = new List<ChatMessage>();

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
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
                Timestamp = DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                Status = Enum.TryParse<MessageStatus>(reader.GetString(5), out var status) ? status : MessageStatus.Completed
            });
        }

        return messages;
    }

    public async Task SaveMessageAsync(string sessionId, ChatMessage message)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(message.Id);

        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        await using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = (SqliteTransaction)tx;
            cmd.CommandText = @"
                INSERT OR REPLACE INTO Messages (Id, SessionId, Role, Content, Timestamp, Status)
                VALUES ($id, $sessionId, $role, $content, $timestamp, $status);
            ";
            cmd.Parameters.AddWithValue("$id", message.Id);
            cmd.Parameters.AddWithValue("$sessionId", sessionId);
            cmd.Parameters.AddWithValue("$role", message.Role.ToString());
            cmd.Parameters.AddWithValue("$content", message.Content ?? string.Empty);
            cmd.Parameters.AddWithValue("$timestamp", message.Timestamp.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$status", message.Status.ToString());
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var touchCmd = connection.CreateCommand())
        {
            touchCmd.Transaction = (SqliteTransaction)tx;
            touchCmd.CommandText = "UPDATE Sessions SET UpdatedAt = $updatedAt WHERE Id = $id;";
            touchCmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            touchCmd.Parameters.AddWithValue("$id", sessionId);
            await touchCmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task UpdateMessageContentAsync(string messageId, string content, MessageStatus status)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        await using var connection = await OpenConnectionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE Messages SET Content = $content, Status = $status WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$content", content ?? string.Empty);
        cmd.Parameters.AddWithValue("$status", status.ToString());
        cmd.Parameters.AddWithValue("$id", messageId);

        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteMessagesByIdsAsync(string sessionId, IEnumerable<string> messageIds)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(messageIds);

        var idList = new List<string>();
        foreach (var id in messageIds)
        {
            if (!string.IsNullOrWhiteSpace(id))
                idList.Add(id);
        }

        if (idList.Count == 0)
            return;

        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        await using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = (SqliteTransaction)tx;
            cmd.CommandText = "DELETE FROM Messages WHERE SessionId = $sessionId AND Id = $id;";
            var sessionParam = cmd.Parameters.Add("$sessionId", SqliteType.Text);
            sessionParam.Value = sessionId;
            var idParam = cmd.Parameters.Add("$id", SqliteType.Text);

            foreach (var id in idList)
            {
                idParam.Value = id;
                await cmd.ExecuteNonQueryAsync();
            }
        }

        await using (var touchCmd = connection.CreateCommand())
        {
            touchCmd.Transaction = (SqliteTransaction)tx;
            touchCmd.CommandText = "UPDATE Sessions SET UpdatedAt = $updatedAt WHERE Id = $id;";
            touchCmd.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            touchCmd.Parameters.AddWithValue("$id", sessionId);
            await touchCmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task ClearAllHistoryAsync()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = "DELETE FROM Messages; DELETE FROM Sessions;";
        await cmd.ExecuteNonQueryAsync();

        await tx.CommitAsync();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _isInitialized = false;

        if (disposing)
        {
            Interlocked.Exchange(ref _memoryConnection, null)?.Dispose();
            _initLock.Dispose();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }
}
