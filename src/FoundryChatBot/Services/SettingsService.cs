using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

public class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private static readonly object LogLock = new();

    private readonly string _filePath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private volatile bool _disposed;

    public SettingsService(string? customPath = null)
    {
        _filePath = customPath ?? FoundrySettings.DefaultSettingsFilePath;
    }

    public async Task<FoundrySettings> LoadSettingsAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (File.Exists(_filePath))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(_filePath);
                    var settings = JsonSerializer.Deserialize<FoundrySettings>(json);
                    if (settings != null)
                    {
                        return Normalize(settings);
                    }
                }
                catch (Exception ex)
                {
                    LogError("LoadSettings", ex);
                }

                // Do not overwrite an existing malformed or unreadable settings file so the user can inspect/recover it
                return new FoundrySettings();
            }

            var defaultSettings = Normalize(new FoundrySettings());
            try
            {
                await WriteSettingsAtomicAsync(defaultSettings);
            }
            catch (Exception ex)
            {
                LogError("LoadSettings", ex);
            }

            return defaultSettings;
        }
        finally
        {
            ReleaseIoLockSafely();
        }
    }

    public async Task SaveSettingsAsync(FoundrySettings settings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        await _ioLock.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var normalized = Normalize(settings);
            await WriteSettingsAtomicAsync(normalized);
        }
        catch (Exception ex)
        {
            LogError("SaveSettings", ex);
            throw;
        }
        finally
        {
            ReleaseIoLockSafely();
        }
    }

    internal static FoundrySettings Normalize(FoundrySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        return settings;
    }

    private async Task WriteSettingsAtomicAsync(FoundrySettings settings)
    {
        if (string.IsNullOrWhiteSpace(_filePath))
        {
            throw new InvalidOperationException("Settings file path cannot be null or whitespace.");
        }

        var fileName = Path.GetFileName(_filePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidOperationException($"Settings file path '{_filePath}' must specify a file name.");
        }

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        var tempFileName = $"{fileName}.{Guid.NewGuid():N}.tmp";
        var tempPath = string.IsNullOrEmpty(dir)
            ? tempFileName
            : Path.Combine(dir, tempFileName);

        try
        {
            await File.WriteAllTextAsync(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private void ReleaseIoLockSafely()
    {
        try
        {
            _ioLock.Release();
        }
        catch (ObjectDisposedException)
        {
            // Ignore if disposed concurrently while an I/O operation was in flight
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore temp file cleanup failures
        }
    }

    private static void LogError(string context, Exception ex)
    {
        try
        {
            string dir = FoundrySettings.DefaultAppDataDirectory;
            string logFile = Path.Combine(dir, "crash.log");
            string entry = $"[{DateTime.UtcNow:u}] [SettingsService:{context}] {ex}\n\n";

            lock (LogLock)
            {
                Directory.CreateDirectory(dir);
                File.AppendAllText(logFile, entry);
            }
        }
        catch
        {
            // Ignore logging failures
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        _disposed = true;

        if (disposing)
        {
            _ioLock.Dispose();
        }
    }
}
