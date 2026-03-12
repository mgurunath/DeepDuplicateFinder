using DeepDupService.Intelligence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SQLitePCL;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

Batteries_V2.Init();

var builder = WebApplication.CreateBuilder(args);

// ---- Core services ----
builder.Services.Configure<ServiceConfig>(builder.Configuration.GetSection("DeepDup"));
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<Hashing>();
builder.Services.AddSingleton<SystemSignals>();
builder.Services.AddSingleton<CpuGovernor>();
builder.Services.AddHostedService<IndexWorker>();
builder.Host.UseWindowsService();
builder.Services.AddCors();

// ---- JDS Core services ----
var configDir = Path.Combine(AppContext.BaseDirectory, "jds_config");
Directory.CreateDirectory(configDir);
builder.Services.AddSingleton(_ => new Jds.Core.PrivacyManager(configDir));
builder.Services.AddSingleton(_ => new Jds.Core.CloudManager(configDir));
builder.Services.AddSingleton(_ => new Jds.Core.AutomationManager(configDir));
builder.Services.AddSingleton(_ => new Jds.Core.UserProfileManager(configDir));
builder.Services.AddSingleton(_ => new Jds.Core.StorageManager(configDir));
builder.Services.AddSingleton<Jds.Core.ContentAnalyzer>();
builder.Services.AddSingleton<Jds.Core.NearDuplicateDetector>();
builder.Services.AddSingleton<Jds.Core.TieredIndexConfig>();

// ---- Intelligence layer ----
var ollamaUrl = builder.Configuration.GetValue<string>("Intelligence:OllamaUrl") ?? "http://localhost:11434";
builder.Services.AddSingleton(new OllamaProvider(ollamaUrl));
builder.Services.AddSingleton<CloudLLMProvider>();
builder.Services.AddSingleton<LLMRouter>();
builder.Services.AddHostedService<LLMHealthMonitor>();
builder.Services.AddSingleton<AdaptiveIntelligence>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AdaptiveIntelligence>());

var app = builder.Build();

app.UseCors(policy => policy
    .AllowAnyOrigin()
    .AllowAnyMethod()
    .AllowAnyHeader());

// DS-API-009: API version header for contract stability
app.Use(async (context, next) =>
{
    context.Response.Headers["X-API-Version"] = "1.0";
    context.Response.Headers["X-Service"] = "DeepSearch";
    await next();
});

var store = app.Services.GetRequiredService<Store>();
var sig = app.Services.GetRequiredService<SystemSignals>();
var cpuGov = app.Services.GetRequiredService<CpuGovernor>();
var indexWorker = app.Services.GetServices<IHostedService>().OfType<IndexWorker>().FirstOrDefault();
var router = app.Services.GetRequiredService<LLMRouter>();
var healthMon = app.Services.GetServices<IHostedService>().OfType<LLMHealthMonitor>().FirstOrDefault();
var adaptiveAI = app.Services.GetRequiredService<AdaptiveIntelligence>();

await store.Init();

// Utility: human-readable byte sizes
static string FormatBytes(long bytes)
{
    if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
    if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
    if (bytes >= 1_024) return $"{bytes / 1_024.0:F1} KB";
    return $"{bytes} B";
}

// Utility: shorten a long folder path for display
static string ShortenPath(string path, int maxLen)
{
    if (string.IsNullOrEmpty(path) || path.Length <= maxLen) return path;
    var parts = path.Split('\\');
    if (parts.Length <= 2) return path;
    // Keep drive + last 2 segments: C:\...\parent\folder
    return parts[0] + @"\...\" + string.Join('\\', parts.Skip(parts.Length - 2));
}

// Utility: extract parent folder from a full file path
static string GetParentFolder(string filePath)
{
    if (string.IsNullOrEmpty(filePath)) return "";
    var dir = Path.GetDirectoryName(filePath);
    return string.IsNullOrEmpty(dir) ? "" : dir;
}

// Seed roots from config on first run
var cfg = app.Services.GetRequiredService<IOptions<ServiceConfig>>().Value;
await store.SeedRootsIfEmpty(cfg.Roots.Select(r => r.Path).ToList());

// ============================================================
// HEALTH
// ============================================================

app.MapGet("/api/health", () => Results.Ok(new { ok = true, version = "2.0.0" }));

var _serviceStartedAt = DateTimeOffset.UtcNow;

app.MapGet("/api/diagnostics", async () =>
{
    var proc = System.Diagnostics.Process.GetCurrentProcess();
    var gcInfo = GC.GetGCMemoryInfo();
    ThreadPool.GetAvailableThreads(out var workerAvail, out var ioAvail);
    ThreadPool.GetMaxThreads(out var workerMax, out var ioMax);
    var activeWorkers = workerMax - workerAvail;
    var activeIo = ioMax - ioAvail;

    // DB file size
    long dbSizeBytes = 0;
    try
    {
        var dbPath = Path.Combine(AppContext.BaseDirectory, "jds_config", "deepdup.db");
        if (File.Exists(dbPath)) dbSizeBytes = new FileInfo(dbPath).Length;
    }
    catch { }

    // Total data processed
    long totalSizeBytes = 0;
    try { totalSizeBytes = await store.GetTotalSizeBytes(); }
    catch { }

    // Throughput: compute from last completed scan
    double filesPerSec = 0;
    double bytesPerSec = 0;
    if (sig.StartedAt.HasValue)
    {
        var endTime = sig.CompletedAt?.UtcDateTime ?? DateTime.UtcNow;
        var elapsed = (endTime - sig.StartedAt.Value.UtcDateTime).TotalSeconds;
        if (elapsed > 0)
        {
            filesPerSec = sig.FilesHashed / elapsed;
            bytesPerSec = totalSizeBytes / elapsed;
        }
    }

    return Results.Ok(new
    {
        serviceUptime = (DateTimeOffset.UtcNow - _serviceStartedAt).TotalSeconds,
        processorCount = Environment.ProcessorCount,
        workingSetBytes = proc.WorkingSet64,
        gcMemoryBytes = GC.GetTotalMemory(false),
        totalAvailableMemoryBytes = gcInfo.TotalAvailableMemoryBytes,
        threadPoolWorkers = activeWorkers,
        threadPoolIo = activeIo,
        dbSizeBytes,
        totalDataProcessedBytes = totalSizeBytes,
        peakFilesPerSec = filesPerSec,
        peakBytesPerSec = bytesPerSec,
        cpuPercent = CpuGovernor.GetCpuPercent()
    });
});

// ============================================================
// PROGRESS (matches ProgressDto in WinUI client)
// ============================================================

app.MapGet("/api/progress", () =>
{
    var cfgObj = app.Services.GetRequiredService<IOptions<ServiceConfig>>().Value;
    var savedCpuStr = store.GetSetting("cpuMaxPercent").GetAwaiter().GetResult();
    var configuredCpu = savedCpuStr != null ? int.Parse(savedCpuStr) : cfgObj.CpuMaxPercent;
    var courtesy = cpuGov.GetStatus(configuredCpu);

    return Results.Ok(new
    {
        isRunning = sig.IsRunning,
        phase = sig.Phase,
        currentPhase = sig.Phase,
        filesScanned = sig.FilesScanned,
        filesUpserted = sig.FilesUpserted,
        filesHashed = sig.FilesHashed,
        directoriesVisited = sig.DirectoriesVisited,
        errors = sig.Errors,
        cpuPercent = CpuGovernor.GetCpuPercent(),
        startedAt = sig.StartedAt,
        completedAt = sig.CompletedAt,
        schedulerState = indexWorker?.CurrentSchedulerState.ToString() ?? "Idle",
        // Courtesy Mode info
        courtesy = new
        {
            courtesy.CourtesyEnabled,
            courtesy.State,
            courtesy.EffectiveCpuCap,
            courtesy.ConfiguredCpuCap,
            courtesy.UserIdleSeconds,
            courtesy.IdleThreshold,
            courtesy.IsUserIdle,
            courtesy.FullscreenDetected
        },
        diskPressure = store.GetDiskSpaceForDb()
    });
});

// ============================================================
// STATS
// ============================================================

app.MapGet("/api/stats", async () => Results.Ok(await store.Stats()));

app.MapGet("/api/stats/types", async () => Results.Ok(await store.GetFileTypeStats()));

// ============================================================
// DUPLICATES
// ============================================================
IEnumerable<object>? _dupesCache = null;
DateTime _dupesCacheTime = DateTime.MinValue;

app.MapGet("/api/dupes/exact", async (int? minCount) =>
{
    var mc = Math.Max(2, minCount ?? 2);
    if (_dupesCache != null && mc == 2 && (DateTime.UtcNow - _dupesCacheTime).TotalMinutes < 2)
        return Results.Ok(_dupesCache);

    var result = await store.QueryExactDuplicateGroups(mc);
    if (mc == 2) { _dupesCache = result; _dupesCacheTime = DateTime.UtcNow; }
    return Results.Ok(result);
});

app.MapGet("/api/dupes/exact/{sha256}", async (string sha256) =>
{
    var detail = await store.GetDuplicateGroupDetail(sha256);
    return detail != null ? Results.Ok(detail) : Results.NotFound();
});

app.MapGet("/api/dupes/contains", async (int? minBlocks) =>
    Results.Ok(await store.QuerySubsetContains(Math.Max(2, minBlocks ?? 2))));

// ---- Near-Duplicates ----
app.MapGet("/api/dupes/near", async () =>
    Results.Ok(await store.GetNearDuplicateGroups()));

// ---- Folder-Level Duplicates ----
List<object>? _folderDupeCache = null;
DateTime _folderDupeCacheTime = DateTime.MinValue;

app.MapGet("/api/dupes/folders", async () =>
{
    if (_folderDupeCache != null && (DateTime.UtcNow - _folderDupeCacheTime).TotalMinutes < 3)
        return Results.Ok(_folderDupeCache);
    var result = await store.QueryFolderDuplicates();
    _folderDupeCache = result;
    _folderDupeCacheTime = DateTime.UtcNow;
    return Results.Ok(result);
});

// ---- Video Overlap Detection ----

List<object>? _videoOverlapCache = null;
DateTime _videoOverlapCacheTime = DateTime.MinValue;

app.MapGet("/api/dupes/video-overlaps", async () =>
{
    // 5-minute cache
    if (_videoOverlapCache != null && (DateTime.UtcNow - _videoOverlapCacheTime).TotalMinutes < 5)
        return Results.Ok(_videoOverlapCache);

    var ffmpegOk = Jds.Core.VideoFingerprinter.IsAvailable();
    var fpCount = await store.GetVideoFingerprintCount();

    if (!ffmpegOk)
    {
        return Results.Ok(new
        {
            status = "ffmpeg_missing",
            message = "FFmpeg is not installed or not on PATH. Install FFmpeg to enable video overlap detection.",
            fingerprinted = 0,
            overlaps = Array.Empty<object>()
        });
    }

    if (fpCount == 0)
    {
        return Results.Ok(new
        {
            status = "no_data",
            message = "No video files have been fingerprinted yet. Run a deep scan to analyze video files.",
            fingerprinted = 0,
            overlaps = Array.Empty<object>()
        });
    }

    var allHashes = await store.GetAllVideoFrameHashes();

    var pairs = Jds.Core.VideoFingerprinter.FindOverlaps(allHashes, minOverlapPct: 0.30, hammingThreshold: 10);

    var result = pairs.Select(p => new
    {
        pathA = p.PathA,
        pathB = p.PathB,
        overlapPct = Math.Round(p.Overlap.OverlapPercentage * 100, 1),
        matchingFrames = p.Overlap.MatchingFrames,
        framesA = p.Overlap.FrameCountA,
        framesB = p.Overlap.FrameCountB,
        durationEstA = $"~{p.Overlap.FrameCountA * 4}s",
        durationEstB = $"~{p.Overlap.FrameCountB * 4}s"
    }).ToList<object>();

    var response = new
    {
        status = "ok",
        message = $"Analyzed {fpCount} fingerprinted videos, found {result.Count} overlap pair(s).",
        fingerprinted = fpCount,
        overlaps = result
    };

    _videoOverlapCache = new List<object> { response };
    _videoOverlapCacheTime = DateTime.UtcNow;

    return Results.Ok(response);
});

