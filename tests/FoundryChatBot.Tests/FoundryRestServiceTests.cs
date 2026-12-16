using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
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

    [Fact]
    public async Task StreamResponseAsync_ParsesSseChunksWithAndWithoutSpace_AndSkipsNullContent()
    {
        var ssePayload = string.Join("\n", new[]
        {
            "data: {\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":null}}]}",
            "",
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hello\"}}]}",
            "data:{\"choices\":[{\"delta\":{\"content\":\" world\"}}]}",
            "data: {\"choices\":[{\"delta\":{}}]}",
            "data: [DONE]"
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
