using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;

namespace DeepDupService.Intelligence;

/// <summary>
/// Optional BYOK cloud LLM provider using OpenAI-compatible API format.
/// Requires explicit API key, respects privacy gates and budget caps via JDS CloudManager.
/// </summary>
public sealed class CloudLLMProvider : ILLMProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly Jds.Core.CloudManager _cloudManager;
    private readonly Jds.Core.PrivacyManager _privacyManager;
    private string _apiKey = "";
    private string _endpoint = "https://api.openai.com/v1";
    private string _model = "gpt-4o-mini";

    public CloudLLMProvider(Jds.Core.CloudManager cloudManager, Jds.Core.PrivacyManager privacyManager)
    {
        _cloudManager = cloudManager;
        _privacyManager = privacyManager;
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    }

    public string Name => "cloud";
    public bool IsLocal => false;

    public void Configure(string apiKey, string endpoint, string model)
    {
        _apiKey = apiKey;
        _endpoint = endpoint.TrimEnd('/');
        _model = model;
        _http.DefaultRequestHeaders.Clear();
        _http.DefaultRequestHeaders.Add("Authorization", $"Bearer {_apiKey}");
    }

    public Task<bool> IsAvailableAsync(CancellationToken ct = default)
        => Task.FromResult(!string.IsNullOrEmpty(_apiKey));

    public LLMCapabilities? GetCapabilities()
    {
        if (string.IsNullOrEmpty(_apiKey)) return null;
        return new LLMCapabilities(_model, 128000, true, true, IntelligenceTier.Pro);
    }

    public async Task<LLMResponse> GenerateAsync(LLMRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
            return new LLMResponse("Cloud LLM not configured. Add an API key in settings.", 0, 0, null, Name, TimeSpan.Zero);

        // Privacy gate: block if content contains PII
        if (Jds.Core.PrivacyManager.ShouldBlockCloudRouting(request.Prompt))
            return new LLMResponse("Request blocked: content contains sensitive information that cannot be sent to cloud.", 0, 0, null, Name, TimeSpan.Zero);

        // Budget gate via CloudManager
        var routeDecision = _cloudManager.Route(new Jds.Core.CloudRequest("llm-generate", false, false, request.MaxTokens));
        if (routeDecision.Target == Jds.Core.CloudRouteTarget.Local)
            return new LLMResponse($"Cloud request blocked by routing policy: {routeDecision.Reason}", 0, 0, null, Name, TimeSpan.Zero);

        var sw = Stopwatch.StartNew();
        try
        {
            var messages = new List<object>();
            if (request.SystemPrompt != null)
                messages.Add(new { role = "system", content = request.SystemPrompt });
            messages.Add(new { role = "user", content = Jds.Core.PrivacyManager.RedactSensitiveContent(request.Prompt) });

            var body = new
            {
                model = _model,
                messages,
                max_tokens = request.MaxTokens,
                temperature = request.Temperature
            };

            var resp = await _http.PostAsJsonAsync($"{_endpoint}/chat/completions", body, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                return new LLMResponse($"Cloud error: {resp.StatusCode}", 0, 0, null, Name, sw.Elapsed);
            }

            var result = await resp.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: ct);
            sw.Stop();

            var tokensIn = result?.Usage?.PromptTokens ?? 0;
            var tokensOut = result?.Usage?.CompletionTokens ?? 0;
            var cost = EstimateCost(tokensIn, tokensOut);

            // Record spend
            _cloudManager.RecordSpend(routeDecision.ProviderName ?? "cloud", cost);

            return new LLMResponse(
                result?.Choices?.FirstOrDefault()?.Message?.Content?.Trim() ?? "",
                tokensIn, tokensOut, cost, Name, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            sw.Stop();
            return new LLMResponse($"Cloud error: {ex.Message}", 0, 0, null, Name, sw.Elapsed);
        }
    }

    public Task<double[]?> EmbedAsync(string text, CancellationToken ct = default)
        => Task.FromResult<double[]?>(null); // Not implemented for v1

    private static double EstimateCost(int tokensIn, int tokensOut)
    {
        // GPT-4o-mini pricing estimate: $0.15/1M input, $0.60/1M output
        return (tokensIn * 0.15 / 1_000_000) + (tokensOut * 0.60 / 1_000_000);
    }

    public void Dispose() => _http.Dispose();

    // ---- OpenAI-compatible response DTOs ----

    private class ChatCompletionResponse
    {
        [JsonPropertyName("choices")]
        public List<ChatChoice>? Choices { get; set; }
        [JsonPropertyName("usage")]
        public ChatUsage? Usage { get; set; }
    }

    private class ChatChoice
    {
        [JsonPropertyName("message")]
        public ChatMessage? Message { get; set; }
    }

    private class ChatMessage
    {
        [JsonPropertyName("content")]
        public string? Content { get; set; }
    }

    private class ChatUsage
    {
        [JsonPropertyName("prompt_tokens")]
        public int PromptTokens { get; set; }
        [JsonPropertyName("completion_tokens")]
        public int CompletionTokens { get; set; }
    }
}