app.MapPost("/api/dupes/delete-selected", async (HttpContext ctx) =>
{
    DeleteSelectedRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<DeleteSelectedRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body?.DeletePaths == null || body.DeletePaths.Count == 0)
        return Results.BadRequest(new { error = "deletePaths required" });

    // Validate keepPath not in deletePaths
    if (body.KeepPath != null && body.DeletePaths.Contains(body.KeepPath))
        return Results.BadRequest(new { error = "keepPath cannot be in deletePaths" });

    var useRecycle = await store.GetSetting("deleteMode") != "permanent";
    var deleted = new List<string>();
    var failed = new List<object>();

    foreach (var dp in body.DeletePaths)
    {
        var (ok, err) = await store.DeleteFilePhysical(dp, useRecycle);
        if (ok) deleted.Add(dp);
        else
        {
            Console.Error.WriteLine($"[delete-selected] Failed to delete {dp}: {err}");
            failed.Add(new { path = dp, error = "Delete operation failed" });
        }
    }

    return Results.Ok(new { deleted, failed });
});

// ============================================================
// SEARCH
// ============================================================

app.MapGet("/api/search", async (string q) =>
{
    if (string.IsNullOrWhiteSpace(q))
        return Results.Ok(Array.Empty<object>());

    // 1. Power operators: parse inline operators (size:>10MB  ext:.pdf  type:video)
    var parsedFilters = PowerSearchParser.Parse(q, out var remainingText);
    if (parsedFilters.Count > 0)
    {
        var sortField = parsedFilters.Any(f => f.Field == "size") ? "size" : null;
        var results = await store.QueryByFilter(parsedFilters, sortField, "desc", 200);
        var resultList = results.ToList();

        // If there's remaining text, also search by name and merge
        if (!string.IsNullOrWhiteSpace(remainingText))
        {
            var nameResults = await store.SearchByName(remainingText);
            var seen = new HashSet<long>(resultList.Select(r => (long)((dynamic)r).id));
            foreach (var nr in nameResults)
            {
                var id = (long)((dynamic)nr).id;
                if (!seen.Contains(id))
                {
                    resultList.Add(nr);
                    seen.Add(id);
                }
            }
        }

        return Results.Ok(resultList.Take(200));
    }

    // 2. Natural language intent detection — converts "all video files more than 1 gb"
    //    into structured filters BEFORE falling through to dumb FTS5 text match
    var nlFilters = NaturalLanguageSearchParser.Parse(q);
    if (nlFilters.Count > 0)
    {
        var sortField = nlFilters.Any(f => f.Field == "size") ? "size" : null;
        var results = await store.QueryByFilter(nlFilters, sortField, "desc", 200);
        return Results.Ok(results);
    }

    // 3. Genuine text search — name/path LIKE + FTS5 content search
    return Results.Ok(await store.SearchByName(q));
});

// ============================================================
// SCAN CONTROL
// ============================================================

app.MapPost("/api/scan/start", async (HttpContext ctx) =>
{
    ScanOptions? options = null;
    try
    {
        if (ctx.Request.ContentLength > 0)
            options = await ctx.Request.ReadFromJsonAsync<ScanOptions>();
    }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }

    if (indexWorker != null)
    {
        indexWorker.RequestScan(options);
        return Results.Ok(new { started = true, message = "Scan initiated" });
    }
    return Results.Ok(new { started = false, message = "IndexWorker not available" });
});

app.MapPost("/api/scan/stop", () =>
{
    if (indexWorker != null)
    {
        indexWorker.RequestStop();
        return Results.Ok(new { stopped = true, message = "Scan stop requested" });
    }
    return Results.Ok(new { stopped = false, message = "IndexWorker not available" });
});

// POST /api/scan/prune — Remove stale entries (files that no longer exist on disk)
app.MapPost("/api/scan/prune", async () =>
{
    var pruned = await store.PruneStaleEntries(10_000);
    return Results.Ok(new { pruned, message = $"Removed {pruned} stale entries" });
});

// GET /api/scan/history — Recent scan runs
app.MapGet("/api/scan/history", async (int? limit) =>
    Results.Ok(await store.GetScanHistory(Math.Clamp(limit ?? 20, 1, 100))));

// ============================================================
// FOLDERS (Watched Roots)
// ============================================================

app.MapGet("/api/folders", async () => Results.Ok(await store.GetRoots()));

app.MapPost("/api/folders/add", async (HttpContext ctx) =>
{
    FolderRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<FolderRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Path))
        return Results.BadRequest(new { error = "path required" });
    if (!Directory.Exists(body.Path))
        return Results.BadRequest(new { error = "directory does not exist" });

    await store.AddRoot(body.Path);
    var displayName = Path.GetFileName(body.Path.TrimEnd(Path.DirectorySeparatorChar));
    if (string.IsNullOrEmpty(displayName)) displayName = body.Path;
    await store.UpsertFolderCoverage(body.Path, displayName, 3, "manual");
    indexWorker?.UpdateRoots(await store.GetRoots());
    return Results.Ok(new { added = true, path = body.Path });
});

app.MapPost("/api/folders/remove", async (HttpContext ctx) =>
{
    FolderRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<FolderRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Path))
        return Results.BadRequest(new { error = "path required" });

    await store.RemoveRoot(body.Path);
    await store.SetFolderUserDisabled(body.Path, true);
    indexWorker?.UpdateRoots(await store.GetRoots());
    return Results.Ok(new { removed = true, path = body.Path });
});

// ============================================================
// FOLDER COVERAGE
// ============================================================

app.MapGet("/api/coverage", async () =>
    Results.Ok(await store.GetFolderCoverage()));

app.MapGet("/api/coverage/summary", async () =>
    Results.Ok(await store.GetCoverageSummary()));

app.MapPost("/api/coverage/defer", async (HttpContext ctx) =>
{
    FolderRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<FolderRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Path))
        return Results.BadRequest(new { error = "path required" });
    await store.UpdateFolderStatus(body.Path, "deferred");
    return Results.Ok(new { deferred = true, path = body.Path });
});

app.MapPost("/api/coverage/exclude", async (HttpContext ctx) =>
{
    FolderRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<FolderRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Path))
        return Results.BadRequest(new { error = "path required" });
    await store.SetFolderUserDisabled(body.Path, true);
    return Results.Ok(new { excluded = true, path = body.Path });
});

app.MapPost("/api/coverage/include", async (HttpContext ctx) =>
{
    FolderRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<FolderRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Path))
        return Results.BadRequest(new { error = "path required" });
    await store.SetFolderUserDisabled(body.Path, false);
    await store.UpdateFolderStatus(body.Path, "pending");
    return Results.Ok(new { included = true, path = body.Path });
});

// ============================================================
// SETTINGS
// ============================================================

app.MapGet("/api/settings", async (IOptions<ServiceConfig> opts) =>
{
    var c = opts.Value;
    var dbCpu = await store.GetSetting("cpuMaxPercent");
    var roots = await store.GetRoots();
    var mode = await store.GetSetting("intelligenceMode") ?? "LocalPreferred";
    var deleteMode = await store.GetSetting("deleteMode") ?? "recycle";
    var courtesyMode = await store.GetSetting("courtesyMode") ?? "true";
    var hiddenFiles = await store.GetSetting("includeHiddenFiles") ?? "false";
    var configuredCpu = dbCpu != null ? int.Parse(dbCpu) : c.CpuMaxPercent;

    return Results.Ok(new
    {
        cpuMaxPercent = configuredCpu,
        roots,
        skipExtensions = c.SkipExtensions,
        intelligenceMode = mode,
        deleteMode,
        courtesyMode = courtesyMode == "true",
        includeHiddenFiles = hiddenFiles == "true",
        courtesy = cpuGov.GetStatus(configuredCpu)
    });
});

app.MapPost("/api/settings/cpu", async (HttpContext ctx) =>
{
    CpuCapRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<CpuCapRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body == null || body.MaxPercent < 5 || body.MaxPercent > 95)
        return Results.BadRequest(new { error = "maxPercent must be 5-95" });

    await store.SetSetting("cpuMaxPercent", body.MaxPercent.ToString());
    indexWorker?.UpdateCpuCap(body.MaxPercent);
    return Results.Ok(new { cpuMaxPercent = body.MaxPercent });
});

app.MapPost("/api/settings/delete-mode", async (HttpContext ctx) =>
{
    DeleteModeRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<DeleteModeRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    var mode = body?.Mode?.ToLower() == "permanent" ? "permanent" : "recycle";
    await store.SetSetting("deleteMode", mode);
    return Results.Ok(new { deleteMode = mode });
});

// POST /api/settings/courtesy — Enable/disable Courtesy Mode
app.MapPost("/api/settings/courtesy", async (HttpContext ctx) =>
{
    CourtesyModeRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<CourtesyModeRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body == null) return Results.BadRequest(new { error = "body required" });

    if (body.Enabled.HasValue)
    {
        cpuGov.CourtesyMode = body.Enabled.Value;
        await store.SetSetting("courtesyMode", body.Enabled.Value ? "true" : "false");
    }
    if (body.IdleThresholdSeconds.HasValue)
    {
        cpuGov.IdleThresholdSeconds = body.IdleThresholdSeconds.Value;
        await store.SetSetting("courtesyIdleThreshold", body.IdleThresholdSeconds.Value.ToString());
    }
    if (body.DetectFullscreen.HasValue)
    {
        cpuGov.DetectFullscreen = body.DetectFullscreen.Value;
        await store.SetSetting("courtesyDetectFullscreen", body.DetectFullscreen.Value ? "true" : "false");
    }

    var cfgOpts = app.Services.GetRequiredService<IOptions<ServiceConfig>>().Value;
    var dbCpuVal = await store.GetSetting("cpuMaxPercent");
    var cfgCpu = dbCpuVal != null ? int.Parse(dbCpuVal) : cfgOpts.CpuMaxPercent;

    return Results.Ok(cpuGov.GetStatus(cfgCpu));
});

// GET /api/settings/courtesy — Get Courtesy Mode status
app.MapGet("/api/settings/courtesy", async () =>
{
    var cfgOpts = app.Services.GetRequiredService<IOptions<ServiceConfig>>().Value;
    var dbCpuVal = await store.GetSetting("cpuMaxPercent");
    var cfgCpu = dbCpuVal != null ? int.Parse(dbCpuVal) : cfgOpts.CpuMaxPercent;
    return Results.Ok(cpuGov.GetStatus(cfgCpu));
});

// POST /api/settings/hidden-files — Set hidden files policy
app.MapPost("/api/settings/hidden-files", async (HttpContext ctx) =>
{
    HiddenFilesRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<HiddenFilesRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body == null) return Results.BadRequest(new { error = "body required" });

    await store.SetSetting("includeHiddenFiles", body.Include ? "true" : "false");
    indexWorker?.UpdateHiddenFilesPolicy(body.Include);
    return Results.Ok(new { includeHiddenFiles = body.Include });
});

// ============================================================
// FILE ACTIONS
// ============================================================

