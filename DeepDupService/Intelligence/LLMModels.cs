namespace DeepDupService.Intelligence;

// ---- Enums ----

public enum IntelligenceMode { LocalOnly, LocalPreferred, CloudPreferred, CloudOnly }
public enum IntelligenceTier { Lite, Standard, Pro }
public enum LLMAction { Explain, Query, Recommend, Embed, Preflight }

// ---- Request / Response ----

public record LLMRequest(
    string Prompt,
    string? SystemPrompt = null,
    int MaxTokens = 512,
    double Temperature = 0.3,
    bool JsonMode = false);

public record LLMResponse(
    string Text,
    int TokensIn,
    int TokensOut,
    double? Cost,
    string Provider,
    TimeSpan Elapsed,
    bool FromCache = false);

// ---- Capabilities ----

public record LLMCapabilities(
    string ModelName,
    int ContextLength,
    bool SupportsEmbeddings,
    bool SupportsJson,
    IntelligenceTier Tier);

// ---- Model Info ----

public record LLMModelInfo(
    string Name,
    string Source,
    string? Quantization,
    long? SizeBytes,
    int ContextLength,
    bool IsDefault,
    IntelligenceTier Tier);

// ---- FilterSpec for safe natural language query ----

public class FilterSpec
{
    public List<FilterCondition> Must { get; set; } = new();
    public List<SortSpec>? Sort { get; set; }
    public int Limit { get; set; } = 200;
}

public class SortSpec
{
    public string Field { get; set; } = "";
    public string Dir { get; set; } = "desc";
}

// ---- Intelligence response DTOs ----

public class DuplicateExplanation
{
    public string Explanation { get; set; } = "";
    public string? RecommendedKeepPath { get; set; }
    public string Reason { get; set; } = "";
    public string RiskLevel { get; set; } = "low";
}

public class CleanupRecommendation
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int FileCount { get; set; }
    public long SpaceReclaimable { get; set; }
    public string RiskLevel { get; set; } = "low";
}

public class DeletePreflight
{
    public string Summary { get; set; } = "";
    public long SpaceReclaimed { get; set; }
    public string RiskLevel { get; set; } = "low";
    public List<string> Warnings { get; set; } = new();
}
