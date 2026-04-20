using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DevOpsAgent.Demo.Config;
using DevOpsAgent.Demo.Models;
using Microsoft.Extensions.Logging;

namespace DevOpsAgent.Demo.OpenAI;

public sealed class ResponsesApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly AgentOptions _options;
    private readonly ILogger<ResponsesApiClient> _logger;

    public ResponsesApiClient(HttpClient httpClient, AgentOptions options, ILogger<ResponsesApiClient> logger)
    {
        _httpClient = httpClient;
        _options = options;
        _logger = logger;
    }

    public async Task<ResponsesCreateResponse> CreateResponseAsync(ResponsesCreateRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = !string.IsNullOrWhiteSpace(_options.OpenAiApiKey)
            ? _options.OpenAiApiKey
            : Environment.GetEnvironmentVariable("OPENAI_API_KEY");

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("OpenAI API key is not set. Configure Agent:OpenAiApiKey in appsettings.json or set OPENAI_API_KEY.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "responses")
        {
            Content = new StringContent(JsonSerializer.Serialize(request, JsonOptions), Encoding.UTF8, "application/json")
        };

        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var response = await _httpClient.SendAsync(message, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("OpenAI API error: {StatusCode} {Body}", (int)response.StatusCode, content);
            throw new InvalidOperationException($"OpenAI Responses API failed with {(int)response.StatusCode}: {content}");
        }

        var model = JsonSerializer.Deserialize<ResponsesCreateResponse>(content, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize OpenAI response.");

        return model;
    }
}
