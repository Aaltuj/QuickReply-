using System;

namespace WriteMessageLLM.Llm;

internal sealed record OllamaOptions(Uri BaseUri, string ApiKey, string Model)
{
    private const string DefaultBaseUrl = "https://ollama.com/api/";
    private const string DefaultModel = "gpt-oss:20b";

    public static OllamaOptions FromEnvironment()
    {
        string baseUrl = Environment.GetEnvironmentVariable("OLLAMA_BASE_URL") ?? DefaultBaseUrl;
        string apiKey = Environment.GetEnvironmentVariable("OLLAMA_API_KEY") ?? string.Empty;
        string model = Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? DefaultModel;

        if (!Uri.TryCreate(EnsureTrailingSlash(baseUrl), UriKind.Absolute, out Uri? baseUri))
        {
            throw new LlmException("OLLAMA_BASE_URL is not a valid absolute URL.");
        }

        bool secureRemote = baseUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool localDevelopment = baseUri.IsLoopback
            && baseUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!secureRemote && !localDevelopment)
        {
            throw new LlmException(
                "OLLAMA_BASE_URL must use HTTPS. HTTP is allowed only for a loopback address.");
        }

        if (!string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new LlmException("OLLAMA_BASE_URL cannot contain a query string or fragment.");
        }

        if (apiKey.Length > 4096 || apiKey.Contains('\r') || apiKey.Contains('\n'))
        {
            throw new LlmException("OLLAMA_API_KEY has an invalid format.");
        }

        if (string.IsNullOrWhiteSpace(model)
            || model.Length > 128
            || model.IndexOfAny(['\r', '\n', '\t']) >= 0)
        {
            throw new LlmException("OLLAMA_MODEL has an invalid format.");
        }

        return new OllamaOptions(baseUri, apiKey, model);
    }

    private static string EnsureTrailingSlash(string value) =>
        value.EndsWith('/') ? value : value + "/";
}