app.MapPost("/api/files/delete", async (HttpContext ctx) =>
{
    FolderRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<FolderRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Path))
        return Results.BadRequest(new { error = "path required" });

    var useRecycle = await store.GetSetting("deleteMode") != "permanent";
    var (deleted, error) = await store.DeleteFilePhysical(body.Path, useRecycle);
    if (!deleted && error != null)
    {
        Console.Error.WriteLine($"[files/delete] Failed to delete {body.Path}: {error}");
        return Results.Json(new { deleted = false, error = "Delete operation failed" }, statusCode: 500);
    }
    return Results.Ok(new { deleted, error = (string?)null, path = body.Path });
});

// ============================================================
// INTELLIGENCE
// ============================================================

app.MapGet("/api/intelligence/status", async () =>
{
    var ollamaAvailable = healthMon?.IsOllamaAvailable ?? false;
    var models = await store.GetLLMModels();
    var defaultModel = models.FirstOrDefault(m => m.IsDefault == 1);
    var usage = await store.GetLLMUsageSummary(30);

    return Results.Ok(new
    {
        mode = router.Mode.ToString(),
        tier = router.Tier.ToString(),
        localAvailable = ollamaAvailable,
        activeModel = defaultModel?.Name,
        activeModelTier = defaultModel?.Tier,
        models = models.Select(m => new
        {
            m.Name, m.Source, m.Quantization, m.ContextLength,
            m.SizeBytes, isDefault = m.IsDefault == 1, m.Tier
        }),
        monthlyUsage = usage
    });
});

app.MapPost("/api/intelligence/mode", async (HttpContext ctx) =>
{
    IntelligenceModeRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<IntelligenceModeRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body == null || !Enum.TryParse<IntelligenceMode>(body.Mode, true, out var mode))
        return Results.BadRequest(new { error = "Invalid mode. Use: LocalOnly, LocalPreferred, CloudPreferred, CloudOnly" });

    router.Mode = mode;
    await store.SetSetting("intelligenceMode", mode.ToString());
    return Results.Ok(new { mode = mode.ToString() });
});

app.MapGet("/api/intelligence/models", async () =>
{
    var models = await store.GetLLMModels();
    return Results.Ok(models);
});

app.MapPost("/api/intelligence/model", async (HttpContext ctx) =>
{
    ModelSelectRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<ModelSelectRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Name))
        return Results.BadRequest(new { error = "name required" });

    var ollama = app.Services.GetRequiredService<OllamaProvider>();
    ollama.SetActiveModel(body.Name);
    await store.SetDefaultModel(body.Name);
    await store.SetSetting("defaultModel", body.Name);
    return Results.Ok(new { model = body.Name });
});

// ---- Explain Duplicates ----

app.MapPost("/api/intelligence/explain-duplicates", async (HttpContext ctx) =>
{
    ExplainRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<ExplainRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Sha256))
        return Results.BadRequest(new { error = "sha256 required" });

    // Check cache
    var cached = await store.GetCachedResult(body.Sha256, "explain");
    if (cached != null)
    {
        var cachedResult = JsonSerializer.Deserialize<DuplicateExplanation>(cached);
        return Results.Ok(cachedResult);
    }

    var detail = await store.GetDuplicateGroupDetail(body.Sha256);
    if (detail == null)
        return Results.NotFound(new { error = "Duplicate group not found" });

    var detailJson = JsonSerializer.Serialize(detail);
    var prompt = $$"""
        You are a file management assistant. Analyze this duplicate file group and provide a recommendation.
        Return ONLY valid JSON in this exact format:
        {"explanation":"why these are duplicates","recommendedKeepPath":"full path to keep","reason":"why keep this one","riskLevel":"low|medium|high"}

        Duplicate group:
        {{detailJson}}

        Rules:
        - recommendedKeepPath should be the oldest file (earliest mtime) or the one in the most logical location
        - riskLevel is "low" if all files are identical, "medium" if they differ in size, "high" if paths suggest different purposes
        - Keep explanation under 100 words
        """;

    var response = await router.GenerateAsync(
        new LLMRequest(prompt, "You are a precise file management assistant. Always respond with valid JSON only.", JsonMode: true),
        LLMAction.Explain);

    DuplicateExplanation result;
    try
    {
        // Strip markdown fences that LLMs sometimes wrap JSON in
        var responseText = response.Text.Trim();
        if (responseText.StartsWith("```"))
        {
            var firstNewline = responseText.IndexOf('\n');
            if (firstNewline >= 0) responseText = responseText[(firstNewline + 1)..];
            if (responseText.EndsWith("```")) responseText = responseText[..^3].TrimEnd();
        }
        // LLM returns camelCase JSON; DuplicateExplanation has PascalCase — must use case-insensitive
        var explainJsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        result = JsonSerializer.Deserialize<DuplicateExplanation>(responseText, explainJsonOpts) ?? new DuplicateExplanation
        {
            Explanation = responseText,
            RiskLevel = "low"
        };
        // Safety: if deserialization "succeeded" but Explanation is still empty, use raw text
        if (string.IsNullOrWhiteSpace(result.Explanation))
            result.Explanation = responseText;
    }
    catch
    {
        result = new DuplicateExplanation
        {
            Explanation = response.Text,
            RiskLevel = "low"
        };
    }

    // Cache for 7 days
    await store.SetCachedResult(body.Sha256, "explain", JsonSerializer.Serialize(result), 168);
    return Results.Ok(result);
});

// ---- Natural Language Query ----

