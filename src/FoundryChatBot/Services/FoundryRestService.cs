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
    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(120) };

    public string ProviderName => "Foundry Local (REST Service)";

    public async IAsyncEnumerable<string> StreamResponseAsync(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string baseUrl = (settings.RestEndpoint ?? "http://localhost:5272/v1").TrimEnd('/');
        string endpoint = baseUrl.EndsWith("/v1") 
            ? $"{baseUrl}/chat/completions" 
            : $"{baseUrl}/v1/chat/completions";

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

        var jsonContent = new StringContent(
            JsonSerializer.Serialize(requestPayload),
            Encoding.UTF8,
            "application/json");

        HttpResponseMessage? response = null;
        string? requestError = null;

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = jsonContent
            };
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            requestError = $"[Connection Error]: Unable to reach Foundry Local REST endpoint at {endpoint}.\n\nPlease ensure the Foundry Local server is running (e.g. `foundry-local serve`) or switch to Demo mode in Settings.\nDetails: {ex.Message}";
        }

        if (requestError != null)
        {
            yield return requestError;
            yield break;
        }

        if (response == null || !response.IsSuccessStatusCode)
        {
            string errorBody = response != null 
                ? await response.Content.ReadAsStringAsync(cancellationToken) 
                : "No response";
            yield return $"[HTTP {(int?)response?.StatusCode} {response?.StatusCode}]: {errorBody}";
            yield break;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

            if (line.StartsWith("data: "))
            {
                string data = line["data: ".Length..].Trim();
                if (data == "[DONE]")
                    break;

                string? chunkText = null;
                try
                {
                    using var doc = JsonDocument.Parse(data);
                    if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                    {
                        var choice = choices[0];
                        if (choice.TryGetProperty("delta", out var delta) && delta.TryGetProperty("content", out var contentElem))
                        {
                            chunkText = contentElem.GetString();
                        }
                        else if (choice.TryGetProperty("text", out var textElem))
                        {
                            chunkText = textElem.GetString();
                        }
                    }
                }
                catch
                {
                    // Ignore malformed SSE chunk
                }

                if (!string.IsNullOrEmpty(chunkText))
                {
                    yield return chunkText;
                }
            }
        }
    }

    public async Task<bool> TestConnectionAsync(FoundrySettings settings)
    {
        try
        {
            string baseUrl = (settings.RestEndpoint ?? "http://localhost:5272/v1").TrimEnd('/');
            string modelsEndpoint = baseUrl.EndsWith("/v1") 
                ? $"{baseUrl}/models" 
                : $"{baseUrl}/v1/models";

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var resp = await _httpClient.GetAsync(modelsEndpoint, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}
