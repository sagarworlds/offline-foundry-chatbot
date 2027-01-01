using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

public sealed record FoundryModelInfo(string Alias, string Id, bool IsCached, bool IsLoaded);

public interface IFoundryAiService
{
    string ProviderName { get; }

    IAsyncEnumerable<string> StreamResponseAsync(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings,
        CancellationToken cancellationToken = default);

    Task<bool> TestConnectionAsync(FoundrySettings settings);
}

public interface IFoundryModelCatalogService
{
    Task<IReadOnlyList<FoundryModelInfo>> ListAvailableModelsAsync(CancellationToken cancellationToken = default);
    Task DownloadAndLoadModelAsync(string modelAlias, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}
