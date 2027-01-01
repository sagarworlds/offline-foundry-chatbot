using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using Xunit;

namespace FoundryChatBot.Tests;

public class FoundryRestServiceTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }

    private sealed class FailingStream : Stream
    {
        private readonly byte[] _initialData;
        private int _offset;
        private readonly Func<Exception> _failureFactory;

        public FailingStream(string initialText, Func<Exception> failureFactory)
        {
            _initialData = Encoding.UTF8.GetBytes(initialText);
            _failureFactory = failureFactory;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_offset < _initialData.Length)
            {
                int copyLen = Math.Min(buffer.Length, _initialData.Length - _offset);
                _initialData.AsMemory(_offset, copyLen).CopyTo(buffer);
                _offset += copyLen;
                return ValueTask.FromResult(copyLen);
            }
            throw _failureFactory();
        }
    }

    [Fact]
    public async Task StreamResponseAsync_ParsesSseChunksWithAndWithoutSpace_AndSkipsNullContent()
    {
        var ssePayload = string.Join("\n", new[]
        {
            "data: {\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":null}}]}",
            "",
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hello\"}}]}",
            "",
            "data:{\"choices\":[{\"delta\":{\"content\":\" world\"}}]}",
            "",
            "data: {\"choices\":[{\"delta\":{}}]}",
            "",
            "data: [DONE]",
            ""
        });

        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream")
            };
            return Task.FromResult(resp);
        }));

        var service = new FoundryRestService(httpClient);
        var settings = new FoundrySettings { RestEndpoint = "http://localhost:5272/v1", ModelAlias = "phi-3.5-mini" };

        var tokens = new List<string>();
        await foreach (var token in service.StreamResponseAsync([], "hi", settings))
        {
            tokens.Add(token);
        }

        Assert.Equal(["Hello", " world"], tokens);
    }

    [Fact]
    public async Task StreamResponseAsync_BuffersMultiLineSseEvent_AndHandlesNullDeltaWithTextFallback()
    {
        var ssePayload = string.Join("\n", new[]
        {
            "data: {\"choices\":[",
            "data: {\"delta\":null,\"text\":\"Multi-line\"}]}",
            "",
            "data: [DONE]",
            ""
        });

        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream")
            })));

        var service = new FoundryRestService(httpClient);
        var tokens = new List<string>();
        await foreach (var t in service.StreamResponseAsync([], "hi", new FoundrySettings()))
        {
            tokens.Add(t);
        }

        Assert.Equal(["Multi-line"], tokens);
    }

    [Fact]
    public async Task StreamResponseAsync_SurfacesSseJsonErrorPayload()
    {
        var ssePayload = "data: {\"error\":{\"message\":\"Model not loaded\"}}\n\n";
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream")
            })));

        var service = new FoundryRestService(httpClient);
        var tokens = new List<string>();
        await foreach (var t in service.StreamResponseAsync([], "hi", new FoundrySettings()))
        {
            tokens.Add(t);
        }

        Assert.Single(tokens);
        Assert.Contains("Model not loaded", tokens[0]);
    }

    [Fact]
    public async Task StreamResponseAsync_WhenNonSseJsonReturned_ParsesMessageContent()
    {
        const string json = "{\"choices\":[{\"message\":{\"content\":\"Non-streaming reply\"}}]}";
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            })));

        var service = new FoundryRestService(httpClient);
        var tokens = new List<string>();
        await foreach (var t in service.StreamResponseAsync([], "hi", new FoundrySettings()))
        {
            tokens.Add(t);
        }

        Assert.Equal(["Non-streaming reply"], tokens);
    }

    [Fact]
    public async Task StreamResponseAsync_WhenHttpTimeoutOccurs_ReturnsTimeoutMessageInsteadOfCancellation()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("Simulated HttpClient timeout")));

        var service = new FoundryRestService(httpClient);
        var settings = new FoundrySettings { RestEndpoint = "http://localhost:5272" };

        var tokens = new List<string>();
        await foreach (var token in service.StreamResponseAsync([], "hi", settings, CancellationToken.None))
        {
            tokens.Add(token);
        }

        Assert.Single(tokens);
        Assert.Contains("timed out", tokens[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StreamResponseAsync_WhenMidStreamTimeoutOccurs_ReturnsTimeoutMessage()
    {
        var failingStream = new FailingStream(
            "data: {\"choices\":[{\"delta\":{\"content\":\"First\"}}]}\n\n",
            () => new TaskCanceledException("Mid-stream timeout"));

        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(failingStream)
            };
            resp.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            return Task.FromResult(resp);
        }));

        var service = new FoundryRestService(httpClient);
        var tokens = new List<string>();
        await foreach (var t in service.StreamResponseAsync([], "hi", new FoundrySettings(), CancellationToken.None))
        {
            tokens.Add(t);
        }

        Assert.Equal(2, tokens.Count);
        Assert.Equal("First", tokens[0]);
        Assert.Contains("timed out", tokens[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StreamResponseAsync_WhenUserCancels_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        using var httpClient = new HttpClient(new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var service = new FoundryRestService(httpClient);
        var settings = new FoundrySettings();

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in service.StreamResponseAsync([], "hi", settings, cts.Token))
            {
            }
        });
    }

    [Fact]
    public async Task StreamResponseAsync_InvalidEndpoint_YieldsConfigurationError()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("Should not hit HTTP handler")));

        var service = new FoundryRestService(httpClient);
        var tokens = new List<string>();
        await foreach (var t in service.StreamResponseAsync([], "hi", new FoundrySettings { RestEndpoint = "not-a-valid-uri" }))
        {
            tokens.Add(t);
        }

        Assert.Single(tokens);
        Assert.Contains("[Configuration Error]", tokens[0]);
    }

    [Fact]
    public async Task StreamResponseAsync_SendsSystemPromptBearerAuthAndTokenSettings()
    {
        string? capturedBody = null;
        string? capturedAuth = null;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(async (req, _) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            capturedBody = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: [DONE]\n\n", Encoding.UTF8, "text/event-stream")
            };
        }));

        var service = new FoundryRestService(httpClient);
        var history = new[]
        {
            new ChatMessage { Role = MessageRole.User, Content = "Completed user", Status = MessageStatus.Completed },
            new ChatMessage { Role = MessageRole.Assistant, Content = "Errored", Status = MessageStatus.Error },
            new ChatMessage { Role = MessageRole.Assistant, Content = "   ", Status = MessageStatus.Completed }
        };
        var settings = new FoundrySettings
        {
            SystemPrompt = "System prompt",
            ModelAlias = "phi-4-mini",
            Temperature = 0.4,
            TopP = 0.85,
            MaxTokens = 1024
        };
        settings.SetRestApiKey("test-bearer-token");

        await foreach (var _ in service.StreamResponseAsync(history, "Latest prompt", settings)) { }

        Assert.Equal("Bearer test-bearer-token", capturedAuth);
        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("phi-4-mini", doc.RootElement.GetProperty("model").GetString());
        Assert.Equal(0.4, doc.RootElement.GetProperty("temperature").GetDouble());
        Assert.Equal(0.85, doc.RootElement.GetProperty("top_p").GetDouble());
        Assert.Equal(1024, doc.RootElement.GetProperty("max_tokens").GetInt32());
        var msgs = doc.RootElement.GetProperty("messages");
        Assert.Equal(3, msgs.GetArrayLength());
        Assert.Equal("system", msgs[0].GetProperty("role").GetString());
        Assert.Equal("user", msgs[1].GetProperty("role").GetString());
        Assert.Equal("Latest prompt", msgs[2].GetProperty("content").GetString());
    }

    [Fact]
    public async Task ListModelsAsync_ReturnsModelIdsFromOpenAiPayload()
    {
        const string modelsJson = "{\"data\":[{\"id\":\"phi-3.5-mini\"},{\"id\":\"phi-4-mini\"}]}";
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(modelsJson, Encoding.UTF8, "application/json")
            })));

        var service = new FoundryRestService(httpClient);
        var models = await service.ListModelsAsync(new FoundrySettings { RestEndpoint = "http://localhost:5272" });

        Assert.Equal(["phi-3.5-mini", "phi-4-mini"], models);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public async Task TestConnectionAsync_ReflectsHttpStatus(HttpStatusCode statusCode, bool expected)
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler((req, _) =>
        {
            Assert.EndsWith("/v1/models", req.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(statusCode));
        }));

        var service = new FoundryRestService(httpClient);
        bool result = await service.TestConnectionAsync(new FoundrySettings { RestEndpoint = "http://localhost:5272" });
        Assert.Equal(expected, result);
    }
}
