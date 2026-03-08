namespace DeepDupService.Intelligence;

/// <summary>
/// Fallback provider when no LLM is available.
/// Returns structured "install Ollama" responses instead of errors.
/// </summary>
public sealed class NullProvider : ILLMProvider
{
    public string Name => "none";
    public bool IsLocal => true;

    public Task<bool> IsAvailableAsync(CancellationToken ct = default)
        => Task.FromResult(true); // Always "available" — it's the fallback

    public LLMCapabilities? GetCapabilities() => null;

    public Task<LLMResponse> GenerateAsync(LLMRequest request, CancellationToken ct = default)
        => Task.FromResult(new LLMResponse(
            "Intelligence features require a local LLM. Install Ollama (https://ollama.com) and pull a model (e.g., 'ollama pull llama3') to enable AI-powered explanations, natural language search, and smart recommendations.",
            0, 0, null, Name, TimeSpan.Zero));

    public Task<double[]?> EmbedAsync(string text, CancellationToken ct = default)
        => Task.FromResult<double[]?>(null);
}
