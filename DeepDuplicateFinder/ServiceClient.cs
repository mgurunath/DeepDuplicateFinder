using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace DeepDuplicateFinder
{
    public sealed class ServiceClient : IDisposable
    {
        private readonly HttpClient _http;
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public event Action<string>? OnError;

        public ServiceClient(string baseUrl = "http://127.0.0.1:5178")
        {
            _http = new HttpClient
            {
                BaseAddress = new Uri(baseUrl),
                Timeout = TimeSpan.FromSeconds(60)
            };
        }

        // ---- Health ----

        public async Task<bool> IsHealthyAsync()
        {
            try { return (await _http.GetAsync("/api/health")).IsSuccessStatusCode; }
            catch (Exception ex) { OnError?.Invoke($"Health check: {ex.Message}"); return false; }
        }

        // ---- Progress / Stats ----

        public async Task<ProgressDto?> GetProgressAsync()
        {
            try { return await _http.GetFromJsonAsync<ProgressDto>("/api/progress", JsonOpts); }
            catch { return null; }
        }

        public async Task<StatsDto?> GetStatsAsync()
        {
            try { return await _http.GetFromJsonAsync<StatsDto>("/api/stats", JsonOpts); }
            catch (Exception ex) { OnError?.Invoke($"Stats: {ex.Message}"); return null; }
        }

        public async Task<List<FileTypeStatDto>> GetFileTypeStatsAsync()
        {
            try { return await _http.GetFromJsonAsync<List<FileTypeStatDto>>("/api/stats/types", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        // ---- Duplicates ----

        public async Task<List<ExactDupeGroupDto>> GetExactDupesAsync(int minCount = 2)
        {
            try { return await _http.GetFromJsonAsync<List<ExactDupeGroupDto>>($"/api/dupes/exact?minCount={minCount}", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<List<SubsetMatchDto>> GetSubsetMatchesAsync(int minBlocks = 2)
        {
            try { return await _http.GetFromJsonAsync<List<SubsetMatchDto>>($"/api/dupes/contains?minBlocks={minBlocks}", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<BulkDeleteResultDto?> DeleteDuplicatesAsync(string? sha256, string? keepPath, List<string> deletePaths)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/dupes/delete-selected",
                    new { sha256, keepPath, deletePaths }, JsonOpts);
                return await resp.Content.ReadFromJsonAsync<BulkDeleteResultDto>(JsonOpts);
            }
            catch (Exception ex) { OnError?.Invoke($"Delete duplicates: {ex.Message}"); return null; }
        }

        // ---- Search ----

        public async Task<List<SearchResultDto>> SearchAsync(string query)
        {
            try { return await _http.GetFromJsonAsync<List<SearchResultDto>>($"/api/search?q={Uri.EscapeDataString(query)}", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        // ---- Scan Control ----

        public async Task<bool> StartScanAsync(bool deepScan = true, bool skipSmall = false)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/scan/start",
                    new { deepScan, skipSmallFiles = skipSmall }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch (Exception ex) { OnError?.Invoke($"Start scan: {ex.Message}"); return false; }
        }

        public async Task<bool> StopScanAsync()
        {
            try { return (await _http.PostAsync("/api/scan/stop", null)).IsSuccessStatusCode; }
            catch { return false; }
        }

        public async Task<List<ScanRunDto>> GetScanHistoryAsync(int limit = 20)
        {
            try { return await _http.GetFromJsonAsync<List<ScanRunDto>>($"/api/scan/history?limit={limit}", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        /// <summary>Prune stale DB entries for files that no longer exist on disk.</summary>
        public async Task<int> PruneStaleEntriesAsync()
        {
            try
            {
                var resp = await _http.PostAsync("/api/scan/prune", null);
                if (resp.IsSuccessStatusCode)
                {
                    var result = await resp.Content.ReadFromJsonAsync<PruneResult>(JsonOpts);
                    return result?.Pruned ?? 0;
                }
                return 0;
            }
            catch { return 0; }
        }

        // ---- Folders ----

        public async Task<List<string>> GetFoldersAsync()
        {
            try { return await _http.GetFromJsonAsync<List<string>>("/api/folders", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<bool> AddFolderAsync(string path)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/folders/add", new { path }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch (Exception ex) { OnError?.Invoke($"Add folder: {ex.Message}"); return false; }
        }

        public async Task<bool> RemoveFolderAsync(string path)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/folders/remove", new { path }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch (Exception ex) { OnError?.Invoke($"Remove folder: {ex.Message}"); return false; }
        }

        // ---- Settings ----

        public async Task<SettingsDto?> GetSettingsAsync()
        {
            try { return await _http.GetFromJsonAsync<SettingsDto>("/api/settings", JsonOpts); }
            catch { return null; }
        }

        public async Task<bool> UpdateCpuCapAsync(int maxPercent)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/settings/cpu", new { maxPercent }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<bool> SetDeleteModeAsync(string mode)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/settings/delete-mode", new { mode }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        // ---- Courtesy Mode ----

        public async Task<CourtesyStatusDto?> GetCourtesyStatusAsync()
        {
            try { return await _http.GetFromJsonAsync<CourtesyStatusDto>("/api/settings/courtesy", JsonOpts); }
            catch { return null; }
        }

        public async Task<bool> SetCourtesyModeAsync(bool enabled, int? idleThreshold = null, bool? detectFullscreen = null)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/settings/courtesy",
                    new { enabled, idleThresholdSeconds = idleThreshold, detectFullscreen }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        // ---- Hidden Files ----

        public async Task<bool> SetHiddenFilesPolicyAsync(bool include)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/settings/hidden-files", new { include }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        // ---- Near-Duplicate Groups ----

        public async Task<List<NearDupeGroupDto>> GetNearDuplicatesAsync()
        {
            try { return await _http.GetFromJsonAsync<List<NearDupeGroupDto>>("/api/dupes/near", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<List<FolderDupeGroupDto>> GetFolderDuplicatesAsync()
        {
            try { return await _http.GetFromJsonAsync<List<FolderDupeGroupDto>>("/api/dupes/folders", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        // ---- File Actions ----

        public async Task<DeleteResultDto?> DeleteFileAsync(string path)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/files/delete", new { path }, JsonOpts);
                return await resp.Content.ReadFromJsonAsync<DeleteResultDto>(JsonOpts);
            }
            catch (Exception ex) { OnError?.Invoke($"Delete: {ex.Message}"); return null; }
        }

        // ---- Intelligence ----

        public async Task<IntelligenceStatusDto?> GetIntelligenceStatusAsync()
        {
            try { return await _http.GetFromJsonAsync<IntelligenceStatusDto>("/api/intelligence/status", JsonOpts); }
            catch { return null; }
        }

        public async Task<bool> SetIntelligenceModeAsync(string mode)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/intelligence/mode", new { mode }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<List<LLMModelDto>> GetModelsAsync()
        {
            try { return await _http.GetFromJsonAsync<List<LLMModelDto>>("/api/intelligence/models", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<bool> SetDefaultModelAsync(string modelName)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/intelligence/model", new { name = modelName }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<DuplicateExplanationDto?> ExplainDuplicatesAsync(string sha256)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/intelligence/explain-duplicates", new { sha256 }, JsonOpts);
                if (!resp.IsSuccessStatusCode) return null;
                return await resp.Content.ReadFromJsonAsync<DuplicateExplanationDto>(JsonOpts);
            }
            catch (Exception ex) { OnError?.Invoke($"Explain: {ex.Message}"); return null; }
        }

        public async Task<NLQueryResultDto?> QueryFilesAsync(string query)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/intelligence/query", new { query }, JsonOpts);
                if (!resp.IsSuccessStatusCode) return null;
                return await resp.Content.ReadFromJsonAsync<NLQueryResultDto>(JsonOpts);
            }
            catch (Exception ex) { OnError?.Invoke($"Query: {ex.Message}"); return null; }
        }

        public async Task<List<CleanupRecommendationDto>> GetRecommendationsAsync()
        {
            try { return await _http.GetFromJsonAsync<List<CleanupRecommendationDto>>("/api/intelligence/recommendations", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<DeletePreflightDto?> GetDeletePreflightAsync(List<string> paths)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/intelligence/delete-preflight", new { paths }, JsonOpts);
                return await resp.Content.ReadFromJsonAsync<DeletePreflightDto>(JsonOpts);
            }
            catch { return null; }
        }

        // ---- Privacy & Profiles ----

        public async Task<PrivacyStatusDto?> GetPrivacyStatusAsync()
        {
            try { return await _http.GetFromJsonAsync<PrivacyStatusDto>("/api/privacy/status", JsonOpts); }
            catch { return null; }
        }

        public async Task<bool> LockPrivacyAsync()
        {
            try { return (await _http.PostAsync("/api/privacy/lock", null)).IsSuccessStatusCode; }
            catch { return false; }
        }

        public async Task<bool> UnlockPrivacyAsync(string pin)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/privacy/unlock", new { pin }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<bool> SetPrivacyPinAsync(string pin)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/privacy/set-pin", new { pin }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<bool> UpdatePrivacySettingsAsync(bool? stealthMode = null, int? autoLockMinutes = null)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/privacy/settings",
                    new { stealthMode, autoLockMinutes }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<List<ProfileDto>> GetProfilesAsync()
        {
            try { return await _http.GetFromJsonAsync<List<ProfileDto>>("/api/profiles", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<bool> SwitchProfileAsync(string profileId)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/profiles/switch", new { profileId }, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        // ---- Gamification ----

        public async Task<GamificationProfileDto?> GetGamificationProfileAsync()
        {
            try { return await _http.GetFromJsonAsync<GamificationProfileDto>("/api/gamification/profile", JsonOpts); }
            catch { return null; }
        }

        public async Task<List<GamificationAchievementDto>> GetAchievementsAsync()
        {
            try { return await _http.GetFromJsonAsync<List<GamificationAchievementDto>>("/api/gamification/achievements", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<List<GamificationMissionDto>> GetMissionsAsync()
        {
            try { return await _http.GetFromJsonAsync<List<GamificationMissionDto>>("/api/gamification/missions", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<List<GamificationFeedDto>> GetGamificationFeedAsync()
        {
            try { return await _http.GetFromJsonAsync<List<GamificationFeedDto>>("/api/gamification/feed", JsonOpts) ?? new(); }
            catch { return new(); }
        }

        public async Task<GamificationEventResultDto?> SendGamificationEventAsync(string action, string? reason = null, int? count = null, long? bytes = null)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/gamification/event",
                    new { action, reason, count, bytes }, JsonOpts);
                return await resp.Content.ReadFromJsonAsync<GamificationEventResultDto>(JsonOpts);
            }
            catch { return null; }
        }

        // ---- Adaptive Intelligence / Telemetry ----

        /// <summary>Send a batch of UX telemetry events to the adaptive engine.</summary>
        public async Task<bool> SendTelemetryAsync(List<TelemetryEventDto> events)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync("/api/telemetry", events, JsonOpts);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        /// <summary>Get system diagnostics/performance metrics.</summary>
        public async Task<DiagnosticsDto?> GetDiagnosticsAsync()
        {
            try { return await _http.GetFromJsonAsync<DiagnosticsDto>("/api/diagnostics", JsonOpts); }
            catch { return null; }
        }

        /// <summary>Get video overlap detection results.</summary>
        public async Task<VideoOverlapResponseDto?> GetVideoOverlapsAsync()
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(120));
                return await _http.GetFromJsonAsync<VideoOverlapResponseDto>("/api/dupes/video-overlaps", JsonOpts, cts.Token);
            }
            catch { return null; }
        }

        /// <summary>Get deep AI intelligence insights.</summary>
        public async Task<List<DeepInsightDto>> GetDeepInsightsAsync()
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(120));
                return await _http.GetFromJsonAsync<List<DeepInsightDto>>("/api/intelligence/deep-insights", JsonOpts, cts.Token) ?? new();
            }
            catch { return new(); }
        }

        /// <summary>Get AI-generated adaptive insights.</summary>
        public async Task<List<AdaptiveInsightDto>> GetAdaptiveInsightsAsync()
        {
            try
            {
                return await _http.GetFromJsonAsync<List<AdaptiveInsightDto>>("/api/adaptive/insights", JsonOpts)
                       ?? new();
            }
            catch { return new(); }
        }

        /// <summary>Get current auto-tune state.</summary>
        public async Task<AutoTuneStateDto?> GetAutoTuneStateAsync()
        {
            try
            {
                return await _http.GetFromJsonAsync<AutoTuneStateDto>("/api/adaptive/tune-state", JsonOpts);
            }
            catch { return null; }
        }

        /// <summary>Get current telemetry summary.</summary>
        public async Task<TelemetrySummaryDto?> GetTelemetrySummaryAsync()
        {
            try
            {
                return await _http.GetFromJsonAsync<TelemetrySummaryDto>("/api/adaptive/summary", JsonOpts);
            }
            catch { return null; }
        }

        /// <summary>Trigger immediate adaptive analysis.</summary>
        public async Task<bool> TriggerAdaptiveAnalysisAsync()
        {
            try
            {
                var resp = await _http.PostAsync("/api/adaptive/analyze", null);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public void Dispose() => _http.Dispose();
    }

    // ============================================================
    // DTOs
    // ============================================================

    public class ProgressDto
    {
        public bool IsRunning { get; set; }
        public string? Phase { get; set; }
        public string? CurrentPhase { get; set; }
        public long FilesScanned { get; set; }
        public long FilesUpserted { get; set; }
        public long FilesHashed { get; set; }
        public long DirectoriesVisited { get; set; }
        public long Errors { get; set; }
        public int CpuPercent { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
        public CourtesyStatusDto? Courtesy { get; set; }
        public string? SchedulerState { get; set; }
    }

    public class CourtesyStatusDto
    {
        public bool CourtesyEnabled { get; set; }
        public string State { get; set; } = "";
        public int EffectiveCpuCap { get; set; }
        public int ConfiguredCpuCap { get; set; }
        public int UserIdleSeconds { get; set; }
        public int IdleThreshold { get; set; }
        public bool IsUserIdle { get; set; }
        public bool FullscreenDetected { get; set; }
    }

    public class NearDupeGroupDto
    {
        public long Id { get; set; }
        public string ContentType { get; set; } = "";
        public List<NearDupeMemberDto> Members { get; set; } = new();
    }

    public class NearDupeMemberDto
    {
        public string Path { get; set; } = "";
        public double Similarity { get; set; }
    }

    public class StatsDto
    {
        public long TotalFiles { get; set; }
        public long TotalDirectories { get; set; }
        public long ExactDuplicateGroups { get; set; }
        public long TotalSizeBytes { get; set; }
        public long IndexRunsCompleted { get; set; }
    }

    public class ExactDupeGroupDto
    {
        public string Sha256 { get; set; } = "";
        public int Count { get; set; }
        public List<string> Paths { get; set; } = new();
        public long SizeBytes { get; set; }
        public string Ext { get; set; } = "";
        public long WastedBytes { get; set; }
    }

    public class FolderDupeGroupDto
    {
        public string Fingerprint { get; set; } = "";
        public int FolderCount { get; set; }
        public long TotalSize { get; set; }
        public List<FolderDupeMemberDto> Folders { get; set; } = new();
    }

    public class FolderDupeMemberDto
    {
        public string Folder { get; set; } = "";
        public int FileCount { get; set; }
        public long TotalSize { get; set; }
    }

    public class SubsetMatchDto
    {
        public string FileA { get; set; } = "";
        public string FileB { get; set; } = "";
        public int StartBlockA { get; set; }
        public int StartBlockB { get; set; }
        public int MatchBlocks { get; set; }
    }

    public class FileTypeStatDto
    {
        public string Ext { get; set; } = "";
        public long Total { get; set; }
        public long Duplicates { get; set; }
        public long TotalSize { get; set; }
    }

    public class SearchResultDto
    {
        public long Id { get; set; }
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Ext { get; set; }
        public long? SizeBytes { get; set; }
        public string? ContentMatch { get; set; }
    }

    public class SettingsDto
    {
        public int CpuMaxPercent { get; set; }
        public List<string> Roots { get; set; } = new();
        public List<string> SkipExtensions { get; set; } = new();
        public string IntelligenceMode { get; set; } = "LocalPreferred";
        public string DeleteMode { get; set; } = "recycle";
        public bool CourtesyMode { get; set; } = true;
        public bool IncludeHiddenFiles { get; set; }
        public CourtesyStatusDto? Courtesy { get; set; }
    }

    public class PruneResult
    {
        public int Pruned { get; set; }
        public string? Message { get; set; }
    }

    public class ScanRunDto
    {
        public long Id { get; set; }
        public string? StartedAt { get; set; }
        public string? CompletedAt { get; set; }
        public long FilesScanned { get; set; }
        public long FilesHashed { get; set; }
        public long Errors { get; set; }
    }

    public class DeleteResultDto
    {
        public bool Deleted { get; set; }
        public string? Error { get; set; }
        public string? Path { get; set; }
    }

    public class BulkDeleteResultDto
    {
        public List<string> Deleted { get; set; } = new();
        public List<BulkDeleteFailure> Failed { get; set; } = new();
    }

    public class BulkDeleteFailure
    {
        public string Path { get; set; } = "";
        public string Error { get; set; } = "";
    }

    public class IntelligenceStatusDto
    {
        public string Mode { get; set; } = "";
        public string Tier { get; set; } = "";
        public bool LocalAvailable { get; set; }
        public string? ActiveModel { get; set; }
        public string? ActiveModelTier { get; set; }
        public List<LLMModelDto> Models { get; set; } = new();
        public UsageSummaryDto? MonthlyUsage { get; set; }
    }

    public class LLMModelDto
    {
        public string Name { get; set; } = "";
        public string Source { get; set; } = "";
        public string? Quantization { get; set; }
        public int ContextLength { get; set; }
        public long? SizeBytes { get; set; }
        public bool IsDefault { get; set; }
        public string? Tier { get; set; }
    }

    public class UsageSummaryDto
    {
        public int Days { get; set; }
        public long TotalCalls { get; set; }
        public long TotalTokensIn { get; set; }
        public long TotalTokensOut { get; set; }
        public double TotalCost { get; set; }
    }

    public class DuplicateExplanationDto
    {
        public string Explanation { get; set; } = "";
        public string? RecommendedKeepPath { get; set; }
        public string Reason { get; set; } = "";
        public string RiskLevel { get; set; } = "low";
    }

    public class NLQueryResultDto
    {
        public string Answer { get; set; } = "";
        public List<SearchResultDto> Files { get; set; } = new();
        public long TotalSize { get; set; }
    }

    public class CleanupRecommendationDto
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public int FileCount { get; set; }
        public long SpaceReclaimable { get; set; }
        public string RiskLevel { get; set; } = "low";
    }

    public class DeletePreflightDto
    {
        public string Summary { get; set; } = "";
        public long SpaceReclaimed { get; set; }
        public string RiskLevel { get; set; } = "low";
        public List<string> Warnings { get; set; } = new();
    }

    // ============================================================
    // Privacy & Profile DTOs
    // ============================================================

    public class PrivacyStatusDto
    {
        public bool IsLocked { get; set; }
        public bool StealthMode { get; set; }
        public int AutoLockMinutes { get; set; }
    }

    public class ProfileDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsPreset { get; set; }
        public bool IsActive { get; set; }
        public string FaceLabelMode { get; set; } = "";
        public string ThemeMode { get; set; } = "";
        public string DuplicateStrictness { get; set; } = "";
    }

    // ============================================================
    // Gamification DTOs
    // ============================================================

    public class GamificationProfileDto
    {
        public int TotalXp { get; set; }
        public int Level { get; set; }
        public string Title { get; set; } = "Explorer";
        public int CurrentStreak { get; set; }
        public int LongestStreak { get; set; }
        public int ScansCompleted { get; set; }
        public int DupesCleaned { get; set; }
        public long SpaceReclaimed { get; set; }
        public int AiQueries { get; set; }
        public int NextLevelXp { get; set; }
        public int LevelProgressPct { get; set; }
    }

    public class GamificationAchievementDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Icon { get; set; } = "";
        public int XpReward { get; set; }
        public string Category { get; set; } = "";
        public bool Unlocked { get; set; }
        public string? UnlockedUtc { get; set; }
        public int Progress { get; set; }
        public int Target { get; set; }
        public int ProgressPct { get; set; }
    }

    public class GamificationMissionDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int XpReward { get; set; }
        public string Type { get; set; } = "";
        public int TargetCount { get; set; }
        public int CurrentCount { get; set; }
        public bool Completed { get; set; }
        public string? ExpiresUtc { get; set; }
        public int ProgressPct { get; set; }
    }

    public class GamificationFeedDto
    {
        public int Xp { get; set; }
        public string Action { get; set; } = "";
        public string? Reason { get; set; }
        public string Timestamp { get; set; } = "";
    }

    public class GamificationEventResultDto
    {
        public int XpEarned { get; set; }
        public int TotalXp { get; set; }
        public bool LeveledUp { get; set; }
        public int Level { get; set; }
        public string Title { get; set; } = "";
        public List<GamificationRewardDto> Rewards { get; set; } = new();
    }

    public class GamificationRewardDto
    {
        public string Type { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Icon { get; set; }
        public int Xp { get; set; }
    }

    // ---- Diagnostics DTO ----

    public class DiagnosticsDto
    {
        public double ServiceUptime { get; set; }
        public int ProcessorCount { get; set; }
        public long WorkingSetBytes { get; set; }
        public long GcMemoryBytes { get; set; }
        public long TotalAvailableMemoryBytes { get; set; }
        public int ThreadPoolWorkers { get; set; }
        public int ThreadPoolIo { get; set; }
        public long DbSizeBytes { get; set; }
        public long TotalDataProcessedBytes { get; set; }
        public double PeakFilesPerSec { get; set; }
        public double PeakBytesPerSec { get; set; }
        public int CpuPercent { get; set; }
    }

    // ---- Deep Insight DTOs ----

    public class DeepInsightDto
    {
        public string Category { get; set; } = "";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Impact { get; set; } = "";
        public string Severity { get; set; } = "info";
        public string? ActionLabel { get; set; }
        public string? ActionType { get; set; }
        public string? ActionParam { get; set; }
        public List<InsightDataPointDto>? DataPoints { get; set; }
    }

    public class InsightDataPointDto
    {
        public string Label { get; set; } = "";
        public string Value { get; set; } = "";
    }

    // ---- Video Overlap DTOs ----

    public class VideoOverlapResponseDto
    {
        public string Status { get; set; } = "";
        public string Message { get; set; } = "";
        public long Fingerprinted { get; set; }
        public List<VideoOverlapDto>? Overlaps { get; set; }
    }

    public class VideoOverlapDto
    {
        public string PathA { get; set; } = "";
        public string PathB { get; set; } = "";
        public double OverlapPct { get; set; }
        public int MatchingFrames { get; set; }
        public int FramesA { get; set; }
        public int FramesB { get; set; }
        public string DurationEstA { get; set; } = "";
        public string DurationEstB { get; set; } = "";
    }

    // ---- Adaptive Intelligence DTOs ----

    public class TelemetryEventDto
    {
        public string Kind { get; set; } = "";        // click | dwell | rage_click | scroll | view_switch | search | scan_wait | perf
        public string Target { get; set; } = "";       // UI element or area
        public double? DurationMs { get; set; }
        public int? Count { get; set; }
        public string? Detail { get; set; }
        public DateTimeOffset? Timestamp { get; set; }
    }

    public class AdaptiveInsightDto
    {
        public string Category { get; set; } = "";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string? AutoAction { get; set; }
        public string Severity { get; set; } = "info";
        public DateTimeOffset GeneratedAt { get; set; }
    }

    public class AutoTuneStateDto
    {
        public int RecommendedConcurrency { get; set; }
        public int RecommendedBatchSize { get; set; }
        public List<string> PriorityFolders { get; set; } = new();
        public List<string> ActiveInsights { get; set; } = new();
        public DateTimeOffset LastAnalysis { get; set; }
        public int AnalysisCount { get; set; }
    }

    public class TelemetrySummaryDto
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
}
