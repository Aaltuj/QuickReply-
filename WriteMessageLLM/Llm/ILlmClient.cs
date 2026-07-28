using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WriteMessageLLM.Llm;

internal interface ILlmClient
{
    Task<string> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}

internal sealed record LlmMessage(string Role, string Content);

internal sealed record LlmRequest(
    IReadOnlyList<LlmMessage> Messages,
    double Temperature = 0.3,
    int MaxOutputTokens = 1200);

internal sealed class LlmException : Exception
{
    public LlmException(string message)
        : base(message)
    {
    }

    public LlmException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
