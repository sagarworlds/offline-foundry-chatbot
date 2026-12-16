using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FoundryChatBot.Models;

namespace FoundryChatBot.Services;

public class FoundryDemoService : IFoundryAiService
{
    public string ProviderName => "Foundry Local (Demo / Offline)";

    public async IAsyncEnumerable<string> StreamResponseAsync(
        IEnumerable<ChatMessage> history,
        string userPrompt,
        FoundrySettings settings,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string promptLower = userPrompt.Trim().ToLowerInvariant();
        string responseText = GenerateContextualResponse(promptLower, userPrompt);

        // Stream word-by-word with realistic token latency
        string[] tokens = responseText.Split(' ');
        var random = new Random();

        for (int i = 0; i < tokens.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string token = (i == 0) ? tokens[i] : " " + tokens[i];
            yield return token;

            int delay = random.Next(15, 35);
            if (token.EndsWith('.') || token.EndsWith('\n'))
                delay += 40;

            await Task.Delay(delay, cancellationToken);
        }
    }

    public Task<bool> TestConnectionAsync(FoundrySettings settings)
    {
        return Task.FromResult(true);
    }

    private static string GenerateContextualResponse(string promptLower, string rawPrompt)
    {
        if (promptLower.Contains("c#") || promptLower.Contains("csharp") || promptLower.Contains("code") || promptLower.Contains("function"))
        {
            return @"Here is a clean, modern C# 10/.NET 10 solution tailored for your request:

```csharp
// High-performance asynchronous pipeline example
public sealed class DataProcessor<T> where T : class
{
    private readonly ILogger _logger;

    public DataProcessor(ILogger logger) => _logger = logger;

    public async IAsyncEnumerable<ProcessResult<T>> ProcessBatchAsync(
        IAsyncEnumerable<T> items, 
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var item in items.WithCancellation(ct))
        {
            var stopwatch = ValueStopwatch.StartNew();
            var processed = await TransformItemAsync(item, ct);
            yield return new ProcessResult<T>(processed, stopwatch.GetElapsedTime());
        }
    }

    private static ValueTask<T> TransformItemAsync(T item, CancellationToken ct)
    {
        // Core transformation logic
        return ValueTask.FromResult(item);
    }
}
```

### Key Benefits:
1. **Memory Efficiency**: Streams with `IAsyncEnumerable<T>` without loading entire datasets into memory.
2. **Cancellation Support**: Full support for cooperative cancellation tokens.
3. **Low Allocation**: Utilizes `ValueTask` for synchronous fast paths.";
        }

        if (promptLower.Contains("foundry") || promptLower.Contains("local") || promptLower.Contains("model") || promptLower.Contains("phi"))
        {
            return @"**Microsoft AI Foundry Local** brings state-of-the-art Generative AI models directly to your Windows device:

* **On-Device Privacy**: All prompts, embeddings, and completions execute locally on your machine—no data ever leaves your computer.
* **Hardware Acceleration**: Automatic execution provider negotiation utilizing **WinML**, **DirectML**, and **ONNX Runtime GenAI** across NPU, GPU, and CPU.
* **OpenAI-Compatible REST Interface**: Seamless integration with existing tools, SDKs, and chat interfaces.
* **Optimized Small Language Models (SLMs)**: Native support for Phi-3.5-mini, Phi-4-mini, Mistral-7B, Qwen2.5, and Whisper speech models.

You can switch the execution mode anytime in **Settings** to point directly to your local Foundry SDK or a running REST endpoint!";
        }

        if (promptLower.Contains("sqlite") || promptLower.Contains("database") || promptLower.Contains("history") || promptLower.Contains("store"))
        {
            return @"Your conversation history is managed locally using **SQLite** with the official `Microsoft.Data.Sqlite` provider:

* **ACID Compliance**: Full transaction safety with write-ahead logging (`WAL` mode).
* **Cascading Relations**: Deleting a session automatically removes all associated message records cleanly.
* **Indexed Queries**: Fast index on `(SessionId, Timestamp ASC)` ensures instant chat history loading even with thousands of messages.
* **Local Storage**: Stored securely in your Windows AppData folder under `%LOCALAPPDATA%\FoundryChatBot\chat_history.db`.";
        }

        if (promptLower.Contains("quantum") || promptLower.Contains("physics"))
        {
            return @"**Quantum Computing** fundamentally differs from classical computing by using quantum mechanics:

1. **Qubits vs. Bits**: While a classical bit is strictly `0` or `1`, a qubit exists in a **superposition** of states (\(\alpha|0\rangle + \beta|1\rangle\)) until measured.
2. **Entanglement**: Qubits can be entangled, meaning the state of one instantly correlates with another, enabling exponential parallelism for specific problem classes.
3. **Practical Applications**:
   * Molecular modeling and drug discovery
   * Optimization of supply chains and financial portfolios
   * Cryptographic research and quantum-safe algorithms.";
        }

        if (promptLower.Contains("hello") || promptLower.Contains("hi") || promptLower.Contains("hey") || promptLower.Contains("who are you"))
        {
            return "Hello! I am your **Foundry AI Assistant**, running locally on your device. I can help answer questions, write and debug code, design architectures, or analyze data. What would you like to explore today?";
        }

        return $"Thank you for asking! Regarding: **\"{rawPrompt}\"**\n\n" +
               "Here is a structured breakdown:\n\n" +
               "1. **Core Concept**: Analyzing this requires evaluating your specific environment requirements, performance targets, and data flow.\n" +
               "2. **Implementation Strategy**: Break down the task into modular, testable components with clearly defined boundaries.\n" +
               "3. **Verification**: Always validate with automated tests and real-world inputs to ensure resilience.\n\n" +
               "Feel free to ask follow-up questions or request specific code samples!";
    }
}
