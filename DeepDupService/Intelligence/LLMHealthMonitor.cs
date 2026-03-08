using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeepDupService.Intelligence;

/// <summary>
/// Background service that monitors Ollama health every 30 seconds,
/// discovers models, and updates the model catalog in the database.
/// </summary>
public sealed class LLMHealthMonitor : BackgroundService
{
    private readonly OllamaProvider _ollama;
    private readonly Store _store;
    private readonly LLMRouter _router;
    private readonly ILogger<LLMHealthMonitor> _log;

    private bool _wasAvailable;
    private IntelligenceTier _defaultTier = IntelligenceTier.Standard;

    public bool IsOllamaAvailable => _wasAvailable;

    public LLMHealthMonitor(OllamaProvider ollama, Store store, LLMRouter router, ILogger<LLMHealthMonitor> log)
    {
        _ollama = ollama;
        _store = store;
        _router = router;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Brief delay to allow DB init from IndexWorker
        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);

        // Load intelligence mode from settings
        try
        {
            var modeSetting = await _store.GetSetting("intelligenceMode");
            if (Enum.TryParse<IntelligenceMode>(modeSetting, true, out var mode))
                _router.Mode = mode;

            var tierSetting = await _store.GetSetting("intelligenceTier");
            if (Enum.TryParse<IntelligenceTier>(tierSetting, true, out var tier))
            {
                _router.Tier = tier;
                _defaultTier = tier;
            }
        }
        catch { /* DB may not be initialized yet, use defaults */ }

        // Initial discovery with retry — ensure Ollama is detected ASAP on startup
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await DiscoverAndSelectAsync(stoppingToken);
            if (_wasAvailable) break;
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }

        // Health check loop
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                var available = await _ollama.IsAvailableAsync(stoppingToken);

                if (available != _wasAvailable)
                {
                    _wasAvailable = available;
                    _log.LogInformation("Ollama status changed: {Status}", available ? "Available" : "Unavailable");

                    if (available)
                        await DiscoverAndSelectAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "LLM health check error");
            }
        }
    }

    private async Task DiscoverAndSelectAsync(CancellationToken ct)
    {
        var available = await _ollama.IsAvailableAsync(ct);
        _wasAvailable = available;

        if (!available)
        {
            _log.LogInformation("Ollama not available — AI features will use fallback");
            return;
        }

        var models = await _ollama.DiscoverModelsAsync(ct);
        if (models.Count == 0)
        {
            _log.LogWarning("Ollama running but no models installed. Run 'ollama pull llama3' to get started.");
            return;
        }

        // Update model catalog in DB
        foreach (var m in models)
            await _store.UpsertLLMModel(m.Name, m.Source, m.Quantization, m.ContextLength, m.SizeBytes, m.Tier.ToString());

        // Check if we have a saved default
        var savedDefault = await _store.GetSetting("defaultModel");
        if (savedDefault != null && models.Any(m => m.Name == savedDefault))
        {
            _ollama.SetActiveModel(savedDefault);
            await _store.SetDefaultModel(savedDefault);
            _log.LogInformation("Using saved default model: {Model}", savedDefault);
            return;
        }

        // Deterministic selection
        var selected = _ollama.SelectDefaultModel(models, _defaultTier);
        if (selected != null)
        {
            _ollama.SetActiveModel(selected);
            await _store.SetDefaultModel(selected);
            await _store.SetSetting("defaultModel", selected);
            _log.LogInformation("Auto-selected model: {Model} (tier: {Tier})", selected, _defaultTier);
        }
    }
}
