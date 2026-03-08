using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;

namespace DeepDupService.Intelligence;

// ──────────────────────────────────────────────────────────────────
// ADAPTIVE INTELLIGENCE ENGINE
// Uses the app's own LLM to analyze user behavior telemetry and
// automatically tune performance, UI hints, and scan priorities.
// Runs as a background service; analyses trigger every 5 minutes
// or on scan completion.
// ──────────────────────────────────────────────────────────────────

/// <summary>Telemetry event from the frontend.</summary>
public record TelemetryEvent(
    string Kind,          // click | dwell | rage_click | scroll | view_switch | search | scan_wait | perf
    string Target,        // UI element or area identifier
    double? DurationMs,   // how long (dwell, wait)
    int? Count,           // click count (rage), result count (search)
    string? Detail,       // extra context (search query, error, etc.)
    DateTimeOffset Timestamp);

/// <summary>Aggregated telemetry snapshot for LLM analysis.</summary>
public class TelemetrySummary
{
    public int TotalClicks { get; set; }
    public int RageClicks { get; set; }
    public Dictionary<string, double> DwellTimeByArea { get; set; } = new();
    public Dictionary<string, int> ClicksByArea { get; set; } = new();
    public List<string> RecentSearches { get; set; } = new();
    public double AvgScanWaitMs { get; set; }
    public double Pass1DurationMs { get; set; }
    public double Pass2DurationMs { get; set; }
    public double Pass3DurationMs { get; set; }
    public int FilesPerSecond { get; set; }
    public int HashesPerSecond { get; set; }
    public int TotalFiles { get; set; }
    public int ErrorCount { get; set; }
    public string MostClickedArea { get; set; } = "";
    public string LongestDwellArea { get; set; } = "";
    public string? UserFrustrationArea { get; set; }
}

/// <summary>AI-generated insight from telemetry analysis.</summary>
public class AdaptiveInsight
{
    public string Category { get; set; } = "";       // performance | ux | priority | warning
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? AutoAction { get; set; }           // auto-tuning action taken (or null if suggestion only)
    public string Severity { get; set; } = "info";    // info | warning | critical
    public DateTimeOffset GeneratedAt { get; set; }
}

/// <summary>Current auto-tuning state.</summary>
public class AutoTuneState
{
    public int RecommendedConcurrency { get; set; }
    public int RecommendedBatchSize { get; set; } = 1000;
    public List<string> PriorityFolders { get; set; } = new();
    public List<string> ActiveInsights { get; set; } = new();
    public DateTimeOffset LastAnalysis { get; set; }
    public int AnalysisCount { get; set; }
}

public sealed class AdaptiveIntelligence : BackgroundService
{
    private readonly LLMRouter _llm;
    private readonly Store _store;
    private readonly ILogger<AdaptiveIntelligence> _log;

    // In-memory telemetry buffer — frontend posts events, we aggregate
    private readonly ConcurrentQueue<TelemetryEvent> _eventBuffer = new();
    private readonly ConcurrentDictionary<string, double> _dwellAccum = new();
    private readonly ConcurrentDictionary<string, int> _clickAccum = new();
    private volatile int _rageClickCount;
    private volatile int _totalClicks;
    private readonly Queue<string> _recentSearches = new();
    private readonly object _searchLock = new();

    // Performance metrics fed by IndexWorker (stored as long ms for volatile safety)
    private volatile int _lastPass1Ms;
    private volatile int _lastPass2Ms;
    private volatile int _lastPass3Ms;
    private volatile int _lastFilesPerSec;
    private volatile int _lastHashesPerSec;
    private volatile int _lastTotalFiles;
    private volatile int _lastErrors;

    // Analysis results
    private readonly List<AdaptiveInsight> _insights = new();
    private readonly object _insightLock = new();
    private AutoTuneState _tuneState = new();

    // Trigger analysis
    private readonly ManualResetEventSlim _analysisRequested = new(false);

    public AdaptiveIntelligence(LLMRouter llm, Store store, ILogger<AdaptiveIntelligence> log)
    {
        _llm = llm;
        _store = store;
        _log = log;
    }

