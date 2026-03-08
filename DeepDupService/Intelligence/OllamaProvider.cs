using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeepDupService.Intelligence;

public sealed class OllamaProvider : ILLMProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private string? _activeModel;
    private LLMCapabilities? _capabilities;

    // Circuit breaker: stop hammering Ollama when it can't handle generate calls
    private int _consecutiveFailures;
    private DateTime _circuitOpenUntil = DateTime.MinValue;
    private const int CircuitBreakerThreshold = 2;         // open after 2 consecutive failures
    private static readonly TimeSpan CircuitOpenDuration = TimeSpan.FromMinutes(30);

    // Deterministic model ranking by tier
    private static readonly Dictionary<IntelligenceTier, string[]> TierPreferences = new()
    {
        [IntelligenceTier.Lite] = new[] { "phi3:mini", "phi3", "qwen2:0.5b", "tinyllama", "gemma:2b", "phi" },
        [IntelligenceTier.Standard] = new[] { "llama3:8b", "llama3.1:8b", "llama3", "mistral:7b", "mistral", "qwen2:7b", "gemma:7b" },
        [IntelligenceTier.Pro] = new[] { "llama3:70b", "llama3.1:70b", "qwen2:14b", "mixtral", "deepseek-coder:33b", "codellama:34b" }
    };

    // Models known to support embeddings
    private static readonly HashSet<string> EmbeddingModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "nomic-embed-text", "mxbai-embed-large", "all-minilm", "snowflake-arctic-embed"
    };

    public OllamaProvider(string baseUrl = "http://localhost:11434")
    {
        _baseUrl = baseUrl;
        _http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl),
            Timeout = TimeSpan.FromMinutes(5)
        };
    }

    public string Name => "ollama";
    public bool IsLocal => true;

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        // Circuit breaker: if we've had repeated generate failures, don't even check
        if (_consecutiveFailures >= CircuitBreakerThreshold && DateTime.UtcNow < _circuitOpenUntil)
            return false;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8)); // Generous timeout — Ollama can be slow when disk is busy
            var resp = await _http.GetAsync("/api/tags", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public LLMCapabilities? GetCapabilities() => _capabilities;

    /// <summary>Discover installed models and select the best one for the given tier.</summary>
    public async Task<List<LLMModelInfo>> DiscoverModelsAsync(CancellationToken ct = default)
    {
        var models = new List<LLMModelInfo>();
        try
        {
            var resp = await _http.GetAsync("/api/tags", ct);
            if (!resp.IsSuccessStatusCode) return models;

            var json = await resp.Content.ReadFromJsonAsync<OllamaTagsResponse>(cancellationToken: ct);
            if (json?.Models == null) return models;

            foreach (var m in json.Models)
            {
                var tier = InferTier(m.Name, m.Size);
                var ctx = InferContextLength(m.Name);
                var supportsEmbed = EmbeddingModels.Any(e => m.Name.Contains(e, StringComparison.OrdinalIgnoreCase));
                models.Add(new LLMModelInfo(m.Name, "local", m.Details?.Quantization, m.Size, ctx, false, tier));
            }
        }
        catch { }
        return models;
    }

    /// <summary>Select default model for a given tier using deterministic ranking.</summary>
    public string? SelectDefaultModel(List<LLMModelInfo> available, IntelligenceTier preferredTier)
    {
        // 1. Exact preferred tier match by ranked name
        foreach (var preferred in TierPreferences[preferredTier])
        {
            var match = available.FirstOrDefault(m =>
                m.Name.StartsWith(preferred, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match.Name;
        }

        // 2. Same tier, any model
        var sameTier = available.FirstOrDefault(m => m.Tier == preferredTier);
        if (sameTier != null) return sameTier.Name;

        // 3. Adjacent tier (prefer downgrade over upgrade for safety)
        if (preferredTier == IntelligenceTier.Pro)
        {
            var std = available.FirstOrDefault(m => m.Tier == IntelligenceTier.Standard);
            if (std != null) return std.Name;
        }
        if (preferredTier == IntelligenceTier.Lite)
        {
            var std = available.FirstOrDefault(m => m.Tier == IntelligenceTier.Standard);
            if (std != null) return std.Name;
        }

        // 4. Any available model
        return available.FirstOrDefault()?.Name;
    }

    public void SetActiveModel(string modelName)
    {
        _activeModel = modelName;
        var tier = InferTier(modelName, null);
        _capabilities = new LLMCapabilities(
            modelName,
            InferContextLength(modelName),
            EmbeddingModels.Any(e => modelName.Contains(e, StringComparison.OrdinalIgnoreCase)),
            true,
            tier);
    }

    public async Task<LLMResponse> GenerateAsync(LLMRequest request, CancellationToken ct = default)
    {
        if (_activeModel == null)
            return new LLMResponse("No model selected. Install Ollama and pull a model.", 0, 0, null, Name, TimeSpan.Zero);

        var sw = Stopwatch.StartNew();
        try
        {
            var body = new OllamaGenerateRequest
            {
                Model = _activeModel,
                Prompt = request.Prompt,
                System = request.SystemPrompt,
                Stream = false,
                Options = new OllamaOptions
                {
                    NumPredict = request.MaxTokens,
                    Temperature = request.Temperature
                }
            };

            if (request.JsonMode)
                body.Format = "json";

            var resp = await _http.PostAsJsonAsync("/api/generate", body, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                RecordFailure();
                return new LLMResponse($"Ollama error: {resp.StatusCode}", 0, 0, null, Name, sw.Elapsed);
            }

            var result = await resp.Content.ReadFromJsonAsync<OllamaGenerateResponse>(cancellationToken: ct);
            sw.Stop();

            // Success — reset circuit breaker
            _consecutiveFailures = 0;

            return new LLMResponse(
                result?.Response?.Trim() ?? "",
                result?.PromptEvalCount ?? 0,
                result?.EvalCount ?? 0,
                null,
                Name,
                sw.Elapsed);
        }
        catch (OperationCanceledException)
        {
            RecordFailure();
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            RecordFailure();
            return new LLMResponse($"Ollama error: {ex.Message}", 0, 0, null, Name, sw.Elapsed);
        }
    }

    private void RecordFailure()
    {
        _consecutiveFailures++;
        if (_consecutiveFailures >= CircuitBreakerThreshold)
            _circuitOpenUntil = DateTime.UtcNow + CircuitOpenDuration;
    }

    public async Task<double[]?> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (_activeModel == null) return null;

        try
        {
            var body = new { model = _activeModel, prompt = text };
            var resp = await _http.PostAsJsonAsync("/api/embeddings", body, ct);
            if (!resp.IsSuccessStatusCode) return null;

            var result = await resp.Content.ReadFromJsonAsync<OllamaEmbeddingResponse>(cancellationToken: ct);
            return result?.Embedding;
        }
        catch
        {
            return null;
        }
    }

    private static IntelligenceTier InferTier(string name, long? sizeBytes)
    {
        var lower = name.ToLowerInvariant();

        // Size-based inference
        if (sizeBytes.HasValue)
        {
            var gb = sizeBytes.Value / (1024.0 * 1024 * 1024);
            if (gb > 20) return IntelligenceTier.Pro;
            if (gb > 3) return IntelligenceTier.Standard;
            return IntelligenceTier.Lite;
        }

        // Name-based inference
        if (lower.Contains("70b") || lower.Contains("34b") || lower.Contains("33b") || lower.Contains("14b") || lower.Contains("mixtral"))
            return IntelligenceTier.Pro;
        if (lower.Contains("7b") || lower.Contains("8b") || lower.Contains("mistral") || lower.Contains("llama3"))
            return IntelligenceTier.Standard;
        return IntelligenceTier.Lite;
    }

    private static int InferContextLength(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("llama3")) return 8192;
        if (lower.Contains("mistral")) return 8192;
        if (lower.Contains("mixtral")) return 32768;
        if (lower.Contains("qwen")) return 8192;
        if (lower.Contains("phi3")) return 4096;
        return 4096;
    }

    public void Dispose() => _http.Dispose();

    // ---- Ollama API DTOs ----

    private class OllamaTagsResponse
    {
        [JsonPropertyName("models")]
        public List<OllamaModel>? Models { get; set; }
    }

    private class OllamaModel
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
        [JsonPropertyName("size")]
        public long Size { get; set; }
        [JsonPropertyName("details")]
        public OllamaModelDetails? Details { get; set; }
    }

    private class OllamaModelDetails
    {
        [JsonPropertyName("quantization_level")]
        public string? Quantization { get; set; }
        [JsonPropertyName("parameter_size")]
        public string? ParameterSize { get; set; }
    }

    private class OllamaGenerateRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = "";
        [JsonPropertyName("prompt")]
        public string Prompt { get; set; } = "";
        [JsonPropertyName("system")]
        public string? System { get; set; }
        [JsonPropertyName("stream")]
        public bool Stream { get; set; }
        [JsonPropertyName("format")]
        public string? Format { get; set; }
        [JsonPropertyName("options")]
        public OllamaOptions? Options { get; set; }
    }

    private class OllamaOptions
    {
        [JsonPropertyName("num_predict")]
        public int NumPredict { get; set; }
        [JsonPropertyName("temperature")]
        public double Temperature { get; set; }
    }

    private class OllamaGenerateResponse
    {
        [JsonPropertyName("response")]
        public string? Response { get; set; }
        [JsonPropertyName("prompt_eval_count")]
        public int PromptEvalCount { get; set; }
        [JsonPropertyName("eval_count")]
        public int EvalCount { get; set; }
    }

    private class OllamaEmbeddingResponse
    {
        [JsonPropertyName("embedding")]
        public double[]? Embedding { get; set; }
    }
}
