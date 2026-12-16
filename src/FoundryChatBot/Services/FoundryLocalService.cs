using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoundryChatBot.Services;

public class FoundryLocalService : IFoundryAiService
{
    private bool _isInitialized = false;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly FoundryDemoService _fallbackService = new();

    public string ProviderName => "Foundry Local (In-Process SDK)";

    private async Task<bool> EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (_isInitialized)
            return true;

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_isInitialized)
                return true;

            var config = new Configuration
            {
                AppName = "FoundryChatBot"
            };

            await FoundryLocalManager.CreateAsync(config, NullLogger.Instance);
            _isInitialized = true;
            return true;
        }
        catch (OperationCanceledException)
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
            _initLock.Release();
        }
    }

    public async IAsyncEnumerable<string> StreamResponseAsync(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        bool initialized = await EnsureInitializedAsync(cancellationToken);
        string? failureNote = null;
        string? completionResult = null;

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
                var catalog = await manager.GetCatalogAsync();
                var model = await catalog.GetModelAsync(settings.ModelAlias);

                if (model == null)
                {
                    failureNote = $"[Foundry Local SDK Info]\n" +
                                  $"Model '{settings.ModelAlias}' is not yet downloaded in the local Foundry catalog.\n" +
                                  $"Download it via `foundry-local model download {settings.ModelAlias}` or switch to Demo mode in Settings.\n\n" +
                                  $"Streaming interactive response:\n\n---\n\n";
                }
                else
                {
                    var messages = new List<Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage>();

                    if (!string.IsNullOrWhiteSpace(settings.SystemPrompt))
                    {
                        messages.Add(Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromSystem(settings.SystemPrompt));
                    }

                    foreach (var msg in history)
                    {
                        if (msg.Status == MessageStatus.Completed && !string.IsNullOrWhiteSpace(msg.Content))
                        {
                            if (msg.Role == Models.MessageRole.Assistant)
                                messages.Add(Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromAssistant(msg.Content));
                            else if (msg.Role == Models.MessageRole.User)
                                messages.Add(Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromUser(msg.Content));
                        }
                    }

                    messages.Add(Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage.FromUser(userPrompt));

#pragma warning disable CS0618
                    var client = await model.GetChatClientAsync();
#pragma warning restore CS0618
                    client.Settings.Temperature = (float)settings.Temperature;
                    var resp = await client.CompleteChatAsync(messages, cancellationToken);
                    if (resp != null && resp.Choices != null && resp.Choices.Count > 0)
                    {
                        completionResult = resp.Choices[0].Message.Content;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failureNote = $"[Foundry Local SDK Runtime Note: {ex.Message}]\n\n" +
                              $"Streaming interactive response:\n\n---\n\n";
            }
        }

        if (failureNote != null)
        {
            yield return failureNote;

            await foreach (var token in _fallbackService.StreamResponseAsync(history, userPrompt, settings, cancellationToken))
            {
                yield return token;
            }
            yield break;
        }

        if (!string.IsNullOrEmpty(completionResult))
        {
            const int chunkSize = 6;
            for (int i = 0; i < completionResult.Length; i += chunkSize)
            {
                if (cancellationToken.IsCancellationRequested)
                    yield break;

                int len = Math.Min(chunkSize, completionResult.Length - i);
                yield return completionResult.Substring(i, len);
                await Task.Delay(12, cancellationToken);
            }
        }
    }

    public async Task<bool> TestConnectionAsync(FoundrySettings settings)
    {
        try
        {
            return await EnsureInitializedAsync();
        }
        catch
        {
            return false;
        }
    }
}