    // ── Public API: ingest telemetry ──

    /// <summary>Record a batch of telemetry events from the frontend.</summary>
    public void IngestEvents(IEnumerable<TelemetryEvent> events)
    {
        foreach (var e in events)
        {
            _eventBuffer.Enqueue(e);

            switch (e.Kind)
            {
                case "click":
                    Interlocked.Increment(ref _totalClicks);
                    _clickAccum.AddOrUpdate(e.Target, 1, (_, c) => c + 1);
                    break;

                case "rage_click":
                    Interlocked.Increment(ref _rageClickCount);
                    _clickAccum.AddOrUpdate(e.Target, e.Count ?? 3, (_, c) => c + (e.Count ?? 3));
                    break;

                case "dwell":
                    _dwellAccum.AddOrUpdate(e.Target, e.DurationMs ?? 0, (_, d) => d + (e.DurationMs ?? 0));
                    break;

                case "search":
                    lock (_searchLock)
                    {
                        _recentSearches.Enqueue(e.Detail ?? e.Target);
                        while (_recentSearches.Count > 50) _recentSearches.Dequeue();
                    }
                    break;
            }
        }
    }

    /// <summary>Record performance metrics from a completed scan pass.</summary>
    public void RecordPassMetrics(int pass, double durationMs, int itemsProcessed, int errors)
    {
        var ms = (int)durationMs;
        var rate = durationMs > 0 ? (int)(itemsProcessed / (durationMs / 1000.0)) : 0;

        switch (pass)
        {
            case 1:
                _lastPass1Ms = ms;
                _lastFilesPerSec = rate;
                _lastTotalFiles = itemsProcessed;
                break;
            case 2:
                _lastPass2Ms = ms;
                _lastHashesPerSec = rate;
                break;
            case 3:
                _lastPass3Ms = ms;
                break;
        }

        _lastErrors = errors;
    }

    /// <summary>Trigger an immediate analysis cycle (e.g. after scan completes).</summary>
    public void RequestAnalysis() => _analysisRequested.Set();

    /// <summary>Get current insights.</summary>
    public List<AdaptiveInsight> GetInsights()
    {
        lock (_insightLock)
            return new List<AdaptiveInsight>(_insights);
    }

    /// <summary>Get current auto-tune state.</summary>
    public AutoTuneState GetTuneState() => _tuneState;

    /// <summary>Get the full telemetry summary (for the /api endpoint).</summary>
    public TelemetrySummary GetCurrentSummary() => BuildSummary();

    // ── Background loop ──

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Yield(); // don't block startup

        _log.LogInformation("AdaptiveIntelligence engine started — learning from user behavior");

