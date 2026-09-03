using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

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
