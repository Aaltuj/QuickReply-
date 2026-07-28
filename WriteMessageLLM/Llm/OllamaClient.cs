using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using WriteMessageLLM.Diagnostics;

namespace WriteMessageLLM.Llm;

internal sealed class OllamaClient : ILlmClient
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private static readonly SemaphoreSlim RequestGate = new(1, 1);
    private static readonly HttpClient HttpClient = new(
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip
                | System.Net.DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        })
    {
        Timeout = TimeSpan.FromSeconds(90),
    };

    private readonly OllamaOptions _options;
    private readonly AppLogger _logger;

    public OllamaClient(OllamaOptions options, AppLogger? logger = null)
    {
        _options = options;
        _logger = logger ?? AppLogger.Instance;
    }

    public async Task<string> CompleteAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!await RequestGate.WaitAsync(0, cancellationToken))
        {
            throw new LlmException("A reply request is already running.");
        }

        using IDisposable operation = _logger.BeginOperation(
            "Ollama chat",
            $"Endpoint={_options.BaseUri} Model={_options.Model}");

        try
        {
            if (_options.BaseUri.Host.Equals("ollama.com", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                throw new LlmException(
                    "OLLAMA_API_KEY is not set. Add it to your user environment variables, then reload the extension.");
            }

            using HttpRequestMessage message = new(HttpMethod.Post, new Uri(_options.BaseUri, "chat"));
            if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            }

            OllamaMessage[] messages = new OllamaMessage[request.Messages.Count];
            for (int index = 0; index < request.Messages.Count; index++)
            {
                messages[index] = new OllamaMessage(
                    request.Messages[index].Role,
                    request.Messages[index].Content);
            }

            OllamaChatRequest payload = new(
                _options.Model,
                messages,
                false,
                new OllamaGenerationOptions(request.Temperature, request.MaxOutputTokens));
            message.Content = JsonContent.Create(
                payload,
                OllamaJsonContext.Default.OllamaChatRequest);

            using HttpResponseMessage response = await HttpClient.SendAsync(
                message,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            _logger.Info($"Ollama HTTP response status={(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                throw new LlmException("Ollama returned a response that exceeded the safety limit.");
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LlmException(GetSafeHttpError(response.StatusCode));
            }

            OllamaChatResponse? result = JsonSerializer.Deserialize(
                body,
                OllamaJsonContext.Default.OllamaChatResponse);
            string? content = result?.Message?.Content?.Trim();
            if (string.IsNullOrWhiteSpace(content))
            {
                throw new LlmException("Ollama returned an empty response.");
            }

            return content;
        }
        catch (LlmException)
        {
            throw;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.Error("Ollama request timed out.", ex);
            throw new LlmException("Ollama did not respond within 90 seconds.", ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.Error("Ollama connection failed.", ex);
            throw new LlmException("Could not connect to Ollama. Check your network and API URL.", ex);
        }
        finally
        {
            RequestGate.Release();
        }
    }

    private static string GetSafeHttpError(System.Net.HttpStatusCode statusCode) =>
        statusCode switch
        {
            System.Net.HttpStatusCode.Unauthorized => "Ollama rejected the API key.",
            System.Net.HttpStatusCode.Forbidden => "Ollama denied access to this model.",
            System.Net.HttpStatusCode.NotFound => "The configured Ollama model was not found.",
            System.Net.HttpStatusCode.TooManyRequests => "Ollama rate-limited the request. Try again later.",
            _ => $"Ollama request failed with HTTP status {(int)statusCode}.",
        };
}

internal sealed record OllamaChatRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("messages")] OllamaMessage[] Messages,
    [property: JsonPropertyName("stream")] bool Stream,
    [property: JsonPropertyName("options")] OllamaGenerationOptions Options);

internal sealed record OllamaMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

internal sealed record OllamaGenerationOptions(
    [property: JsonPropertyName("temperature")] double Temperature,
    [property: JsonPropertyName("num_predict")] int MaxOutputTokens);

internal sealed record OllamaChatResponse(
    [property: JsonPropertyName("message")] OllamaMessage? Message);

[JsonSerializable(typeof(OllamaChatResponse))]
[JsonSerializable(typeof(OllamaChatRequest))]
internal sealed partial class OllamaJsonContext : JsonSerializerContext;
