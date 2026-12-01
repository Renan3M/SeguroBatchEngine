using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace SeguroBatchEngine.Worker.Services;

public sealed class GeminiDirectChatService : IChatCompletionService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _modelId;

    public IReadOnlyDictionary<string, object?> Attributes { get; } = new Dictionary<string, object?>();

    public GeminiDirectChatService(HttpClient httpClient, string apiKey, string modelId = "gemini-3.5-flash")
    {
        _httpClient = httpClient;
        _apiKey = apiKey;
        _modelId = modelId;
    }

   private static readonly string[] ModelosFallback =
    [
        "gemini-3.5-flash",
        "gemini-3.8-flash",
        "gemini-flash-latest",
        "gemini-3.7-flash"
    ];

    public async Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
        ChatHistory chatHistory,
        PromptExecutionSettings? executionSettings = null,
        Kernel? kernel = null,
        CancellationToken cancellationToken = default)
    {
        var prompt = string.Join("\n", chatHistory.Select(m => m.Content));

        var payload = new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = prompt } } }
            },
            generationConfig = new
            {
                temperature = 0.0,
                responseMimeType = "application/json",
                thinkingConfig = new { thinkingBudget = 0 }
            }
        };

        HttpResponseMessage? response = null;
        var modelosParaTentar = new[] { _modelId }
            .Concat(ModelosFallback)
            .Distinct();

foreach (var modelo in modelosParaTentar)
        {
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{modelo}:generateContent?key={_apiKey}";
            response = await _httpClient.PostAsJsonAsync(url, payload, cancellationToken);

            if (response.IsSuccessStatusCode)
                break;

            // 429 é limite da chave/projeto: não adianta trocar de modelo, deixa o Polly esperar
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                response.EnsureSuccessStatusCode();

            // 503 é indisponibilidade pontual do modelo: tenta o próximo da lista
            if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
                response.EnsureSuccessStatusCode();
        }

        response!.EnsureSuccessStatusCode();

        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var text = doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString();

        return [new ChatMessageContent(AuthorRole.Assistant, text)];
    }

    public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
        ChatHistory chatHistory,
        PromptExecutionSettings? executionSettings = null,
        Kernel? kernel = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();
}