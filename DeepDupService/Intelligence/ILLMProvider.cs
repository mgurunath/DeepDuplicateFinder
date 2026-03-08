namespace DeepDupService.Intelligence;

public interface ILLMProvider
{
    string Name { get; }
    bool IsLocal { get; }
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
    Task<LLMResponse> GenerateAsync(LLMRequest request, CancellationToken ct = default);
    Task<double[]?> EmbedAsync(string text, CancellationToken ct = default);
    LLMCapabilities? GetCapabilities();
}
