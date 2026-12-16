using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAiChatCompletionResponse = Betalgo.Ranul.OpenAI.ObjectModels.ResponseModels.ChatCompletionCreateResponse;

namespace FoundryChatBot.Services;

public class FoundryLocalService : IFoundryAiService, IDisposable
{
    private bool _isInitialized = false;
    private volatile bool _disposed = false;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly FoundryDemoService _fallbackService = new();

    public string ProviderName => "Foundry Local (In-Process SDK)";

    private async Task<bool> EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (IsAlreadyInitialized())
            return true;

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (IsAlreadyInitialized())
                return true;

            var config = new Configuration
            {
                AppName = "FoundryChatBot"
            };

            await FoundryLocalManager.CreateAsync(config, NullLogger.Instance, cancellationToken);
            _isInitialized = true;
            return true;
        }
        catch (Exception ex) when (IsCancellationException(ex, cancellationToken))
        {
            if (ex is OperationCanceledException)
                throw;

            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
        catch (ObjectDisposedException) when (_disposed)
        {
            throw;
        }
        catch
        {
            _isInitialized = false;
            return false;
        }
        finally
        {
            if (!_disposed)
            {
                try
                {
                    _initLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Dispose() may run concurrently while initialization is unwinding.
                }
            }
        }
    }

    private bool IsAlreadyInitialized()
    {
        if (!FoundryLocalManager.IsInitialized)
            return false;

        if (!_isInitialized)
            _isInitialized = true;

        return true;
    }

    public async IAsyncEnumerable<string> StreamResponseAsync(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        bool initialized = await EnsureInitializedAsync(cancellationToken);
        string? failureNote = null;
        IAsyncEnumerator<OpenAiChatCompletionResponse>? streamEnumerator = null;
        string? firstToken = null;

        if (!initialized)
        {
            failureNote = "[Foundry Local SDK Info]\n" +
                          "The in-process Foundry Local runtime could not initialize native drivers on this device.\n" +
                          "Falling back to interactive demo engine:\n\n---\n\n";
        }
        else
        {
            try
            {
                var manager = FoundryLocalManager.Instance;
                var catalog = await manager.GetCatalogAsync(cancellationToken);
                var model = await catalog.GetModelAsync(settings.ModelAlias, cancellationToken);

                if (model == null)
                {
                    failureNote = $"[Foundry Local SDK Info]\n" +
                                  $"Model '{settings.ModelAlias}' was not found in the local Foundry catalog.\n" +
                                  $"Verify the model alias or run `foundry model load {settings.ModelAlias}`, or switch to Demo mode in Settings.\n\n" +
                                  $"Streaming interactive response:\n\n---\n\n";
                }
                else if (!await model.IsCachedAsync(cancellationToken))
                {
                    failureNote = $"[Foundry Local SDK Info]\n" +
                                  $"Model '{settings.ModelAlias}' is not downloaded in the local Foundry cache.\n" +
                                  $"Run `foundry model load {settings.ModelAlias}` to download and load it, or switch to Demo mode in Settings.\n\n" +
                                  $"Streaming interactive response:\n\n---\n\n";
                }
                else
                {
                    if (!await model.IsLoadedAsync(cancellationToken))
                    {
                        await model.LoadAsync(cancellationToken);
                    }

                    var messages = BuildMessages(history, userPrompt, settings);

#pragma warning disable CS0618
                    var client = await model.GetChatClientAsync(cancellationToken);
#pragma warning restore CS0618
                    client.Settings.Temperature = (float)settings.Temperature;

                    streamEnumerator = client.CompleteChatStreamingAsync(messages, cancellationToken)
                        .GetAsyncEnumerator(cancellationToken);

                    while (await MoveNextWithCancellationAsync(streamEnumerator, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        string? token = ExtractChunkContent(streamEnumerator.Current);
                        if (!string.IsNullOrEmpty(token))
                        {
                            firstToken = token;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) when (IsCancellationException(ex, cancellationToken))
            {
                await DisposeEnumeratorAsync(streamEnumerator);
                streamEnumerator = null;

                if (ex is OperationCanceledException)
                    throw;

                throw new OperationCanceledException(ex.Message, ex, cancellationToken);
            }
            catch (Exception ex)
            {
                await DisposeEnumeratorAsync(streamEnumerator);
                streamEnumerator = null;

                failureNote = $"[Foundry Local SDK Runtime Note: {ex.Message}]\n\n" +
                              $"Streaming interactive response:\n\n---\n\n";
            }
        }

        if (failureNote != null)
        {
            await DisposeEnumeratorAsync(streamEnumerator);
            streamEnumerator = null;

            yield return failureNote;

            await foreach (var token in _fallbackService.StreamResponseAsync(history, userPrompt, settings, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return token;
            }

            cancellationToken.ThrowIfCancellationRequested();
            yield break;
        }

        if (streamEnumerator != null)
        {
            await using (streamEnumerator)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!string.IsNullOrEmpty(firstToken))
                {
                    yield return firstToken;

                    while (await MoveNextWithCancellationAsync(streamEnumerator, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        string? token = ExtractChunkContent(streamEnumerator.Current);
                        if (!string.IsNullOrEmpty(token))
                        {
                            yield return token;
                        }
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
        }
    }

    private static List<Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage> BuildMessages(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings)
    {
        var messages = new List<Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage>();

        if (!string.IsNullOrWhiteSpace(settings.SystemPrompt))
        {
            messages.Add(Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromSystem(settings.SystemPrompt));
        }

        if (history != null)
        {
            foreach (var msg in history)
            {
                if (msg.Status != MessageStatus.Completed || string.IsNullOrWhiteSpace(msg.Content))
                    continue;

                var mappedMessage = msg.Role switch
                {
                    Models.MessageRole.Assistant => Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromAssistant(msg.Content),
                    Models.MessageRole.System => Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromSystem(msg.Content),
                    Models.MessageRole.User => Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromUser(msg.Content),
                    _ => null
                };

                if (mappedMessage != null)
                {
                    messages.Add(mappedMessage);
                }
            }
        }

        messages.Add(Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromUser(userPrompt));
        return messages;
    }

    private static bool IsCancellationException(Exception ex, CancellationToken cancellationToken) =>
        ex is OperationCanceledException ||
        cancellationToken.IsCancellationRequested ||
        (ex is FoundryLocalException flEx && flEx.ErrorCode == FoundryLocalErrorCode.OperationCancelled);

    private static async ValueTask DisposeEnumeratorAsync(IAsyncEnumerator<OpenAiChatCompletionResponse>? enumerator)
    {
        if (enumerator != null)
        {
            await enumerator.DisposeAsync();
        }
    }

    private static async Task<bool> MoveNextWithCancellationAsync(
        IAsyncEnumerator<OpenAiChatCompletionResponse> enumerator,
        CancellationToken cancellationToken)
    {
        try
        {
            return await enumerator.MoveNextAsync();
        }
        catch (Exception ex) when (IsCancellationException(ex, cancellationToken))
        {
            if (ex is OperationCanceledException)
                throw;

            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
    }

    private static string? ExtractChunkContent(OpenAiChatCompletionResponse? chunk)
    {
        if (chunk == null)
            return null;

        if (!chunk.Successful)
        {
            string? errorMessage = chunk.Error?.Message;
            if (string.IsNullOrWhiteSpace(errorMessage))
            {
                errorMessage = chunk.Error?.Messages is { Count: > 0 } errorMessages
                    ? string.Join("; ", errorMessages)
                    : "Foundry Local returned an unsuccessful chat completion response.";
            }

            throw new InvalidOperationException(errorMessage);
        }

        if (chunk.Choices == null || chunk.Choices.Count == 0)
            return null;

        var choice = chunk.Choices[0];
        if (choice == null)
            return null;

        return choice.Delta?.Content ?? choice.Message?.Content;
    }

    public async Task<bool> TestConnectionAsync(FoundrySettings settings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            return await EnsureInitializedAsync();
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        _disposed = true;

        if (disposing)
        {
            _initLock.Dispose();
        }
    }
}