app.MapPost("/api/intelligence/query", async (HttpContext ctx) =>
{
    NLQueryRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<NLQueryRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Query))
        return Results.BadRequest(new { error = "query required" });

    var prompt = $$"""
        Convert this natural language file search query into a JSON filter specification.
        Return ONLY valid JSON in this exact format:
        {"must":[{"field":"ext|size|name|path|mtime","op":"eq|gt|lt|like|in|lt_days_ago","value":"...","values":["..."]}],"sort":[{"field":"size|name|mtime","dir":"asc|desc"}],"limit":200}

        Available fields:
        - ext: file extension WITH dot prefix (e.g. ".mp4", ".txt", ".pdf", ".jpg"). ALWAYS include the dot.
        - size: file size in bytes (1KB=1024, 1MB=1048576, 1GB=1073741824). Use numeric strings.
        - name: filename (use "like" for partial matches)
        - path: full file path (use "like" for folder/path matches)
        - mtime: last modified (use lt_days_ago for age queries like "older than 30 days")
        For "in" operator, use "values" array. For all others, use "value" string.

        User query: "{{body.Query}}"
        """;

    var response = await router.GenerateAsync(
        new LLMRequest(prompt, "You convert natural language to JSON filter specs. Always respond with valid JSON only.", MaxTokens: 256, JsonMode: true),
        LLMAction.Query);

    // The LLM may return numeric values (e.g. "value":10000000) but FilterCondition.Value is string?.
    // System.Text.Json can't deserialize a JSON number into string, so we pre-process the response.
    FilterSpec? filterSpec;
    var filterJsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
    try
    {
        // Strip leading/trailing whitespace and potential markdown fences that LLMs sometimes add
        var responseText = response.Text.Trim();
        if (responseText.StartsWith("```"))
        {
            var firstNewline = responseText.IndexOf('\n');
            if (firstNewline >= 0) responseText = responseText[(firstNewline + 1)..];
            if (responseText.EndsWith("```")) responseText = responseText[..^3].TrimEnd();
        }
        // Convert bare numeric values in "value" fields to strings so FilterCondition.Value (string?) can parse
        responseText = System.Text.RegularExpressions.Regex.Replace(
            responseText,
            @"""value""\s*:\s*(-?\d+\.?\d*(?:[eE][+-]?\d+)?)",
            @"""value"":""$1""");
        filterSpec = JsonSerializer.Deserialize<FilterSpec>(responseText, filterJsonOpts);
    }
    catch
    {
        // Fallback: treat as regular text search
        var fallback = await store.SearchByName(body.Query);
        return Results.Ok(new { answer = $"Searched by name for: {body.Query}", files = fallback, totalSize = 0L });
    }

    if (filterSpec?.Must == null || filterSpec.Must.Count == 0)
    {
        var fallback = await store.SearchByName(body.Query);
        return Results.Ok(new { answer = "Performed text search", files = fallback, totalSize = 0L });
    }

    var conditions = filterSpec.Must.Select(m => new FilterCondition
    {
        Field = m.Field,
        Op = m.Op,
        Value = m.Value,
        Values = m.Values
    }).ToList();

    var sortField = filterSpec.Sort?.FirstOrDefault()?.Field;
    var sortDir = filterSpec.Sort?.FirstOrDefault()?.Dir;
    var results = await store.QueryByFilter(conditions, sortField, sortDir, filterSpec.Limit);
    var resultList = results.ToList();

    return Results.Ok(new
    {
        answer = $"Found {resultList.Count} files matching: {body.Query}",
        files = resultList,
        totalSize = 0L // Client can sum from results
    });
});

// ---- Cleanup Recommendations ----

List<CleanupRecommendation>? _recsCache = null;
DateTime _recsCacheTime = DateTime.MinValue;

app.MapGet("/api/intelligence/recommendations", async () =>
{
    // Fast path: in-memory cache (3 min)
    if (_recsCache != null && (DateTime.UtcNow - _recsCacheTime).TotalMinutes < 3)
        return Results.Ok(_recsCache);

    // Deterministic pattern detection first
    var stats = await store.Stats();
    var dupes = await store.QueryExactDuplicateGroups(2);
    var dupeList = dupes.ToList();
    var typeStats = await store.GetFileTypeStats();

    var recommendations = new List<CleanupRecommendation>();

    // Pattern 1: Exact duplicates
    if (dupeList.Count > 0)
    {
        recommendations.Add(new CleanupRecommendation
        {
            Title = "Exact Duplicate Files",
            Description = $"Found {dupeList.Count} groups of identical files that can be deduplicated.",
            FileCount = dupeList.Count,
            RiskLevel = "low"
        });
    }

    // Try LLM-enhanced recommendations if available (8s timeout to prevent hanging)
    if (await router.IsAnyProviderAvailableAsync())
    {
        var context = JsonSerializer.Serialize(new { stats, dupeGroups = dupeList.Count, typeStats });
        var prompt = $$"""
            Based on this file index summary, suggest 2-3 additional cleanup recommendations.
            Return ONLY a JSON array: [{"title":"...","description":"...","fileCount":0,"spaceReclaimable":0,"riskLevel":"low|medium|high"}]
            Context: {{context}}
            """;

        try
        {
            var llmTask = router.GenerateAsync(
                new LLMRequest(prompt, "You provide file cleanup recommendations as JSON arrays.", MaxTokens: 512, JsonMode: true),
                LLMAction.Recommend);
            var completed = await Task.WhenAny(llmTask, Task.Delay(4_000));
            if (completed == llmTask && llmTask.IsCompletedSuccessfully)
            {
                var llmRecs = JsonSerializer.Deserialize<List<CleanupRecommendation>>(llmTask.Result.Text,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (llmRecs != null) recommendations.AddRange(llmRecs);
            }
        }
        catch { } // LLM timeout or error — return deterministic recommendations only
    }

    _recsCache = recommendations;
    _recsCacheTime = DateTime.UtcNow;
    return Results.Ok(recommendations);
});

// ---- Deep AI Insights ----

List<DeepInsightCard>? _insightsCache = null;
DateTime _insightsCacheTime = DateTime.MinValue;

app.MapGet("/api/intelligence/deep-insights", async () =>
{
    // Fast path: in-memory cache (5 min)
    if (_insightsCache != null && (DateTime.UtcNow - _insightsCacheTime).TotalMinutes < 5)
        return Results.Ok(_insightsCache);

    // Medium path: DB-persisted cache — only regenerate when data fingerprint changes
    var (fpFiles, fpHashed, fpDupes) = await store.GetDataFingerprint();
    var cachedJson = await store.GetInsightsCache(fpFiles, fpHashed, fpDupes);
    if (cachedJson != null)
    {
        try
        {
            var cached = JsonSerializer.Deserialize<List<DeepInsightCard>>(cachedJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (cached != null && cached.Count > 0)
            {
                _insightsCache = cached;
                _insightsCacheTime = DateTime.UtcNow;
                return Results.Ok(cached);
            }
        }
        catch { }
    }

    // Slow path: generate fresh insight cards from SQL data
    var data = await store.GetDeepInsightData();
    var cards = new List<DeepInsightCard>();

    // ---- 1. CROSS-FOLDER DUPLICATE HOTSPOTS (most actionable) ----
    foreach (var xf in data.CrossFolderDupes.Take(5))
    {
        cards.Add(new DeepInsightCard
        {
            Category = "risk_alert",
            Title = $"Folder Mirror Detected — {FormatBytes(xf.SharedBytes)} Wasted",
            Description = $"{xf.FolderA} shares {xf.SharedFiles:N0} identical files with {xf.FolderB}, wasting {FormatBytes(xf.SharedBytes)}. One folder may be a backup copy or sync artifact that can be safely removed.",
            Impact = FormatBytes(xf.SharedBytes),
            Severity = xf.SharedBytes > 1_073_741_824 ? "critical" : xf.SharedBytes > 104_857_600 ? "warning" : "suggestion",
            DataPoints = new()
            {
                new() { Label = "Shared Files", Value = xf.SharedFiles.ToString("N0") },
                new() { Label = "Wasted", Value = FormatBytes(xf.SharedBytes) },
                new() { Label = "Folder A", Value = ShortenPath(xf.FolderA, 40) },
                new() { Label = "Folder B", Value = ShortenPath(xf.FolderB, 40) }
            },
            ActionLabel = "View Duplicates", ActionType = "navigate_dupes", ActionParam = ""
        });
    }

    // ---- 2. HIGH-DUPLICATION FOLDERS (with full paths + wasted bytes) ----
    foreach (var folder in data.DupeFolders.Where(f => f.DuplicatePct > 40).Take(5))
    {
        var wastedLabel = folder.WastedBytes > 0 ? $" wasting {FormatBytes(folder.WastedBytes)}" : "";
        cards.Add(new DeepInsightCard
        {
            Category = "risk_alert",
            Title = $"{folder.DuplicatePct:F0}% Duplication in {ShortenPath(folder.Folder, 50)}",
            Description = $"{folder.Folder} — {folder.DuplicateFiles} of {folder.TotalFiles} files are duplicates{wastedLabel}. This folder likely contains backup copies, sync artifacts, or downloaded duplicates that can be cleaned up.",
            Impact = folder.WastedBytes > 0 ? FormatBytes(folder.WastedBytes) : $"{folder.DuplicatePct:F0}%",
            Severity = folder.DuplicatePct > 80 ? "critical" : folder.DuplicatePct > 60 ? "warning" : "suggestion",
            DataPoints = new()
            {
                new() { Label = "Path", Value = folder.Folder },
                new() { Label = "Total Files", Value = folder.TotalFiles.ToString("N0") },
                new() { Label = "Duplicates", Value = folder.DuplicateFiles.ToString("N0") },
                new() { Label = "Wasted", Value = folder.WastedBytes > 0 ? FormatBytes(folder.WastedBytes) : "—" }
            },
            ActionLabel = "Open Folder", ActionType = "open_folder", ActionParam = folder.Folder
        });
    }

    // ---- 3. DUPLICATE INTELLIGENCE SUMMARY ----
    if (data.DuplicateStats.GroupCount > 0)
    {
        var severity = data.DuplicateStats.WastedBytes > 1_073_741_824 ? "critical"
            : data.DuplicateStats.WastedBytes > 104_857_600 ? "warning" : "suggestion";
        var urgency = data.DuplicateStats.WastedBytes > 1_073_741_824 ? "Massive"
            : data.DuplicateStats.WastedBytes > 524_288_000 ? "Significant"
            : data.DuplicateStats.WastedBytes > 104_857_600 ? "Moderate" : "Minor";
        cards.Add(new DeepInsightCard
        {
            Category = "duplicate_intel",
            Title = $"{urgency} Duplicate Waste — {FormatBytes(data.DuplicateStats.WastedBytes)} Reclaimable",
            Description = $"Across your entire index, {data.DuplicateStats.GroupCount:N0} groups of identical files exist with {data.DuplicateStats.WastedFiles:N0} redundant copies. Cleaning duplicates would reclaim {FormatBytes(data.DuplicateStats.WastedBytes)} of disk space.",
            Impact = FormatBytes(data.DuplicateStats.WastedBytes),
            Severity = severity,
            DataPoints = new()
            {
                new() { Label = "Duplicate Groups", Value = data.DuplicateStats.GroupCount.ToString("N0") },
                new() { Label = "Redundant Files", Value = data.DuplicateStats.WastedFiles.ToString("N0") },
                new() { Label = "Reclaimable Space", Value = FormatBytes(data.DuplicateStats.WastedBytes) }
            },
            ActionLabel = "View All Duplicates", ActionType = "navigate_dupes", ActionParam = ""
        });
    }

    // ---- 4. DUPLICATE ORIGIN ANALYSIS (where do dupes come from?) ----
    foreach (var origin in data.DuplicateOrigins.Where(o => o.Origin != "Other" && o.TotalBytes > 10_485_760))
    {
        var advice = origin.Origin switch
        {
            "Download Copies" => "Browser downloads often create duplicates when the same file is downloaded multiple times. Check your Downloads folder for repeated files.",
            "Manual Copies" => "Files with ' (1)', ' - Copy' suffixes indicate manual duplication. These are often accidental copies that can be safely removed.",
            "Cloud Sync Dupes" => "Cloud sync services (OneDrive, Dropbox, Google Drive) sometimes create conflict copies. Review these for the latest version and remove stale copies.",
            "Backup Dupes" => "Backup folders often mirror active data. If your backup strategy is current, older backup copies of unchanged files can be pruned.",
            _ => "Review these duplicates to determine which copies to keep."
        };
        cards.Add(new DeepInsightCard
        {
            Category = "duplicate_intel",
            Title = $"{origin.Origin} — {origin.FileCount:N0} Files ({FormatBytes(origin.TotalBytes)})",
            Description = $"{origin.FileCount:N0} duplicate files traced to {origin.Origin.ToLower()} pattern, consuming {FormatBytes(origin.TotalBytes)}. {advice}",
            Impact = FormatBytes(origin.TotalBytes),
            Severity = origin.TotalBytes > 536_870_912 ? "warning" : "suggestion",
            DataPoints = new()
            {
                new() { Label = "Files", Value = origin.FileCount.ToString("N0") },
                new() { Label = "Size", Value = FormatBytes(origin.TotalBytes) }
            },
            ActionLabel = "View Duplicates", ActionType = "navigate_dupes", ActionParam = ""
        });
    }

    // ---- 5. STORAGE HEALTH — type breakdown ----
    if (data.SizeByExtension.Count > 0)
    {
        var top = data.SizeByExtension[0];
        var totalSize = data.SizeByExtension.Sum(e => e.TotalBytes);
        var topPct = totalSize > 0 ? (double)top.TotalBytes * 100 / totalSize : 0;
        cards.Add(new DeepInsightCard
        {
            Category = "storage_health",
            Title = $"Storage Breakdown — {top.Ext} Leads at {topPct:F0}%",
            Description = $"Your indexed storage totals {FormatBytes(totalSize)}. The top consumer is {top.Ext} ({FormatBytes(top.TotalBytes)}, {top.FileCount:N0} files, {topPct:F0}% of total). "
                + (data.SizeByExtension.Count > 1 ? $"Followed by {data.SizeByExtension[1].Ext} ({FormatBytes(data.SizeByExtension[1].TotalBytes)}) and {(data.SizeByExtension.Count > 2 ? data.SizeByExtension[2].Ext + " (" + FormatBytes(data.SizeByExtension[2].TotalBytes) + ")" : "others")}." : ""),
            Impact = FormatBytes(totalSize),
            Severity = topPct > 60 ? "warning" : "info",
            DataPoints = data.SizeByExtension.Take(5).Select(e => new InsightDataPoint { Label = e.Ext, Value = $"{FormatBytes(e.TotalBytes)} ({e.FileCount:N0})" }).ToList(),
            ActionLabel = "Search by Type", ActionType = "navigate_search", ActionParam = $"ext:{top.Ext}"
        });
    }

    // ---- 6. GIANT FILES (>1GB with full paths) ----
    var giantFiles = data.LargestFiles.Where(f => f.SizeBytes > 1_073_741_824).ToList();
    if (giantFiles.Count > 0)
    {
        var totalGiant = giantFiles.Sum(f => f.SizeBytes);
        cards.Add(new DeepInsightCard
        {
            Category = "storage_health",
            Title = $"{giantFiles.Count} Giant File{(giantFiles.Count > 1 ? "s" : "")} — {FormatBytes(totalGiant)} Total",
            Description = $"Found {giantFiles.Count} file(s) over 1 GB: " + string.Join("; ", giantFiles.Take(3).Select(f => $"{f.Name} ({FormatBytes(f.SizeBytes)}) in {GetParentFolder(f.Path)}")) + (giantFiles.Count > 3 ? $" and {giantFiles.Count - 3} more." : "."),
            Impact = FormatBytes(totalGiant),
            Severity = giantFiles.Count >= 5 ? "critical" : "warning",
            DataPoints = giantFiles.Take(4).Select(f => new InsightDataPoint { Label = f.Name, Value = $"{FormatBytes(f.SizeBytes)}" }).ToList(),
            ActionLabel = "Search Large Files", ActionType = "navigate_search", ActionParam = "size:>1GB"
        });
    }

    // ---- 7. STALENESS — ancient files with paths ----
    var ancientFiles = data.OldestFiles.Where(f => f.ModifiedUtc != null).ToList();
    if (ancientFiles.Count > 0)
    {
        long? oldestTicks = null;
        try { oldestTicks = long.Parse(ancientFiles[0].ModifiedUtc!); } catch { }
        DateTime? oldestDate = null;
        if (oldestTicks.HasValue && oldestTicks.Value > 0)
            oldestDate = DateTimeOffset.FromUnixTimeSeconds(oldestTicks.Value / 10_000_000 - 62135596800).UtcDateTime;
        else
            try { oldestDate = DateTime.Parse(ancientFiles[0].ModifiedUtc!); } catch { }

        var yearsOld = oldestDate.HasValue ? (int)((DateTime.UtcNow - oldestDate.Value).TotalDays / 365) : 0;
        if (yearsOld >= 2)
        {
            var totalOldSize = ancientFiles.Sum(f => f.SizeBytes);
            cards.Add(new DeepInsightCard
            {
                Category = "staleness",
                Title = $"Forgotten Files — Untouched for {yearsOld}+ Years",
                Description = $"These files haven't been modified in over {yearsOld} years ({FormatBytes(totalOldSize)} total): "
                    + string.Join("; ", ancientFiles.Take(3).Select(f => $"{f.Name} in {GetParentFolder(f.Path)}"))
                    + ". Consider archiving or removing files you no longer need.",
                Impact = FormatBytes(totalOldSize),
                Severity = yearsOld >= 5 ? "warning" : "suggestion",
                DataPoints = ancientFiles.Take(4).Select(f => new InsightDataPoint
                {
                    Label = f.Name,
                    Value = $"{GetParentFolder(f.Path)}"
                }).ToList(),
                ActionLabel = "Review Old Files", ActionType = "navigate_search", ActionParam = $"age:>{yearsOld}y"
            });
        }
    }

    // ---- 8. QUICK WINS — cleanup opportunities with specifics ----
    foreach (var pattern in data.CleanupPatterns.Where(p => p.TotalBytes > 52_428_800).Take(4)) // > 50 MB
    {
        var advice = pattern.Pattern switch
        {
            "Temp Files" => "Temp files are created by applications and are generally safe to remove after the application closes.",
            "Downloads" => "Your Downloads folder often accumulates files that were only needed once. Review and remove what you no longer need.",
            "Cache Files" => "Application caches can be safely cleared — they'll be rebuilt as needed. This is a safe, quick win.",
            "Backups" => "Old backup files may no longer be needed if you have a current backup strategy in place.",
            "Log/Temp" => "Log and temp files accumulate over time and are usually safe to remove.",
            _ => "Review these files and remove what you no longer need."
        };
        cards.Add(new DeepInsightCard
        {
            Category = "quick_win",
            Title = $"Clean {pattern.Pattern} — Free {FormatBytes(pattern.TotalBytes)}",
            Description = $"{pattern.FileCount:N0} {pattern.Pattern.ToLower()} consuming {FormatBytes(pattern.TotalBytes)}. {advice}",
            Impact = FormatBytes(pattern.TotalBytes),
            Severity = pattern.TotalBytes > 1_073_741_824 ? "warning" : "suggestion",
            DataPoints = new()
            {
                new() { Label = "Files", Value = pattern.FileCount.ToString("N0") },
                new() { Label = "Space", Value = FormatBytes(pattern.TotalBytes) }
            },
            ActionLabel = "Browse Files", ActionType = "navigate_search", ActionParam = $"path:{pattern.Pattern.ToLower().Replace(" ", "")}"
        });
    }

    // Optional LLM enhancement — 8s timeout, only polish top 3 descriptions
    if (cards.Count > 0)
    {
        try
        {
            var isAvailable = await router.IsAnyProviderAvailableAsync();
            if (isAvailable)
            {
                var summaryForLlm = cards.Take(3).Select(c => new { c.Category, c.Title, c.Description }).ToList();
                var prompt = $"""
                    Given these file intelligence insights, rewrite each description to be more engaging and actionable
                    in 1-2 sentences. Keep all specific folder paths, file names, and numbers exactly as-is.
                    Return ONLY a JSON array of strings (one per insight, same order).
                    Insights: {JsonSerializer.Serialize(summaryForLlm)}
                    """;
                var llmTask = router.GenerateAsync(
                    new LLMRequest(prompt, "You rewrite technical descriptions into user-friendly, actionable text. Keep all paths and numbers intact. Return only a JSON array of strings.", MaxTokens: 512, JsonMode: true),
                    LLMAction.Recommend);
                var completed = await Task.WhenAny(llmTask, Task.Delay(4_000));
                if (completed == llmTask && llmTask.IsCompletedSuccessfully)
                {
                    var enhanced = JsonSerializer.Deserialize<List<string>>(llmTask.Result.Text);
                    if (enhanced != null)
                        for (int i = 0; i < Math.Min(enhanced.Count, cards.Count); i++)
                            if (!string.IsNullOrWhiteSpace(enhanced[i]))
                                cards[i].Description = enhanced[i];
                }
            }
        }
        catch { } // LLM is optional polish — template text is always valid
    }

    // Persist to DB + in-memory cache
    try
    {
        var json = JsonSerializer.Serialize(cards);
        await store.SaveInsightsCache(json, fpFiles, fpHashed, fpDupes);
    }
    catch { }

    _insightsCache = cards;
    _insightsCacheTime = DateTime.UtcNow;

    return Results.Ok(cards);
});

// ---- Delete Preflight ----

app.MapPost("/api/intelligence/delete-preflight", async (HttpContext ctx) =>
{
    DeletePreflightRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<DeletePreflightRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body?.Paths == null || body.Paths.Count == 0)
        return Results.BadRequest(new { error = "paths required" });

    long totalSize = 0;
    var warnings = new List<string>();
    var fileInfos = new List<object>();

    foreach (var p in body.Paths)
    {
        try
        {
            if (File.Exists(p))
            {
                var fi = new FileInfo(p);
                totalSize += fi.Length;
                fileInfos.Add(new { path = p, name = fi.Name, size = fi.Length });
            }
            else
            {
                warnings.Add($"File not found: {p}");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Cannot access {p}: {ex.Message}");
        }
    }

    var deleteMode = await store.GetSetting("deleteMode") ?? "recycle";
    var summary = $"Will {(deleteMode == "permanent" ? "permanently delete" : "move to Recycle Bin")} {body.Paths.Count} files, freeing {FormatSize(totalSize)}.";
    var riskLevel = deleteMode == "permanent" ? "medium" : "low";

    // LLM enhancement if available
    if (await router.IsAnyProviderAvailableAsync() && fileInfos.Count > 0)
    {
        var prompt = $$"""
            Briefly assess the risk of deleting these files (1-2 sentences).
            Return ONLY JSON: {"summary":"...","riskLevel":"low|medium|high","warnings":["..."]}
            Files: {{JsonSerializer.Serialize(fileInfos)}}
            Delete mode: {{deleteMode}}
            """;

        var response = await router.GenerateAsync(
            new LLMRequest(prompt, "You assess file deletion risk. JSON only.", MaxTokens: 256, JsonMode: true),
            LLMAction.Preflight);

        try
        {
            var aiPreflight = JsonSerializer.Deserialize<DeletePreflight>(response.Text,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (aiPreflight != null)
            {
                summary = aiPreflight.Summary;
                riskLevel = aiPreflight.RiskLevel;
                if (aiPreflight.Warnings.Count > 0) warnings.AddRange(aiPreflight.Warnings);
            }
        }
        catch { }
    }

    return Results.Ok(new DeletePreflight
    {
        Summary = summary,
        SpaceReclaimed = totalSize,
        RiskLevel = riskLevel,
        Warnings = warnings
    });
});

// ============================================================
// GAMIFICATION
// ============================================================

// Seed achievements and daily missions on startup
await store.SeedAchievements();
await store.SeedDailyMissions();
await store.UpdateStreak();

// GET /api/gamification/profile — Full player profile with level progress
app.MapGet("/api/gamification/profile", async () =>
{
    var profile = await store.GetPlayerProfile();
    var nextLevelXp = Store.XPForNextLevel(profile.Level);
    var prevLevelXp = profile.Level > 1 ? Store.XPForNextLevel(profile.Level - 1) : 0;
    var progressPct = nextLevelXp > prevLevelXp
        ? Math.Min(100, (profile.TotalXp - prevLevelXp) * 100 / Math.Max(1, nextLevelXp - prevLevelXp))
        : 100;

    return Results.Ok(new
    {
        totalXp = profile.TotalXp,
        level = profile.Level,
        title = profile.Title,
        currentStreak = profile.CurrentStreak,
        longestStreak = profile.LongestStreak,
        scansCompleted = profile.ScansCompleted,
        dupesCleaned = profile.DupesCleaned,
        spaceReclaimed = profile.SpaceReclaimed,
        aiQueries = profile.AiQueries,
        nextLevelXp,
        levelProgressPct = progressPct
    });
});

// GET /api/gamification/achievements — All achievements with progress
app.MapGet("/api/gamification/achievements", async () =>
{
    var achievements = await store.GetAchievements();
    return Results.Ok(achievements.Select(a => new
    {
        id = a.Id,
        name = a.Name,
        description = a.Description,
        icon = a.Icon,
        xpReward = a.XpReward,
        category = a.Category,
        unlocked = a.Unlocked == 1,
        unlockedUtc = a.UnlockedUtc,
        progress = a.Progress,
        target = a.Target,
        progressPct = a.Target > 0 ? Math.Min(100, a.Progress * 100 / a.Target) : 0
    }));
});

// GET /api/gamification/missions — Active missions
app.MapGet("/api/gamification/missions", async () =>
{
    await store.SeedDailyMissions(); // Ensure fresh daily missions
    var missions = await store.GetActiveMissions();
    return Results.Ok(missions.Select(m => new
    {
        id = m.Id,
        name = m.Name,
        description = m.Description,
        xpReward = m.XpReward,
        type = m.Type,
        targetCount = m.TargetCount,
        currentCount = m.CurrentCount,
        completed = m.Completed == 1,
        expiresUtc = m.ExpiresUtc,
        progressPct = m.TargetCount > 0 ? Math.Min(100, m.CurrentCount * 100 / m.TargetCount) : 0
    }));
});

// GET /api/gamification/feed — Recent XP events
app.MapGet("/api/gamification/feed", async () =>
{
    var feed = await store.GetRecentXP(30);
    return Results.Ok(feed.Select(e => new
    {
        xp = e.XpAmount,
        action = e.Action,
        reason = e.Reason,
        timestamp = e.CreatedUtc
    }));
});

// POST /api/gamification/event — Record a gamification event (scan, cleanup, search, etc.)
app.MapPost("/api/gamification/event", async (HttpContext ctx) =>
{
    GamificationEventRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<GamificationEventRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body == null || string.IsNullOrWhiteSpace(body.Action))
        return Results.BadRequest(new { error = "action required" });

    int xpEarned = 0;
    var rewards = new List<object>();

    switch (body.Action.ToLower())
    {
        case "scan_complete":
            xpEarned = 25;
            await store.RecordScanCompletion();
            var profile1 = await store.GetPlayerProfile();
            // Check scan achievements
            await store.UpdateAchievementProgress("first_scan", profile1.ScansCompleted);
            await store.UpdateAchievementProgress("scan_5", profile1.ScansCompleted);
            await store.UpdateAchievementProgress("scan_25", profile1.ScansCompleted);
            foreach (var achId in new[] { "first_scan", "scan_5", "scan_25" })
            {
                var ach = await store.GetAchievements();
                var a = ach.FirstOrDefault(x => x.Id == achId && x.Progress >= x.Target && x.Unlocked == 0);
                if (a != null) { var unlocked = await store.UnlockAchievement(achId); if (unlocked != null) { xpEarned += unlocked.XpReward; rewards.Add(new { type = "achievement", name = unlocked.Name, icon = unlocked.Icon, xp = unlocked.XpReward }); } }
            }
            // Progress missions
            var scanMissions = await store.ProgressMission("scan");
            foreach (var m in scanMissions) { xpEarned += m.XpReward; rewards.Add(new { type = "mission", name = m.Name, xp = m.XpReward }); }
            break;

        case "dupe_cleanup":
            var count = body.Count ?? 1;
            var bytes = body.Bytes ?? 0;
            xpEarned = 10 * count;
            await store.RecordDupeCleanup(count, bytes);
            var profile2 = await store.GetPlayerProfile();
            await store.UpdateAchievementProgress("first_cleanup", profile2.DupesCleaned);
            await store.UpdateAchievementProgress("cleanup_50", profile2.DupesCleaned);
            await store.UpdateAchievementProgress("cleanup_500", profile2.DupesCleaned);
            // Space achievements
            if (profile2.SpaceReclaimed >= 104857600) await store.UpdateAchievementProgress("space_100mb", 1);   // 100 MB
            if (profile2.SpaceReclaimed >= 1073741824) await store.UpdateAchievementProgress("space_1gb", 1);     // 1 GB
            if (profile2.SpaceReclaimed >= 10737418240) await store.UpdateAchievementProgress("space_10gb", 1);   // 10 GB
            foreach (var achId in new[] { "first_cleanup", "cleanup_50", "cleanup_500", "space_100mb", "space_1gb", "space_10gb" })
            {
                var ach = await store.GetAchievements();
                var a = ach.FirstOrDefault(x => x.Id == achId && x.Progress >= x.Target && x.Unlocked == 0);
                if (a != null) { var unlocked = await store.UnlockAchievement(achId); if (unlocked != null) { xpEarned += unlocked.XpReward; rewards.Add(new { type = "achievement", name = unlocked.Name, icon = unlocked.Icon, xp = unlocked.XpReward }); } }
            }
            break;

        case "ai_query":
            xpEarned = 5;
            await store.RecordAIQuery();
            var profile3 = await store.GetPlayerProfile();
            await store.UpdateAchievementProgress("ai_first", profile3.AiQueries);
            await store.UpdateAchievementProgress("ai_25", profile3.AiQueries);
            foreach (var achId in new[] { "ai_first", "ai_25" })
            {
                var ach = await store.GetAchievements();
                var a = ach.FirstOrDefault(x => x.Id == achId && x.Progress >= x.Target && x.Unlocked == 0);
                if (a != null) { var unlocked = await store.UnlockAchievement(achId); if (unlocked != null) { xpEarned += unlocked.XpReward; rewards.Add(new { type = "achievement", name = unlocked.Name, icon = unlocked.Icon, xp = unlocked.XpReward }); } }
            }
            var searchMissions = await store.ProgressMission("search");
            foreach (var m in searchMissions) { xpEarned += m.XpReward; rewards.Add(new { type = "mission", name = m.Name, xp = m.XpReward }); }
            break;

        case "review_dupes":
            xpEarned = 5;
            var reviewMissions = await store.ProgressMission("review");
            foreach (var m in reviewMissions) { xpEarned += m.XpReward; rewards.Add(new { type = "mission", name = m.Name, xp = m.XpReward }); }
            break;
    }

    if (xpEarned > 0)
    {
        var (totalXp, leveledUp, newLevel, newTitle) = await store.AwardXP(xpEarned, body.Action, body.Reason);
        if (leveledUp)
        {
            rewards.Add(new { type = "level_up", name = $"Level {newLevel}: {newTitle}", xp = 0 });
            // Check level achievements
            if (newLevel >= 3) { var u = await store.UnlockAchievement("level_3"); if (u != null) rewards.Add(new { type = "achievement", name = u.Name, icon = u.Icon, xp = u.XpReward }); }
            if (newLevel >= 5) { var u = await store.UnlockAchievement("level_5"); if (u != null) rewards.Add(new { type = "achievement", name = u.Name, icon = u.Icon, xp = u.XpReward }); }
        }

        // Check streak achievements
        var prof = await store.GetPlayerProfile();
        if (prof.CurrentStreak >= 3) { var u = await store.UnlockAchievement("streak_3"); if (u != null) rewards.Add(new { type = "achievement", name = u.Name, icon = u.Icon, xp = u.XpReward }); }
        if (prof.CurrentStreak >= 7) { var u = await store.UnlockAchievement("streak_7"); if (u != null) rewards.Add(new { type = "achievement", name = u.Name, icon = u.Icon, xp = u.XpReward }); }
        if (prof.CurrentStreak >= 30) { var u = await store.UnlockAchievement("streak_30"); if (u != null) rewards.Add(new { type = "achievement", name = u.Name, icon = u.Icon, xp = u.XpReward }); }

        return Results.Ok(new { xpEarned, totalXp, leveledUp, level = newLevel, title = newTitle, rewards });
    }

    return Results.Ok(new { xpEarned = 0, rewards = Array.Empty<object>() });
});

// ============================================================
// PRIVACY & PROFILES
// ============================================================

var privacy = app.Services.GetRequiredService<Jds.Core.PrivacyManager>();
var profileMgr = app.Services.GetRequiredService<Jds.Core.UserProfileManager>();

// GET /api/privacy/status — Privacy lock and stealth status
app.MapGet("/api/privacy/status", () =>
{
    privacy.CheckAutoLock();
    return Results.Ok(new
    {
        isLocked = privacy.IsLocked,
        stealthMode = privacy.IsStealthMode,
        autoLockMinutes = privacy.AutoLockTimeoutMinutes
    });
});

// POST /api/privacy/lock — Engage the privacy lock
app.MapPost("/api/privacy/lock", () =>
{
    privacy.Lock();
    return Results.Ok(new { locked = true });
});

// POST /api/privacy/unlock — Unlock with PIN
app.MapPost("/api/privacy/unlock", async (HttpContext ctx) =>
{
    PinRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<PinRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Pin))
        return Results.BadRequest(new { error = "pin required" });

    var success = privacy.Unlock(body.Pin);
    return success
        ? Results.Ok(new { unlocked = true })
        : Results.Json(new { error = "invalid PIN" }, statusCode: 403);
});

// POST /api/privacy/set-pin — Set or change the privacy PIN
app.MapPost("/api/privacy/set-pin", async (HttpContext ctx) =>
{
    PinRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<PinRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Pin))
        return Results.BadRequest(new { error = "pin required (4+ digits)" });

    privacy.SetPin(body.Pin);
    return Results.Ok(new { pinSet = true });
});

// POST /api/privacy/settings — Update stealth mode and auto-lock timeout
app.MapPost("/api/privacy/settings", async (HttpContext ctx) =>
{
    PrivacySettingsRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<PrivacySettingsRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (body == null) return Results.BadRequest(new { error = "body required" });

    if (body.StealthMode.HasValue) privacy.IsStealthMode = body.StealthMode.Value;
    if (body.AutoLockMinutes.HasValue) privacy.AutoLockTimeoutMinutes = body.AutoLockMinutes.Value;

    return Results.Ok(new
    {
        stealthMode = privacy.IsStealthMode,
        autoLockMinutes = privacy.AutoLockTimeoutMinutes
    });
});

// GET /api/profiles — List all profiles with active indicator
app.MapGet("/api/profiles", () =>
{
    return Results.Ok(profileMgr.Profiles.Select(p => new
    {
        id = p.Id,
        name = p.Name,
        isPreset = p.IsPreset,
        isActive = p.Id == profileMgr.ActiveProfileId,
        faceLabelMode = p.FaceLabelMode.ToString(),
        themeMode = p.ThemeMode.ToString(),
        duplicateStrictness = p.DuplicateStrictness.ToString()
    }));
});

// POST /api/profiles/switch — Switch active profile
app.MapPost("/api/profiles/switch", async (HttpContext ctx) =>
{
    ProfileSwitchRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<ProfileSwitchRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.ProfileId))
        return Results.BadRequest(new { error = "profileId required" });

    var success = profileMgr.SwitchProfile(body.ProfileId);
    return success
        ? Results.Ok(new { activeProfile = profileMgr.ActiveProfileId })
        : Results.NotFound(new { error = "profile not found" });
});

// POST /api/profiles/create — Create a custom profile
app.MapPost("/api/profiles/create", async (HttpContext ctx) =>
{
    ProfileCreateRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<ProfileCreateRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.Name))
        return Results.BadRequest(new { error = "name required" });

    var profile = profileMgr.CreateCustomProfile(body.Name, body.BasedOn);
    return Results.Ok(new { id = profile.Id, name = profile.Name });
});

// POST /api/profiles/delete — Delete a custom profile
app.MapPost("/api/profiles/delete", async (HttpContext ctx) =>
{
    ProfileSwitchRequest? body;
    try { body = await ctx.Request.ReadFromJsonAsync<ProfileSwitchRequest>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (string.IsNullOrWhiteSpace(body?.ProfileId))
        return Results.BadRequest(new { error = "profileId required" });

    var success = profileMgr.DeleteProfile(body.ProfileId);
    return success
        ? Results.Ok(new { deleted = true })
        : Results.BadRequest(new { error = "Cannot delete preset profiles" });
});

// ============================================================
// ADAPTIVE INTELLIGENCE (Self-optimizing AI)
// ============================================================

// POST /api/telemetry — receive UX telemetry events from frontend
app.MapPost("/api/telemetry", async (HttpContext ctx) =>
{
    List<TelemetryEventDto>? events;
    try { events = await ctx.Request.ReadFromJsonAsync<List<TelemetryEventDto>>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    if (events == null || events.Count == 0)
        return Results.BadRequest(new { error = "No events provided" });

    // Feed into adaptive engine
    var mapped = events.Select(e => new DeepDupService.Intelligence.TelemetryEvent(
        e.Kind, e.Target, e.DurationMs, e.Count, e.Detail,
        e.Timestamp ?? DateTimeOffset.UtcNow)).ToList();

    adaptiveAI.IngestEvents(mapped);

    // Also persist to DB for historical analysis
    var dbEvents = mapped.Select(e =>
        (e.Kind, e.Target, e.DurationMs, e.Count, e.Detail, e.Timestamp)).ToList();
    await store.RecordTelemetryBatch(dbEvents);

    return Results.Ok(new { ingested = events.Count });
});

// GET /api/adaptive/insights — current AI-generated insights
app.MapGet("/api/adaptive/insights", () =>
{
    var insights = adaptiveAI.GetInsights();
    return Results.Ok(insights);
});

// GET /api/adaptive/summary — current telemetry summary
app.MapGet("/api/adaptive/summary", () =>
{
    var summary = adaptiveAI.GetCurrentSummary();
    return Results.Ok(summary);
});

// GET /api/adaptive/tune-state — current auto-tuning state
app.MapGet("/api/adaptive/tune-state", () =>
{
    var state = adaptiveAI.GetTuneState();
    return Results.Ok(state);
});

// POST /api/adaptive/analyze — trigger immediate AI analysis
app.MapPost("/api/adaptive/analyze", () =>
{
    adaptiveAI.RequestAnalysis();
    return Results.Ok(new { triggered = true });
});

// GET /api/adaptive/history — historical adaptive insights
app.MapGet("/api/adaptive/history", async (int? limit) =>
{
    var rows = await store.GetRecentAdaptiveInsights(limit ?? 20);
    return Results.Ok(rows);
});

// ============================================================
// FILE PREVIEW
// ============================================================

app.MapGet("/api/file/preview", async (string path) =>
{
    // Security: canonicalize and verify path is within watched folders
    if (string.IsNullOrWhiteSpace(path))
        return Results.BadRequest("Path is required");

    var canonical = Path.GetFullPath(path);

    // Get watched folders to verify path is within them
    var folders = await store.GetRoots();
    var isAllowed = folders.Any(f => canonical.StartsWith(Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase));
    if (!isAllowed)
        return Results.Forbid();

    if (!File.Exists(canonical))
        return Results.NotFound();

    var info = new FileInfo(canonical);
    var ext = info.Extension.ToLowerInvariant();
    var imageExts = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico" };
    var textExts = new[] { ".txt", ".md", ".csv", ".json", ".xml", ".html", ".css", ".js", ".jsx", ".ts", ".tsx", ".py", ".cs", ".java", ".go", ".rs", ".rb", ".php", ".sh", ".bat", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".log" };

    if (imageExts.Contains(ext) && info.Length <= 5_000_000)
    {
        var bytes = await File.ReadAllBytesAsync(canonical);
        var base64 = Convert.ToBase64String(bytes);
        var mime = ext switch { ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".gif" => "image/gif", ".bmp" => "image/bmp", ".webp" => "image/webp", ".svg" => "image/svg+xml", _ => "application/octet-stream" };
        return Results.Ok(new { type = "image", content = base64, mimeType = mime, size = info.Length, modified = info.LastWriteTimeUtc });
    }

    if (textExts.Contains(ext) && info.Length <= 500_000)
    {
        var text = await File.ReadAllTextAsync(canonical);
        return Results.Ok(new { type = "text", content = text, mimeType = "text/plain", size = info.Length, modified = info.LastWriteTimeUtc });
    }

    // For other files, return metadata only
    return Results.Ok(new { type = "binary", content = (string?)null, mimeType = "application/octet-stream", size = info.Length, modified = info.LastWriteTimeUtc });
});

// ============================================================
// WATCHER STATUS
// ============================================================

app.MapGet("/api/watcher/status", () =>
{
    if (indexWorker == null)
        return Results.Ok(new { isWatching = false });
    var status = indexWorker.GetWatcherStatus();
    return Results.Ok(status);
});

// ============================================================
// INDEX INTEGRITY & DIAGNOSTICS (Fortune-10 QA)
// ============================================================

app.MapGet("/api/diagnostics/integrity", async () =>
{
    return Results.Ok(await store.ValidateIndexIntegrity());
});

app.MapGet("/api/diagnostics/verify-hashes", async (int? sample) =>
{
    var sampleSize = Math.Min(Math.Max(sample ?? 100, 10), 1000);
    return Results.Ok(await store.VerifyHashSample(sampleSize));
});

app.MapPost("/api/diagnostics/clean-orphans", async () =>
{
    var removed = await store.CleanOrphanRecords();
    return Results.Ok(new { cleaned = removed, message = $"Removed {removed} orphan records" });
});

app.MapGet("/api/diagnostics/db-health", async () =>
{
    return Results.Ok(await store.CheckDatabaseHealth());
});

app.MapGet("/api/diagnostics/disk-space", () =>
{
    return Results.Ok(store.GetDiskSpaceForDb());
});

app.MapGet("/api/diagnostics/timestamp-health", async () =>
{
    return Results.Ok(await store.GetTimestampHealth());
});

app.MapGet("/api/search/ranked", async (string? q, int? limit) =>
{
    if (string.IsNullOrWhiteSpace(q)) return Results.BadRequest(new { error = "query required" });
    var maxResults = Math.Min(Math.Max(limit ?? 200, 10), 1000);
    return Results.Ok(await store.SearchWithRanking(q, maxResults));
});

app.MapGet("/api/version", () => Results.Ok(new {
    version = "1.0.0",
    apiVersion = "1.0",
    service = "DeepSearch",
    copyright = "2026 JaitraLabs",
    license = "Apache-2.0"
}));

// ============================================================
// STUB ENDPOINTS (frontend-expected, returning defaults)
// ============================================================

app.MapGet("/api/smart-folders", () => Results.Ok(Array.Empty<object>()));

app.MapGet("/api/alerts", () => Results.Ok(Array.Empty<object>()));

app.MapPost("/api/alerts/read", async (HttpContext ctx) =>
{
    try { var body = await ctx.Request.ReadFromJsonAsync<JsonElement>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    return Results.Ok(new { success = true });
});

app.MapGet("/api/storage/status", () =>
{
    try
    {
        var drive = new DriveInfo(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? "C:\\");
        return Results.Ok(new
        {
            totalBytes = drive.TotalSize,
            usedBytes = drive.TotalSize - drive.AvailableFreeSpace,
            freeBytes = drive.AvailableFreeSpace,
            driveType = drive.DriveType.ToString()
        });
    }
    catch { return Results.Ok(new { totalBytes = 0L, usedBytes = 0L, freeBytes = 0L, driveType = "Unknown" }); }
});

List<object>? _categoriesCache = null;
DateTime _categoriesCacheTime = DateTime.MinValue;

app.MapGet("/api/content/categories", async () =>
{
    // In-memory cache (5 min) — avoids expensive aggregation on large file tables
    if (_categoriesCache != null && (DateTime.UtcNow - _categoriesCacheTime).TotalMinutes < 5)
        return Results.Ok(_categoriesCache);

    try
    {
        var types = await store.GetFileTypeCategoryStats();
        var categories = new[] { "Documents", "Images", "Videos", "Audio", "Archives", "Other" };
        var result = categories.Select(cat => new { category = cat, count = 0L, totalSize = 0L }).ToList();
        // Map file types to categories
        foreach (dynamic ft in types)
        {
            var ext = ((string)(ft.ext ?? "")).ToLower();
            var catName = ext switch
            {
                ".pdf" or ".docx" or ".doc" or ".xlsx" or ".xls" or ".pptx" or ".txt" or ".rtf" or ".csv" => "Documents",
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".svg" or ".webp" or ".tiff" => "Images",
                ".mp4" or ".avi" or ".mkv" or ".mov" or ".wmv" or ".flv" or ".webm" => "Videos",
                ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" => "Audio",
                ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" => "Archives",
                _ => "Other"
            };
            var match = result.FirstOrDefault(r => r.category == catName);
            if (match != null)
            {
                var idx = result.IndexOf(match);
                result[idx] = new { category = catName, count = match.count + (long)ft.total, totalSize = match.totalSize + (long)ft.totalSize };
            }
        }
        _categoriesCache = result.Cast<object>().ToList();
        _categoriesCacheTime = DateTime.UtcNow;
        return Results.Ok(result);
    }
    catch { return Results.Ok(Array.Empty<object>()); }
});

app.MapGet("/api/content/by-category", (string? category) =>
    Results.Ok(Array.Empty<object>()));

app.MapGet("/api/cloud/status", () =>
    Results.Ok(new { connected = false, provider = "none", message = "Cloud sync not configured" }));

app.MapGet("/api/tags", (string? path) =>
    Results.Ok(Array.Empty<object>()));

app.MapGet("/api/search/history", (int? limit) =>
    Results.Ok(Array.Empty<object>()));

app.MapGet("/api/diagnostics/estimate", () =>
    Results.Ok(new { estimatedTimeMinutes = 0, estimatedFiles = 0 }));

app.MapGet("/api/export/duplicates", async (string? format) =>
{
    try
    {
        var dupes = await store.QueryExactDuplicateGroups(2);
        if (format == "csv")
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("SHA256,Count,Size,Extension,WastedBytes,Paths");
            foreach (dynamic g in dupes)
            {
                var paths = string.Join("; ", (List<string>)g.paths);
                sb.AppendLine($"{g.sha256},{g.count},{g.sizeBytes},{g.ext},{g.wastedBytes},\"{paths}\"");
            }
            return Results.Text(sb.ToString(), "text/csv");
        }
        return Results.Ok(dupes);
    }
    catch { return Results.Ok(Array.Empty<object>()); }
});

app.MapGet("/api/indexing/config", () =>
    Results.Ok(new { mode = "auto", enabled = true, tieredIndexing = true }));

app.MapGet("/api/archive/inspect", async (string? path) =>
{
    if (string.IsNullOrWhiteSpace(path))
        return Results.BadRequest(new { error = "path required" });
    return Results.Ok(new { path, entries = Array.Empty<object>(), supported = false });
});

// ============================================================
// STARTUP SETTINGS
// ============================================================

app.MapGet("/api/settings/startup", async () =>
{
    var enabled = await store.GetSetting("startOnLogin") ?? "true";
    return Results.Ok(new { enabled = enabled == "true" });
});

app.MapPost("/api/settings/startup", async (HttpContext ctx) =>
{
    JsonElement? body;
    try { body = await ctx.Request.ReadFromJsonAsync<JsonElement>(); }
    catch { return Results.BadRequest(new { error = "Invalid request body" }); }
    var enabled = body?.GetProperty("enabled").GetBoolean() ?? true;
    await store.SetSetting("startOnLogin", enabled ? "true" : "false");
    return Results.Ok(new { enabled });
});

// ============================================================
// SERVE
// ============================================================

app.Urls.Add("http://127.0.0.1:5178");
app.Run();

// ---- Helper ----
static string FormatSize(long bytes)
{
    if (bytes < 1024) return $"{bytes} B";
    if (bytes < 1048576) return $"{bytes / 1024.0:F1} KB";
    if (bytes < 1073741824) return $"{bytes / 1048576.0:F1} MB";
    return $"{bytes / 1073741824.0:F2} GB";
}

// ---- Configuration ----
public class ServiceConfig
{
    public int CpuMaxPercent { get; set; } = 25;
    public int MinUserIdleSeconds { get; set; } = 10;
    public List<Root> Roots { get; set; } = new();
    public List<string> SkipExtensions { get; set; } =
        new() { ".tmp", ".log", ".sys", ".dll", ".exe", ".bin" };
    public class Root { public string Path { get; set; } = ""; }
}

// ---- Progress counters ----
public class SystemSignals
{
    private long _filesScanned;
    private long _filesUpserted;
    private long _filesHashed;
    private long _directoriesVisited;
    private long _errors;
    private int _isRunning;

    public string? Phase { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public bool IsRunning => Interlocked.CompareExchange(ref _isRunning, 0, 0) == 1;
    public long FilesScanned => Interlocked.Read(ref _filesScanned);
    public long FilesUpserted => Interlocked.Read(ref _filesUpserted);
    public long FilesHashed => Interlocked.Read(ref _filesHashed);
    public long DirectoriesVisited => Interlocked.Read(ref _directoriesVisited);
    public long Errors => Interlocked.Read(ref _errors);

    public void SetRunning(bool running) => Interlocked.Exchange(ref _isRunning, running ? 1 : 0);
    public void IncFilesScanned() => Interlocked.Increment(ref _filesScanned);
    public void IncFilesUpserted() => Interlocked.Increment(ref _filesUpserted);
    public void IncFilesHashed() => Interlocked.Increment(ref _filesHashed);
    public void IncDirectoriesVisited() => Interlocked.Increment(ref _directoriesVisited);
    public void IncError() => Interlocked.Increment(ref _errors);

    /// <summary>Seed from last completed scan so UI shows real numbers on startup (not 0).</summary>
    public void Seed(long filesScanned, long filesHashed, long errors, DateTimeOffset? startedAt, DateTimeOffset? completedAt)
    {
        Interlocked.Exchange(ref _filesScanned, filesScanned);
        Interlocked.Exchange(ref _filesHashed, filesHashed);
        Interlocked.Exchange(ref _errors, errors);
        StartedAt = startedAt;
        CompletedAt = completedAt;
        Phase = completedAt.HasValue ? "Completed" : null;
    }

    public void Reset()
    {
        Interlocked.Exchange(ref _filesScanned, 0);
        Interlocked.Exchange(ref _filesUpserted, 0);
        Interlocked.Exchange(ref _filesHashed, 0);
        Interlocked.Exchange(ref _directoriesVisited, 0);
        Interlocked.Exchange(ref _errors, 0);
        Phase = null;
        StartedAt = null;
        CompletedAt = null;
    }
}

// ---- Request DTOs ----
public record FolderRequest(string Path);
public record CpuCapRequest(int MaxPercent);
public record DeleteModeRequest(string Mode);
public record ExplainRequest(string Sha256);
public record NLQueryRequest(string Query);
public record DeletePreflightRequest(List<string> Paths);
public record DeleteSelectedRequest(string? Sha256, string? KeepPath, List<string> DeletePaths);
public record IntelligenceModeRequest(string Mode);
public record ModelSelectRequest(string Name);
public record GamificationEventRequest(string Action, string? Reason = null, int? Count = null, long? Bytes = null);
public record PinRequest(string Pin);
public record PrivacySettingsRequest(bool? StealthMode, int? AutoLockMinutes);
public record ProfileSwitchRequest(string ProfileId);
public record ProfileCreateRequest(string Name, string? BasedOn = null);
public record CourtesyModeRequest(bool? Enabled, int? IdleThresholdSeconds, bool? DetectFullscreen);
public record HiddenFilesRequest(bool Include);
public record TelemetryEventDto(string Kind, string Target, double? DurationMs = null,
    int? Count = null, string? Detail = null, DateTimeOffset? Timestamp = null);

// ---- Deep Insight Types ----

public class DeepInsightCard
{
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Impact { get; set; } = "";
    public string Severity { get; set; } = "info";  // info | suggestion | warning | critical
    public string? ActionLabel { get; set; }
    public string? ActionType { get; set; }          // navigate_dupes | navigate_search | open_folder
    public string? ActionParam { get; set; }
    public List<InsightDataPoint>? DataPoints { get; set; }
}

public class InsightDataPoint
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>
/// Parses power search operators from a search query string.
/// Supports: size:>10MB  ext:.pdf  name:report  path:Documents  age:>30d  type:image
/// </summary>
public static class PowerSearchParser
{
    private static readonly System.Text.RegularExpressions.Regex OperatorRegex = new(
        @"(size|ext|name|path|age|type):([^\s]+)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static List<FilterCondition> Parse(string query, out string remainingText)
    {
        var filters = new List<FilterCondition>();
        var remaining = query;

        var matches = OperatorRegex.Matches(query);
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            remaining = remaining.Replace(match.Value, "").Trim();
            var field = match.Groups[1].Value.ToLower();
            var value = match.Groups[2].Value;

            switch (field)
            {
                case "size":
                    ParseSizeFilter(value, filters);
                    break;
                case "ext":
                    if (!value.StartsWith('.')) value = "." + value;
                    filters.Add(new FilterCondition { Field = "ext", Op = "eq", Value = value });
                    break;
                case "name":
                    filters.Add(new FilterCondition { Field = "name", Op = "like", Value = value });
                    break;
                case "path":
                    filters.Add(new FilterCondition { Field = "path", Op = "like", Value = value });
                    break;
                case "age":
                    ParseAgeFilter(value, filters);
                    break;
                case "type":
                    ParseTypeFilter(value, filters);
                    break;
            }
        }

        remainingText = remaining.Trim();
        return filters;
    }

    private static void ParseSizeFilter(string value, List<FilterCondition> filters)
    {
        var op = "gt";
        if (value.StartsWith('>')) { op = "gt"; value = value[1..]; }
        else if (value.StartsWith('<')) { op = "lt"; value = value[1..]; }

        long bytes = 0;
        var upper = value.ToUpperInvariant();
        if (upper.EndsWith("GB")) { if (double.TryParse(upper[..^2], out var gb)) bytes = (long)(gb * 1073741824); }
        else if (upper.EndsWith("MB")) { if (double.TryParse(upper[..^2], out var mb)) bytes = (long)(mb * 1048576); }
        else if (upper.EndsWith("KB")) { if (double.TryParse(upper[..^2], out var kb)) bytes = (long)(kb * 1024); }
        else if (upper.EndsWith("B")) { if (long.TryParse(upper[..^1], out var b)) bytes = b; }
        else { long.TryParse(value, out bytes); }

        if (bytes > 0)
            filters.Add(new FilterCondition { Field = "size", Op = op, Value = bytes.ToString() });
    }

    private static void ParseAgeFilter(string value, List<FilterCondition> filters)
    {
        var op = "lt_days_ago";
        if (value.StartsWith('>')) { value = value[1..]; }
        else if (value.StartsWith('<')) { value = value[1..]; }

        var upper = value.ToUpperInvariant();
        if (upper.EndsWith("D"))
        {
            if (int.TryParse(upper[..^1], out var days))
                filters.Add(new FilterCondition { Field = "mtime", Op = op, Value = days.ToString() });
        }
        else if (int.TryParse(value, out var d))
        {
            filters.Add(new FilterCondition { Field = "mtime", Op = op, Value = d.ToString() });
        }
    }

    public static void ParseTypeFilter(string value, List<FilterCondition> filters)
    {
        var exts = value.ToLower() switch
        {
            "image" or "images" or "photo" or "photos" =>
                new List<string> { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico", ".heic", ".tiff" },
            "video" or "videos" =>
                new List<string> { ".mp4", ".avi", ".mkv", ".mov", ".wmv", ".flv", ".webm", ".m4v" },
            "audio" or "music" =>
                new List<string> { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".wma", ".m4a", ".opus" },
            "doc" or "docs" or "document" or "documents" =>
                new List<string> { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".rtf" },
            "code" =>
                new List<string> { ".cs", ".py", ".js", ".ts", ".java", ".cpp", ".c", ".go", ".rs", ".rb", ".php" },
            "archive" or "archives" or "zip" =>
                new List<string> { ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2" },
            _ => new List<string>()
        };

        if (exts.Count > 0)
            filters.Add(new FilterCondition { Field = "ext", Op = "in", Values = exts });
    }
}

/// <summary>
/// Detects natural language intent in search queries and converts to FilterConditions.
/// Handles queries like "all video files more than 1 gb", "photos larger than 500mb",
/// "documents from last week", etc. Runs BEFORE FTS5 fallback in the search pipeline.
/// </summary>
public static class NaturalLanguageSearchParser
{
    // ── File type synonyms → canonical type name for PowerSearchParser.ParseTypeFilter ──
    private static readonly Dictionary<string, string> TypeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        { "video", "video" }, { "videos", "video" }, { "movie", "video" }, { "movies", "video" },
        { "film", "video" }, { "films", "video" }, { "clip", "video" }, { "clips", "video" },
        { "recording", "video" }, { "recordings", "video" },
        // Image
        { "image", "image" }, { "images", "image" }, { "photo", "image" }, { "photos", "image" },
        { "picture", "image" }, { "pictures", "image" }, { "screenshot", "image" }, { "screenshots", "image" },
        { "wallpaper", "image" }, { "wallpapers", "image" },
        // Audio
        { "audio", "audio" }, { "music", "audio" }, { "song", "audio" }, { "songs", "audio" },
        { "sound", "audio" }, { "sounds", "audio" }, { "podcast", "audio" }, { "podcasts", "audio" },
        { "track", "audio" }, { "tracks", "audio" },
        // Document
        { "document", "document" }, { "documents", "document" }, { "doc", "document" }, { "docs", "document" },
        { "pdf", "document" }, { "pdfs", "document" }, { "spreadsheet", "document" }, { "spreadsheets", "document" },
        { "presentation", "document" }, { "presentations", "document" }, { "report", "document" }, { "reports", "document" },
        // Code
        { "code", "code" }, { "script", "code" }, { "scripts", "code" }, { "source", "code" },
        { "program", "code" }, { "programs", "code" },
        // Archive
        { "archive", "archive" }, { "archives", "archive" }, { "zip", "archive" }, { "zips", "archive" },
        { "compressed", "archive" }, { "backup", "archive" }, { "backups", "archive" },
    };

    // Filler words to strip from queries to avoid false FTS5 hits
    private static readonly HashSet<string> FillerWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "all", "find", "show", "list", "get", "search", "display", "give", "me", "my",
        "the", "a", "an", "with", "that", "are", "is", "of", "for", "and", "or",
        "files", "file", "items", "item", "every", "each", "any", "please", "can", "you",
        "which", "than", "more", "less", "from", "to", "in", "on", "at", "by",
        "larger", "bigger", "smaller", "over", "under", "above", "below", "between",
        "greater", "exceeding", "least", "most"
    };

    // ── Size comparison patterns ──

    private static readonly Regex SizeGtPattern = new(
        @"(?:more\s+than|larger\s+than|bigger\s+than|over|above|exceeding|greater\s+than|at\s+least|>=?)\s*(\d+(?:\.\d+)?)\s*(gb|mb|kb|tb|bytes?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SizeLtPattern = new(
        @"(?:less\s+than|smaller\s+than|under|below|at\s+most|<=?)\s*(\d+(?:\.\d+)?)\s*(gb|mb|kb|tb|bytes?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Standalone size like "1gb" or "500mb" (defaults to "greater than")
    private static readonly Regex StandaloneSizePattern = new(
        @"\b(\d+(?:\.\d+)?)\s*(gb|mb|kb|tb)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ── Age / date patterns ──

    private static readonly Regex AgeOlderPattern = new(
        @"(?:older\s+than|modified\s+(?:more\s+than|over)\s*)\s*(\d+)\s*(days?|weeks?|months?|years?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AgeNewerPattern = new(
        @"(?:newer\s+than|within\s+(?:the\s+)?(?:last\s+)?|from\s+(?:the\s+)?last\s*|last\s+|recent\s+|past\s+)(\d+)\s*(days?|weeks?|months?|years?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Attempt to parse natural language search query into structured FilterConditions.
    /// Returns empty list if no structured intent detected (will fall through to FTS5).
    /// </summary>
    public static List<FilterCondition> Parse(string query)
    {
        var filters = new List<FilterCondition>();

        // 1. Detect file type intent
        DetectTypeIntent(query, filters);

        // 2. Detect size intent
        DetectSizeIntent(query, filters);

        // 3. Detect age/date intent
        DetectAgeIntent(query, filters);

        return filters;
    }

    private static void DetectTypeIntent(string query, List<FilterCondition> filters)
    {
        // Tokenize and check each word against type keywords
        var words = query.Split(new[] { ' ', '\t', ',', ';', '.' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var word in words)
        {
            var clean = word.TrimEnd('.', ',', ';', '!', '?', ':');
            if (TypeKeywords.TryGetValue(clean, out var typeCategory))
            {
                PowerSearchParser.ParseTypeFilter(typeCategory, filters);
                return; // one type per query
            }
        }
    }

    private static void DetectSizeIntent(string query, List<FilterCondition> filters)
    {
        // "more than 1 gb", "larger than 500mb", "over 2gb", etc.
        var match = SizeGtPattern.Match(query);
        if (match.Success)
        {
            var bytes = ConvertToBytes(match.Groups[1].Value, match.Groups[2].Value);
            if (bytes > 0)
                filters.Add(new FilterCondition { Field = "size", Op = "gt", Value = bytes.ToString() });
            return;
        }

        // "less than 100mb", "smaller than 1gb", "under 50kb", etc.
        match = SizeLtPattern.Match(query);
        if (match.Success)
        {
            var bytes = ConvertToBytes(match.Groups[1].Value, match.Groups[2].Value);
            if (bytes > 0)
                filters.Add(new FilterCondition { Field = "size", Op = "lt", Value = bytes.ToString() });
            return;
        }

        // Standalone "1gb", "500mb" — only use if we already detected a type (avoids false positives)
        if (filters.Count > 0)
        {
            match = StandaloneSizePattern.Match(query);
            if (match.Success)
            {
                var bytes = ConvertToBytes(match.Groups[1].Value, match.Groups[2].Value);
                if (bytes > 0)
                    filters.Add(new FilterCondition { Field = "size", Op = "gt", Value = bytes.ToString() });
            }
        }
    }

    private static void DetectAgeIntent(string query, List<FilterCondition> filters)
    {
        var match = AgeOlderPattern.Match(query);
        if (match.Success)
        {
            var days = ConvertToDays(int.Parse(match.Groups[1].Value), match.Groups[2].Value);
            if (days > 0)
                filters.Add(new FilterCondition { Field = "mtime", Op = "lt_days_ago", Value = days.ToString() });
            return;
        }

        match = AgeNewerPattern.Match(query);
        if (match.Success)
        {
            var days = ConvertToDays(int.Parse(match.Groups[1].Value), match.Groups[2].Value);
            if (days > 0)
                filters.Add(new FilterCondition { Field = "mtime", Op = "lt_days_ago", Value = days.ToString() });
        }
    }

    private static long ConvertToBytes(string numberStr, string unit)
    {
        if (!double.TryParse(numberStr, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number)) return 0;

        return unit.ToUpperInvariant().TrimEnd('S') switch // "bytes" → "BYTE"
        {
            "TB" => (long)(number * 1099511627776),
            "GB" => (long)(number * 1073741824),
            "MB" => (long)(number * 1048576),
            "KB" => (long)(number * 1024),
            "BYTE" or "B" => (long)number,
            _ => (long)number
        };
    }

    private static int ConvertToDays(int value, string unit)
    {
        return unit.ToLowerInvariant().TrimEnd('s') switch
        {
            "day" => value,
            "week" => value * 7,
            "month" => value * 30,
            "year" => value * 365,
            _ => 0
        };
    }
}
