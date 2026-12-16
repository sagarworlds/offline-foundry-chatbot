using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

public class FoundryRestService : IFoundryAiService
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly HttpClient _httpClient;

    public FoundryRestService() : this(SharedHttpClient)
    {
    }

    public FoundryRestService(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public string ProviderName => "Foundry Local (REST Service)";

    private static string BuildEndpoint(string? restEndpoint, string resource)
    {
        string baseUrl = string.IsNullOrWhiteSpace(restEndpoint)
            ? "http://localhost:5272/v1"
            : restEndpoint.Trim().TrimEnd('/');

        return baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{baseUrl}/{resource}"
            : $"{baseUrl}/v1/{resource}";
    }

    public async IAsyncEnumerable<string> StreamResponseAsync(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string endpoint = BuildEndpoint(settings.RestEndpoint, "chat/completions");

        var messagesList = new List<object>();

        if (!string.IsNullOrWhiteSpace(settings.SystemPrompt))
        {
            messagesList.Add(new { role = "system", content = settings.SystemPrompt });
        }

        foreach (var msg in history)
        {
            if (msg.Status == MessageStatus.Completed && !string.IsNullOrWhiteSpace(msg.Content))
            {
                string roleName = msg.Role switch
                {
                    MessageRole.Assistant => "assistant",
                    MessageRole.System => "system",
                    _ => "user"
                };
                messagesList.Add(new { role = roleName, content = msg.Content });
            }
        }

        messagesList.Add(new { role = "user", content = userPrompt });

        var requestPayload = new
        {
            model = string.IsNullOrWhiteSpace(settings.ModelAlias) ? "phi-3.5-mini" : settings.ModelAlias,
            messages = messagesList,
            temperature = settings.Temperature,
            stream = true
        };

        using var jsonContent = new StringContent(
            JsonSerializer.Serialize(requestPayload),
            Encoding.UTF8,
            "application/json");

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = jsonContent
        };

        HttpResponseMessage? response = null;
        string? requestError = null;

        try
        {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            requestError = $"[Timeout Error]: Request to {endpoint} timed out before the server responded.";
        }
        catch (HttpRequestException ex)
        {
            requestError = $"[Connection Error]: Unable to reach Foundry Local REST endpoint at {endpoint}.\n\nPlease ensure the Foundry Local server is running (e.g. `foundry-local serve`) or switch to Demo mode in Settings.\nDetails: {ex.Message}";
        }

        if (requestError != null || response == null)
        {
            response?.Dispose();
            yield return requestError ?? "[Connection Error]: No response received from REST endpoint.";
            yield break;
        }

        using var httpResponse = response;
        if (!httpResponse.IsSuccessStatusCode)
        {
            string errorBody = await httpResponse.Content.ReadAsStringAsync(cancellationToken);
            yield return $"[HTTP {(int)httpResponse.StatusCode} {httpResponse.StatusCode}]: {errorBody}";
            yield break;
        }

        await using var stream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                string data = line["data:".Length..].Trim();
                if (data == "[DONE]")
                    break;

                string? chunkText = ParseSseChunkText(data);
                if (!string.IsNullOrEmpty(chunkText))
                {
                    yield return chunkText;
                }
            }
        }
    }

    internal static string? ParseSseChunkText(string jsonData)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonData);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("delta", out var delta) &&
                    delta.TryGetProperty("content", out var contentElem) &&
                    contentElem.ValueKind == JsonValueKind.String)
                {
                    return contentElem.GetString();
                }

                if (choice.TryGetProperty("text", out var textElem) &&
                    textElem.ValueKind == JsonValueKind.String)
                {
                    return textElem.GetString();
                }
            }
        }
        catch
        {
            // Ignore malformed SSE chunk
        }

        return null;
    }

    public async Task<bool> TestConnectionAsync(FoundrySettings settings)
    {
        try
        {
            string modelsEndpoint = BuildEndpoint(settings.RestEndpoint, "models");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var resp = await _httpClient.GetAsync(modelsEndpoint, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}
