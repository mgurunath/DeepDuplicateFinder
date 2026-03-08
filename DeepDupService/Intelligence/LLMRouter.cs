using Microsoft.Extensions.Logging;

namespace DeepDupService.Intelligence;

/// <summary>
/// Deterministic policy router for LLM requests.
/// Routes: PII → LocalOnly/Reject. Then follows IntelligenceMode policy.
/// On failure, falls through to next provider, ultimately to NullProvider.
/// </summary>
public sealed class LLMRouter
{
    private readonly OllamaProvider _ollama;
    private readonly CloudLLMProvider _cloud;
    private readonly NullProvider _null = new();
    private readonly Store _store;
    private readonly ILogger<LLMRouter> _log;

    private IntelligenceMode _mode = IntelligenceMode.LocalPreferred;
    private IntelligenceTier _tier = IntelligenceTier.Standard;

    public LLMRouter(OllamaProvider ollama, CloudLLMProvider cloud, Store store, ILogger<LLMRouter> log)
    {
        _ollama = ollama;
        _cloud = cloud;
        _store = store;
        _log = log;
    }

    public IntelligenceMode Mode
    {
        get => _mode;
        set => _mode = value;
    }

    public IntelligenceTier Tier
    {
        get => _tier;
        set => _tier = value;
    }

    /// <summary>Get the token limit for the current tier.</summary>
    public int GetMaxTokens() => _tier switch
    {
        IntelligenceTier.Lite => 256,
        IntelligenceTier.Standard => 1024,
        IntelligenceTier.Pro => 2048,
        _ => 512
    };

    public async Task<LLMResponse> GenerateAsync(LLMRequest request, LLMAction action, CancellationToken ct = default)
    {
        // Enforce tier token limits
        var maxTokens = Math.Min(request.MaxTokens, GetMaxTokens());
        var adjustedRequest = request with { MaxTokens = maxTokens };

        // PII check: force local or reject
        var containsPII = Jds.Core.PrivacyManager.ShouldBlockCloudRouting(request.Prompt);

        var providers = GetProviderOrder(containsPII);
        LLMResponse? lastResponse = null;

        foreach (var provider in providers)
        {
            if (!await provider.IsAvailableAsync(ct)) continue;

            var response = await provider.GenerateAsync(adjustedRequest, ct);

            // Track usage — fire-and-forget; telemetry must never crash the API response
            try
            {
                await _store.RecordLLMUsage(
                    provider.Name, provider.GetCapabilities()?.ModelName,
                    action.ToString(), response.TokensIn, response.TokensOut,
                    response.Cost ?? 0, (int)response.Elapsed.TotalMilliseconds);
            }
            catch (Exception ex) { _log.LogWarning(ex, "Failed to record LLM usage telemetry"); }

            // If response looks like an error from the provider, try next
            if (response.Text.StartsWith("Ollama error:") || response.Text.StartsWith("Cloud error:"))
            {
                lastResponse = response;
                _log.LogWarning("Provider {Provider} failed: {Error}", provider.Name, response.Text);
                continue;
            }

            return response;
        }

        // All providers failed — return last error or null provider response
        return lastResponse ?? await _null.GenerateAsync(adjustedRequest, ct);
    }

    public async Task<double[]?> EmbedAsync(string text, CancellationToken ct = default)
    {
        // Embeddings: prefer local
        if (await _ollama.IsAvailableAsync(ct))
        {
            var result = await _ollama.EmbedAsync(text, ct);
            if (result != null) return result;
        }

        if (_mode != IntelligenceMode.LocalOnly && await _cloud.IsAvailableAsync(ct))
            return await _cloud.EmbedAsync(text, ct);

        return null;
    }

    public async Task<bool> IsAnyProviderAvailableAsync(CancellationToken ct = default)
    {
        return await _ollama.IsAvailableAsync(ct) ||
               (_mode != IntelligenceMode.LocalOnly && await _cloud.IsAvailableAsync(ct));
    }

    public string GetActiveProviderName()
    {
        var cap = _ollama.GetCapabilities();
        if (cap != null) return $"ollama ({cap.ModelName})";
        if (_mode != IntelligenceMode.LocalOnly && _cloud.GetCapabilities() != null)
            return $"cloud ({_cloud.GetCapabilities()!.ModelName})";
        return "none";
    }

    private ILLMProvider[] GetProviderOrder(bool containsPII)
    {
        if (containsPII)
        {
            // PII: only local or null
            return _mode == IntelligenceMode.CloudOnly
                ? new ILLMProvider[] { _null }
                : new ILLMProvider[] { _ollama, _null };
        }

        return _mode switch
        {
            IntelligenceMode.LocalOnly => new ILLMProvider[] { _ollama, _null },
            IntelligenceMode.LocalPreferred => new ILLMProvider[] { _ollama, _cloud, _null },
            IntelligenceMode.CloudPreferred => new ILLMProvider[] { _cloud, _ollama, _null },
            IntelligenceMode.CloudOnly => new ILLMProvider[] { _cloud, _null },
            _ => new ILLMProvider[] { _ollama, _cloud, _null }
        };
    }
}