        while (!stop.IsCancellationRequested)
        {
            try
            {
                // Wait for either a trigger or 5 minutes
                _analysisRequested.Wait(TimeSpan.FromMinutes(5), stop);
                _analysisRequested.Reset();

                // Only analyze if we have meaningful data
                if (_totalClicks < 3 && _lastTotalFiles == 0)
                {
                    continue;
                }

                await RunAnalysisCycleAsync(stop);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "AdaptiveIntelligence analysis error");
            }
        }
    }

    // ── Core analysis ──

    private async Task RunAnalysisCycleAsync(CancellationToken ct)
    {
        // Check if LLM is available
        if (!await _llm.IsAnyProviderAvailableAsync(ct))
        {
            // Fall back to rule-based insights when no LLM is available
            GenerateRuleBasedInsights();
            return;
        }

        var summary = BuildSummary();

        // Build a prompt for the LLM
        var prompt = BuildAnalysisPrompt(summary);

        try
        {
            var request = new LLMRequest(
                Prompt: prompt,
                SystemPrompt: """
                    You are an internal AI engine for a file duplicate finder app.
                    Analyze the user behavior telemetry and performance metrics provided.
                    Return a JSON array of insights. Each insight has:
                    - category: "performance" | "ux" | "priority" | "warning"
                    - title: short title (max 60 chars)
                    - description: actionable description (max 200 chars)
                    - autoAction: null or one of: "increase_concurrency", "decrease_concurrency",
                      "increase_batch_size", "suggest_folder_reorder", "suggest_filter_preset",
                      "warn_high_error_rate", "suggest_skip_small_files"
                    - severity: "info" | "warning" | "critical"
                    Return at most 5 insights. Return [] if nothing notable.
                    ONLY output the JSON array, nothing else.
                    """,
                MaxTokens: 1024,
                Temperature: 0.2,
                JsonMode: true);

            // Use a short timeout for adaptive analysis — it's low-priority background work.
            // Don't burn 5 minutes waiting when rule-based fallback works fine.
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(60));

            var response = await _llm.GenerateAsync(request, LLMAction.Recommend, cts.Token);

            if (!string.IsNullOrWhiteSpace(response.Text) && !response.Text.StartsWith("Ollama error:"))
            {
                ParseAndApplyInsights(response.Text, summary);
                _log.LogInformation("AdaptiveIntelligence: analyzed telemetry, generated {Count} insights",
                    _insights.Count);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Our 60-second timeout fired, not the app shutdown — fall back gracefully
            _log.LogInformation("LLM analysis timed out after 60s, using rule-based insights (circuit breaker will engage if persistent)");
            GenerateRuleBasedInsights();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "LLM analysis failed, falling back to rule-based");
            GenerateRuleBasedInsights();
        }

        _tuneState.LastAnalysis = DateTimeOffset.UtcNow;
        _tuneState.AnalysisCount++;

        // Persist insights for history
        await PersistInsightsAsync();
    }

    private TelemetrySummary BuildSummary()
    {
        var summary = new TelemetrySummary
        {
            TotalClicks = _totalClicks,
            RageClicks = _rageClickCount,
            DwellTimeByArea = new Dictionary<string, double>(_dwellAccum),
            ClicksByArea = new Dictionary<string, int>(_clickAccum),
            Pass1DurationMs = _lastPass1Ms,
            Pass2DurationMs = _lastPass2Ms,
            Pass3DurationMs = _lastPass3Ms,
            FilesPerSecond = _lastFilesPerSec,
            HashesPerSecond = _lastHashesPerSec,
            TotalFiles = _lastTotalFiles,
            ErrorCount = _lastErrors
        };

        lock (_searchLock)
            summary.RecentSearches = new List<string>(_recentSearches);

        // Derived fields
        if (summary.ClicksByArea.Count > 0)
            summary.MostClickedArea = summary.ClicksByArea.MaxBy(kv => kv.Value).Key;

        if (summary.DwellTimeByArea.Count > 0)
            summary.LongestDwellArea = summary.DwellTimeByArea.MaxBy(kv => kv.Value).Key;

        if (_rageClickCount > 0)
        {
            // Find the area with the most rage clicks
            var rageCandidates = _clickAccum
                .Where(kv => kv.Value > 5)
                .OrderByDescending(kv => kv.Value);
            summary.UserFrustrationArea = rageCandidates.FirstOrDefault().Key;
        }

        return summary;
    }

    private string BuildAnalysisPrompt(TelemetrySummary s)
    {
        var json = JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true });
        return $"""
            Analyze this user behavior and performance telemetry from a file duplicate finder app:

            {json}

            Key observations to consider:
            - RageClicks > 0 means user is frustrated clicking repeatedly on something
            - High dwell time on a section means user spends a lot of time there (could mean it's useful OR confusing)
            - Pass durations show scan performance bottlenecks
            - FilesPerSecond and HashesPerSecond show throughput
            - ErrorCount > 0 suggests access or permission issues
            - UserFrustrationArea (if set) shows where user is most impatient
            - RecentSearches show what user commonly looks for

            Based on this data, what optimizations or UX improvements should the app make?
            Consider: concurrency tuning, batch sizes, scan priority reordering, UI hints,
            warning about high error rates, and suggesting filters based on search patterns.
            """;
    }

    private void ParseAndApplyInsights(string llmJson, TelemetrySummary summary)
    {
        try
        {
            // LLMs often wrap JSON in markdown code blocks — extract the actual JSON
            var json = ExtractJsonArray(llmJson);

            var newInsights = JsonSerializer.Deserialize<List<AdaptiveInsight>>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (newInsights == null || newInsights.Count == 0)
            {
                GenerateRuleBasedInsights();
                return;
            }

            foreach (var insight in newInsights)
            {
                insight.GeneratedAt = DateTimeOffset.UtcNow;

                // Apply auto-actions
                ApplyAutoAction(insight, summary);
            }

            lock (_insightLock)
            {
                _insights.Clear();
                _insights.AddRange(newInsights);
                _tuneState.ActiveInsights = newInsights.Select(i => i.Title).ToList();
            }
        }
        catch (JsonException ex)
        {
            _log.LogWarning(ex, "Failed to parse LLM insights JSON");
            GenerateRuleBasedInsights();
        }
    }

    /// <summary>
    /// Extract a JSON array from LLM output that may be wrapped in markdown code blocks,
    /// prefixed with explanatory text, or contain trailing commentary.
    /// </summary>
    private static string ExtractJsonArray(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "[]";

        var text = raw.Trim();

        // If it already starts with '[', it's likely pure JSON
        if (text.StartsWith('[')) return text;

        // Try to extract from markdown code block: ```json ... ``` or ``` ... ```
        var codeBlockStart = text.IndexOf("```", StringComparison.Ordinal);
        if (codeBlockStart >= 0)
        {
            var afterFence = codeBlockStart + 3;
            // Skip optional language tag (e.g., "json")
            var lineEnd = text.IndexOf('\n', afterFence);
            if (lineEnd > afterFence) afterFence = lineEnd + 1;

            var codeBlockEnd = text.IndexOf("```", afterFence, StringComparison.Ordinal);
            if (codeBlockEnd > afterFence)
            {
                var inner = text[afterFence..codeBlockEnd].Trim();
                if (inner.StartsWith('[')) return inner;
            }
        }

        // Try to find the first '[' ... last ']' span
        var firstBracket = text.IndexOf('[');
        var lastBracket = text.LastIndexOf(']');
        if (firstBracket >= 0 && lastBracket > firstBracket)
            return text[firstBracket..(lastBracket + 1)];

        // Give up — return as-is, let JsonSerializer throw
        return text;
    }

    private void ApplyAutoAction(AdaptiveInsight insight, TelemetrySummary summary)
    {
        switch (insight.AutoAction)
        {
            case "increase_concurrency":
                _tuneState.RecommendedConcurrency = Math.Min(
                    _tuneState.RecommendedConcurrency + 2, 16);
                _log.LogInformation("Auto-tune: increasing recommended concurrency to {C}",
                    _tuneState.RecommendedConcurrency);
                break;

            case "decrease_concurrency":
                _tuneState.RecommendedConcurrency = Math.Max(
                    _tuneState.RecommendedConcurrency - 1, 1);
                _log.LogInformation("Auto-tune: decreasing recommended concurrency to {C}",
                    _tuneState.RecommendedConcurrency);
                break;

            case "increase_batch_size":
                _tuneState.RecommendedBatchSize = Math.Min(
                    _tuneState.RecommendedBatchSize + 500, 5000);
                _log.LogInformation("Auto-tune: increasing batch size to {B}",
                    _tuneState.RecommendedBatchSize);
                break;

            case "suggest_folder_reorder":
                // Derive priority folders from search patterns
                lock (_searchLock)
                {
                    var folderHints = _recentSearches
                        .Where(s => s.Contains('\\') || s.Contains('/'))
                        .Select(s => Path.GetDirectoryName(s))
                        .Where(d => d != null)
                        .GroupBy(d => d!)
                        .OrderByDescending(g => g.Count())
                        .Take(5)
                        .Select(g => g.Key)
                        .ToList();

                    if (folderHints.Count > 0)
                        _tuneState.PriorityFolders = folderHints;
                }
                break;
        }
    }

    /// <summary>
    /// Rule-based insights when LLM is unavailable.
    /// Still provides value without AI by applying heuristic analysis.
    /// </summary>
    private void GenerateRuleBasedInsights()
    {
        var newInsights = new List<AdaptiveInsight>();

        // High error rate
        if (_lastErrors > 0 && _lastTotalFiles > 0)
        {
            var errorRate = (double)_lastErrors / _lastTotalFiles;
            if (errorRate > 0.05)
            {
                newInsights.Add(new AdaptiveInsight
                {
                    Category = "warning",
                    Title = "High scan error rate",
                    Description = $"{errorRate:P1} of files had errors. Check folder permissions or exclude inaccessible drives.",
                    AutoAction = "warn_high_error_rate",
                    Severity = errorRate > 0.2 ? "critical" : "warning",
                    GeneratedAt = DateTimeOffset.UtcNow
                });
            }
        }

        // Slow hashing
        if (_lastHashesPerSec > 0 && _lastHashesPerSec < 50)
        {
            newInsights.Add(new AdaptiveInsight
            {
                Category = "performance",
                Title = "Hashing throughput is low",
                Description = $"Only {_lastHashesPerSec} files/sec. Consider increasing CPU cap or enabling skip-small-files.",
                AutoAction = "increase_concurrency",
                Severity = "warning",
                GeneratedAt = DateTimeOffset.UtcNow
            });
            _tuneState.RecommendedConcurrency = Math.Min(
                _tuneState.RecommendedConcurrency + 2, 16);
        }

        // User frustration detection
        if (_rageClickCount >= 3)
        {
            var worstArea = _clickAccum
                .OrderByDescending(kv => kv.Value)
                .FirstOrDefault();

            newInsights.Add(new AdaptiveInsight
            {
                Category = "ux",
                Title = "User frustration detected",
                Description = $"Repeated rapid clicks on '{worstArea.Key}' — UI may be unresponsive or confusing there.",
                Severity = _rageClickCount >= 10 ? "critical" : "warning",
                GeneratedAt = DateTimeOffset.UtcNow
            });
        }

        // Pass 1 too slow (>30 seconds for enumeration)
        if (_lastPass1Ms > 30_000 && _lastTotalFiles > 0)
        {
            var fps = _lastTotalFiles / (_lastPass1Ms / 1000.0);
            newInsights.Add(new AdaptiveInsight
            {
                Category = "performance",
                Title = "Catalog phase is slow",
                Description = $"Enumerated {_lastTotalFiles} files at {fps:N0}/sec. Batch size auto-increased.",
                AutoAction = "increase_batch_size",
                Severity = "info",
                GeneratedAt = DateTimeOffset.UtcNow
            });
            _tuneState.RecommendedBatchSize = Math.Min(
                _tuneState.RecommendedBatchSize + 500, 5000);
        }

        // Frequently searched patterns → suggest presets
        List<string> searches;
        lock (_searchLock)
            searches = new List<string>(_recentSearches);

        if (searches.Count >= 5)
        {
            var topPattern = searches
                .GroupBy(s => s.ToLowerInvariant())
                .OrderByDescending(g => g.Count())
                .FirstOrDefault();

            if (topPattern != null && topPattern.Count() >= 3)
            {
                newInsights.Add(new AdaptiveInsight
                {
                    Category = "ux",
                    Title = "Frequent search pattern detected",
                    Description = $"You search for '{topPattern.Key}' often. Consider saving it as a smart folder.",
                    AutoAction = "suggest_filter_preset",
                    Severity = "info",
                    GeneratedAt = DateTimeOffset.UtcNow
                });
            }
        }

        lock (_insightLock)
        {
            _insights.Clear();
            _insights.AddRange(newInsights);
            _tuneState.ActiveInsights = newInsights.Select(i => i.Title).ToList();
        }

        _tuneState.LastAnalysis = DateTimeOffset.UtcNow;
        _tuneState.AnalysisCount++;
    }

    private async Task PersistInsightsAsync()
    {
        try
        {
            List<AdaptiveInsight> current;
            lock (_insightLock)
                current = new List<AdaptiveInsight>(_insights);

            foreach (var insight in current)
            {
                await _store.RecordAdaptiveInsight(
                    insight.Category, insight.Title, insight.Description,
                    insight.AutoAction, insight.Severity);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Failed to persist adaptive insights");
        }
    }
}
