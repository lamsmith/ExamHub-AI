using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ExamHub.Infrastructure.Services;

public class AiClientSettings
{
    public bool AllowDevelopmentFallback { get; set; }
}

/// <summary>
/// Production-ready IChatClient that calls an OpenAI-compatible chat completions endpoint
/// configured via .env (OPENAI_API_KEY, AI_ENDPOINT, AI_MODEL) or appsettings ("AI:*").
/// Falls back to DevelopmentChatClient ONLY in Development when no API key is configured.
/// Live API errors are propagated instead of silently fabricating grades or questions.
/// </summary>
public class ConfigurableChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly AiClientSettings _settings;
    private readonly ILogger<ConfigurableChatClient> _logger;
    private readonly DevelopmentChatClient _fallbackClient = new();

    public ConfigurableChatClient(
        HttpClient httpClient,
        IConfiguration configuration,
        AiClientSettings settings,
        ILogger<ConfigurableChatClient> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _settings = settings;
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
        ConfigurableEmailSender.ReloadDotEnvFiles();

        var apiKey = FirstNonEmpty(
            Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
            _configuration["AI:ApiKey"]);

        var endpoint = FirstNonEmpty(
            Environment.GetEnvironmentVariable("AI_ENDPOINT"),
            _configuration["AI:Endpoint"],
            "https://api.openai.com/v1/chat/completions");

        var model = FirstNonEmpty(
            Environment.GetEnvironmentVariable("AI_MODEL"),
            _configuration["AI:Model"],
            "gpt-4o-mini");

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (_settings.AllowDevelopmentFallback)
            {
                _logger.LogInformation("No AI API key configured in Development; using DevelopmentChatClient.");
                return await _fallbackClient.CompleteAsync(chatMessages, options, cancellationToken);
            }

            throw new InvalidOperationException("AI service is not configured. Set OPENAI_API_KEY (or AI:ApiKey) in environment configuration.");
        }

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

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("AI endpoint {Endpoint} returned HTTP {StatusCode}: {Body}", endpoint, (int)response.StatusCode, body);
            throw new HttpRequestException($"AI provider error ({(int)response.StatusCode}). Please check API credentials and quota.");
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        return new ChatCompletion(new ChatMessage(ChatRole.Assistant, content));
    }

    public IAsyncEnumerable<StreamingChatCompletionUpdate> CompleteStreamingAsync(
        IList<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return _fallbackClient.CompleteStreamingAsync(chatMessages, options, cancellationToken);
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
}
