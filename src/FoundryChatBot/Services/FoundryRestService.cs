using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
        cancellationToken.ThrowIfCancellationRequested();

        string endpoint = BuildEndpoint(settings.RestEndpoint, "chat/completions");
        if (!TryValidateHttpEndpoint(endpoint, out var endpointUri))
        {
            yield return $"[Configuration Error]: Invalid REST endpoint URL '{endpoint}'. Expected an absolute HTTP or HTTPS URL.";
            yield break;
        }

        var messagesList = new List<object>();

        if (!string.IsNullOrWhiteSpace(settings.SystemPrompt))
        {
            messagesList.Add(new { role = "system", content = settings.SystemPrompt });
        }

        if (history != null)
        {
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
        }

        messagesList.Add(new { role = "user", content = userPrompt });

        var requestPayload = new
        {
            model = string.IsNullOrWhiteSpace(settings.ModelAlias) ? "phi-3.5-mini" : settings.ModelAlias,
            messages = messagesList,
            temperature = settings.Temperature,
            top_p = settings.TopP,
            max_tokens = settings.MaxTokens,
            stream = true
        };

        using var jsonContent = new StringContent(
            JsonSerializer.Serialize(requestPayload),
            Encoding.UTF8,
            "application/json");

        using var request = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = jsonContent
        };
        AttachAuthorizationHeader(request, settings);

        var (response, requestError) = await ExecuteSafeAsync(
            () => _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken),
            $"[Timeout Error]: Request to {endpoint} timed out before the server responded.",
            ex => $"[Connection Error]: Unable to reach Foundry Local REST endpoint at {endpoint}.\n\nPlease ensure the Foundry Local server is running (e.g. `foundry server start`) or switch to Demo mode in Settings.\nDetails: {ex.Message}",
            cancellationToken);

        if (requestError != null || response == null)
        {
            response?.Dispose();
            yield return requestError ?? "[Connection Error]: No response received from REST endpoint.";
            yield break;
        }

        using var httpResponse = response;
        Encoding responseEncoding = ResolveResponseEncoding(httpResponse);

        if (!httpResponse.IsSuccessStatusCode)
        {
            var (errorBody, readError) = await ReadContentAsStringSafeAsync(httpResponse, responseEncoding, endpoint, cancellationToken);
            if (readError != null)
            {
                yield return readError;
                yield break;
            }

            yield return $"[HTTP {(int)httpResponse.StatusCode} {httpResponse.StatusCode}]: {errorBody ?? string.Empty}";
            yield break;
        }

        string? mediaType = httpResponse.Content?.Headers.ContentType?.MediaType;
        if (IsJsonMediaType(mediaType))
        {
            var (jsonBody, readError) = await ReadContentAsStringSafeAsync(httpResponse, responseEncoding, endpoint, cancellationToken);
            if (readError != null)
            {
                yield return readError;
                yield break;
            }

            if (!string.IsNullOrWhiteSpace(jsonBody))
            {
                string? parsedText = ParseSseChunkText(jsonBody);
                if (!string.IsNullOrEmpty(parsedText))
                {
                    yield return parsedText;
                }
            }

            yield break;
        }

        if (httpResponse.Content == null)
        {
            yield break;
        }

        var (sseStream, streamError) = await ExecuteSafeAsync(
            () => httpResponse.Content.ReadAsStreamAsync(cancellationToken),
            $"[Timeout Error]: Request to {endpoint} timed out while opening the response stream.",
            ex => $"[Connection Error]: Unable to open response stream from {endpoint}.\nDetails: {ex.Message}",
            cancellationToken);

        if (streamError != null || sseStream == null)
        {
            yield return streamError ?? "[Connection Error]: No response stream received from REST endpoint.";
            yield break;
        }

        await using var stream = sseStream;
        using var reader = new StreamReader(stream, responseEncoding, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);

        var dataBuffer = new StringBuilder();
        bool hasBufferedData = false;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (line, lineError) = await ExecuteSafeAsync(
                () => reader.ReadLineAsync(cancellationToken).AsTask(),
                $"[Timeout Error]: Request to {endpoint} timed out while reading the SSE stream.",
                ex => $"[Connection Error]: Connection interrupted while reading SSE stream from {endpoint}.\nDetails: {ex.Message}",
                cancellationToken);

            if (lineError != null)
            {
                yield return lineError;
                yield break;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (line == null || string.IsNullOrWhiteSpace(line))
            {
                if (hasBufferedData)
                {
                    var (chunkText, isDone) = ProcessBufferedSseEvent(dataBuffer);
                    hasBufferedData = false;

                    if (!string.IsNullOrEmpty(chunkText))
                    {
                        yield return chunkText;
                    }

                    if (isDone)
                    {
                        yield break;
                    }
                }

                if (line == null)
                {
                    yield break;
                }

                continue;
            }

            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                string dataLine = line.Length > 5 && line[5] == ' '
                    ? line[6..]
                    : line[5..];

                if (hasBufferedData)
                {
                    dataBuffer.Append('\n');
                }
                dataBuffer.Append(dataLine);
                hasBufferedData = true;
            }
        }
    }

    private static bool TryValidateHttpEndpoint(string endpoint, [NotNullWhen(true)] out Uri? endpointUri)
    {
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var parsed) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
        {
            endpointUri = parsed;
            return true;
        }

        endpointUri = null;
        return false;
    }

    private static bool IsJsonMediaType(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            return false;
        }

        return string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(mediaType, "text/json", StringComparison.OrdinalIgnoreCase) ||
               mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    internal static Encoding ResolveResponseEncoding(HttpResponseMessage response)
    {
        string? charSet = response.Content?.Headers.ContentType?.CharSet;
        if (!string.IsNullOrWhiteSpace(charSet))
        {
            string normalized = charSet.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                try
                {
                    return Encoding.GetEncoding(normalized);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    // Fall back safely to UTF-8 without BOM
                }
            }
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private static Task<(string? Result, string? ErrorMessage)> ReadContentAsStringSafeAsync(
        HttpResponseMessage httpResponse,
        Encoding encoding,
        string endpoint,
        CancellationToken cancellationToken)
    {
        if (httpResponse.Content == null)
        {
            return Task.FromResult<(string?, string?)>((string.Empty, null));
        }

        return ExecuteSafeAsync(
            async () =>
            {
                await using var stream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
                using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
                return await reader.ReadToEndAsync(cancellationToken);
            },
            $"[Timeout Error]: Request to {endpoint} timed out while reading the response body.",
            ex => $"[Connection Error]: Connection interrupted while reading response from {endpoint}.\nDetails: {ex.Message}",
            cancellationToken);
    }

    private static async Task<(T? Result, string? ErrorMessage)> ExecuteSafeAsync<T>(
        Func<Task<T>> operation,
        string timeoutMessage,
        Func<Exception, string> connectionErrorFactory,
        CancellationToken cancellationToken) where T : class?
    {
        try
        {
            T result = await operation();
            return (result, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return (null, timeoutMessage);
        }
        catch (HttpRequestException ex)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return (null, connectionErrorFactory(ex));
        }
        catch (IOException ex)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return (null, connectionErrorFactory(ex));
        }
    }

    private static (string? ChunkText, bool IsDone) ProcessBufferedSseEvent(StringBuilder dataBuffer)
    {
        string payload = dataBuffer.ToString();
        dataBuffer.Clear();

        if (string.Equals(payload.Trim(), "[DONE]", StringComparison.Ordinal))
        {
            return (null, true);
        }

        return (ParseSseChunkText(payload), false);
    }

    internal static string? ParseSseChunkText(string jsonData)
    {
        if (string.IsNullOrWhiteSpace(jsonData))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonData);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("error", out var errorElem) &&
                errorElem.ValueKind != JsonValueKind.Null &&
                errorElem.ValueKind != JsonValueKind.False)
            {
                string? errorMessage = null;
                if (errorElem.ValueKind == JsonValueKind.Object &&
                    errorElem.TryGetProperty("message", out var msgElem) &&
                    msgElem.ValueKind == JsonValueKind.String)
                {
                    errorMessage = msgElem.GetString();
                }
                else if (errorElem.ValueKind == JsonValueKind.String)
                {
                    errorMessage = errorElem.GetString();
                }

                string displayError = !string.IsNullOrWhiteSpace(errorMessage)
                    ? errorMessage
                    : errorElem.GetRawText();

                return $"[API Error]: {displayError}";
            }

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                if (choice.TryGetProperty("delta", out var delta) &&
                    delta.ValueKind == JsonValueKind.Object &&
                    delta.TryGetProperty("content", out var contentElem) &&
                    contentElem.ValueKind == JsonValueKind.String)
                {
                    return contentElem.GetString();
                }

                if (choice.TryGetProperty("message", out var message) &&
                    message.ValueKind == JsonValueKind.Object &&
                    message.TryGetProperty("content", out var messageContentElem) &&
                    messageContentElem.ValueKind == JsonValueKind.String)
                {
                    return messageContentElem.GetString();
                }

                if (choice.TryGetProperty("text", out var textElem) &&
                    textElem.ValueKind == JsonValueKind.String)
                {
                    return textElem.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed SSE chunk
        }

        return null;
    }

    private static void AttachAuthorizationHeader(HttpRequestMessage request, FoundrySettings settings)
    {
        string apiKey = settings.GetDecryptedRestApiKey();
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(FoundrySettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            string modelsEndpoint = BuildEndpoint(settings.RestEndpoint, "models");
            if (!TryValidateHttpEndpoint(modelsEndpoint, out var modelsUri))
                return Array.Empty<string>();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var request = new HttpRequestMessage(HttpMethod.Get, modelsUri);
            AttachAuthorizationHeader(request, settings);

            using var resp = await _httpClient.SendAsync(request, cts.Token);
            if (!resp.IsSuccessStatusCode)
                return Array.Empty<string>();

            string json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();

            var models = new List<string>();
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("id", out var idElem) &&
                    idElem.ValueKind == JsonValueKind.String)
                {
                    string? id = idElem.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                        models.Add(id);
                }
            }
            return models;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public async Task<bool> TestConnectionAsync(FoundrySettings settings)
    {
        try
        {
            string modelsEndpoint = BuildEndpoint(settings.RestEndpoint, "models");
            if (!TryValidateHttpEndpoint(modelsEndpoint, out var modelsUri))
            {
                return false;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var request = new HttpRequestMessage(HttpMethod.Get, modelsUri);
            AttachAuthorizationHeader(request, settings);

            using var resp = await _httpClient.SendAsync(request, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}
