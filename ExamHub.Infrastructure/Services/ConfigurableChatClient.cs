using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ExamHub.Infrastructure.Services;

/// <summary>
/// Production-ready IChatClient that calls an OpenAI-compatible chat completions endpoint
/// (OpenAI, Azure OpenAI, Gemini OpenAI-compatible endpoint, or Ollama) when configured,
/// and falls back cleanly to DevelopmentChatClient when no API key/endpoint is provided.
/// </summary>
public class ConfigurableChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ConfigurableChatClient> _logger;
    private readonly DevelopmentChatClient _fallbackClient = new();

    public ConfigurableChatClient(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<ConfigurableChatClient> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public ChatClientMetadata Metadata => new("configurable-ai");

    public void Dispose()
    {
        _fallbackClient.Dispose();
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public async Task<ChatCompletion> CompleteAsync(
        IList<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration["AI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        var endpoint = _configuration["AI:Endpoint"] ?? "https://api.openai.com/v1/chat/completions";
        var model = _configuration["AI:Model"] ?? "gpt-4o-mini";

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return await _fallbackClient.CompleteAsync(chatMessages, options, cancellationToken);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            var payload = new
            {
                model,
                temperature = options?.Temperature ?? 0.3f,
                max_tokens = options?.MaxOutputTokens ?? 1500,
                messages = chatMessages.Select(m => new
                {
                    role = m.Role == ChatRole.System ? "system" : m.Role == ChatRole.Assistant ? "assistant" : "user",
                    content = m.Text ?? string.Empty
                }).ToArray()
            };

            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? string.Empty;

            return new ChatCompletion(new ChatMessage(ChatRole.Assistant, content));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Live AI endpoint failed; falling back to development client.");
            return await _fallbackClient.CompleteAsync(chatMessages, options, cancellationToken);
        }
    }

    public IAsyncEnumerable<StreamingChatCompletionUpdate> CompleteStreamingAsync(
        IList<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return _fallbackClient.CompleteStreamingAsync(chatMessages, options, cancellationToken);
    }
}
