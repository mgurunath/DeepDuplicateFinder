using DeepDupService.Intelligence;
using Jds.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;

public class ScanOptions
{
    public bool DeepScan { get; set; } = true;
    public bool SkipSmallFiles { get; set; } = false;
    public long SmallFileThreshold { get; set; } = 64 * 1024; // 64KB
}

public record WatcherMetrics(
    bool IsWatching,
    List<string> WatchedRoots,
    int QueueDepth,
    long RawEventsObserved,
    long EventsQueued,
    long EventsProcessed,
    long EventsDropped,
    object[] RecentEvents,
    DateTimeOffset? LastEventTime
);

public enum SchedulerState
{
    Idle,
    Running,
    LowImpact,
    CourtesyPaused,
    BatteryProtected,
    Paused,
    Deferred,
    Monitoring,
    Error
}

public class IndexWorker : BackgroundService
{
    private readonly ILogger<IndexWorker> _log;
    private readonly ServiceConfig _cfg;
    private readonly Store _store;
    private readonly Hashing _hash;
    private readonly CpuGovernor _cpu;
    private readonly SystemSignals _sig;
    private readonly TieredIndexConfig _tiered;
    private readonly ContentAnalyzer _contentAnalyzer;
    private readonly NearDuplicateDetector _nearDupeDetector;
    private readonly AdaptiveIntelligence _adaptive;

    private readonly ConcurrentQueue<string> _queue = new();
    private const int MaxWatcherQueueSize = 100_000;
    private readonly List<FileSystemWatcher> _watchers = new();

    private CancellationTokenSource? _scanCts;
    private readonly ManualResetEventSlim _scanRequested = new(false); // only scan on demand (or first run)

    private volatile int _runtimeCpuMax; // 0 = use config default
    private ScanOptions _currentScanOptions = new();

    // Hidden files policy
    private volatile bool _includeHiddenFiles = false;

    // Concurrency control based on CPU slider — default higher for I/O-bound work
    private volatile int _scanConcurrency = 4;

    // A4: Scheduler state tracking
    public SchedulerState CurrentSchedulerState { get; private set; } = SchedulerState.Idle;

    // A6: Watcher metrics
    private long _rawEventsObserved;
    private long _eventsQueued;
    private long _eventsProcessed;
    private long _eventsDropped;
    private DateTimeOffset? _lastEventTime;
    private readonly ConcurrentQueue<object> _recentEvents = new();
    private const int MaxRecentEvents = 20;

    // DS-MEM: Maximum file size for content extraction (500 MB)
    private const long MaxContentExtractionBytes = 500 * 1024 * 1024;
    // DS-MEM: Memory pressure threshold — pause if working set exceeds this
    private const long MemoryPressureThresholdMB = 800;

    // DS-PERM-002: Maximum retries for locked files (antivirus/endpoint protection)
    private const int MaxFileRetries = 2;

    public IndexWorker(ILogger<IndexWorker> log,
                       IOptions<ServiceConfig> cfg,
                       Store store,
                       Hashing hash,
                       CpuGovernor cpu,
                       SystemSignals sig,
                       TieredIndexConfig tiered,
                       ContentAnalyzer contentAnalyzer,
                       NearDuplicateDetector nearDupeDetector,
                       AdaptiveIntelligence adaptive)
    {
        _log = log;
        _cfg = cfg.Value;
        _store = store;
        _hash = hash;
        _cpu = cpu;
        _sig = sig;
        _tiered = tiered;
        _contentAnalyzer = contentAnalyzer;
        _nearDupeDetector = nearDupeDetector;
        _adaptive = adaptive;
    }

    /// <summary>Called by HTTP POST /api/scan/start to trigger a new scan.</summary>
    public void RequestScan(ScanOptions? options = null)
    {
        _currentScanOptions = options ?? new ScanOptions();
        _scanRequested.Set();
    }

    /// <summary>Called by HTTP POST /api/scan/stop to cancel the current scan.</summary>
    public void RequestStop()
    {
        CurrentSchedulerState = SchedulerState.Paused;
        _scanCts?.Cancel();
    }

    /// <summary>Update CPU cap at runtime from settings endpoint.</summary>
    public void UpdateCpuCap(int newMax)
    {
        _runtimeCpuMax = Math.Clamp(newMax, 5, 95);
        // Scale concurrency: higher base for I/O-bound work
        // 5-25% → 2 threads, 25-50% → 4, 50-75% → 8, 75-95% → 16
        _scanConcurrency = newMax switch
        {
            <= 25 => 2,
            <= 50 => 4,
            <= 75 => 8,
            _ => 16
        };
        _log.LogInformation("CPU cap updated to {Max}%, concurrency set to {Concurrency}", newMax, _scanConcurrency);
    }

    /// <summary>Update hidden files policy.</summary>
    public void UpdateHiddenFilesPolicy(bool include)
    {
        _includeHiddenFiles = include;
        _log.LogInformation("Hidden files policy: {Policy}", include ? "Include" : "Exclude");
    }

    // A6: Watcher metrics snapshot
    public WatcherMetrics GetWatcherStatus() => new(
        IsWatching: _watchers.Count > 0,
        WatchedRoots: _watchers.Select(w => w.Path).ToList(),
        QueueDepth: _queue.Count,
        RawEventsObserved: Interlocked.Read(ref _rawEventsObserved),
        EventsQueued: Interlocked.Read(ref _eventsQueued),
        EventsProcessed: Interlocked.Read(ref _eventsProcessed),
        EventsDropped: Interlocked.Read(ref _eventsDropped),
        RecentEvents: _recentEvents.ToArray(),
        LastEventTime: _lastEventTime
    );

    /// <summary>Rebuild watchers with new root list (called after folder add/remove).</summary>
    public void UpdateRoots(List<string> newRoots)
    {
        SetupWatchers(newRoots);
    }

    private int EffectiveCpuMax => _runtimeCpuMax > 0 ? _runtimeCpuMax : _cfg.CpuMaxPercent;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // ── Yield immediately so the web host finishes startup ──
        // Per FSD: scanning is a background operation that must NOT block API readiness.
        await Task.Yield();

        await _store.Init();
        SetLowPriority();

        // A2: Auto-discover user profile folders if no roots configured
        var existingRoots = await _store.GetRoots();
        if (existingRoots.Count == 0 && (_cfg.Roots == null || _cfg.Roots.Count == 0))
        {
            var disabledPaths = await _store.GetDisabledFolderPaths();
            var discovered = new List<string>();
            foreach (var lib in Jds.Core.TieredIndexConfig.LibraryPaths)
            {
                if (string.IsNullOrEmpty(lib) || !Directory.Exists(lib)) continue;
                var canonical = Path.GetFullPath(lib);
                if (disabledPaths.Any(d => string.Equals(d, canonical, StringComparison.OrdinalIgnoreCase))) continue;
                // DS-ENV-001: Skip paths outside current user's profile scope
                if (!IsWithinUserScope(canonical)) continue;
                await _store.AddRoot(canonical);
                var displayName = Path.GetFileName(canonical);
                if (string.IsNullOrEmpty(displayName)) displayName = canonical;
                await _store.UpsertFolderCoverage(canonical, displayName, 1, "auto");
                discovered.Add(canonical);
            }
            if (discovered.Count > 0)
            {
                _log.LogInformation("Auto-discovered {Count} user profile folders for Stage 1 indexing: {Paths}",
                    discovered.Count, string.Join(", ", discovered.Select(Path.GetFileName)));
            }
        }

        // Load roots from DB (seeded from config on first run)
        var roots = await _store.GetRoots();
        if (roots.Count == 0 && _cfg.Roots.Count > 0)
        {
            await _store.SeedRootsIfEmpty(_cfg.Roots.Select(r => r.Path).ToList());
            roots = await _store.GetRoots();
        }

        if (roots.Count == 0)
        {
            _log.LogWarning("No roots configured. Add folders via the UI or config.");
        }

        // Load runtime settings from DB
        var savedCpu = await _store.GetSetting("cpuMaxPercent");
        if (savedCpu != null && int.TryParse(savedCpu, out var cpu))
        {
            _runtimeCpuMax = cpu;
            UpdateCpuCap(cpu); // Also sets concurrency
        }

        var savedCourtesy = await _store.GetSetting("courtesyMode");
        if (savedCourtesy != null)
            _cpu.CourtesyMode = savedCourtesy == "true";

        var savedHidden = await _store.GetSetting("includeHiddenFiles");
        if (savedHidden != null)
            _includeHiddenFiles = savedHidden == "true";

        _log.LogInformation("DeepDupService ready. CPU cap {Cap}% | Courtesy {Courtesy} | Hidden {Hidden} | Roots: {Roots}",
            EffectiveCpuMax, _cpu.CourtesyMode ? "ON" : "OFF", _includeHiddenFiles ? "Include" : "Exclude",
            string.Join(", ", roots));

        SetupWatchers(roots);

        // Auto-scan on first run (empty DB) OR if last scan was interrupted (crash recovery).
        var fileCount = await _store.GetIndexedFileCount();
        if (fileCount == 0 && roots.Count > 0)
        {
            _log.LogInformation("First run detected (empty DB) — triggering initial scan");
            _scanRequested.Set();
        }
        else
        {
            // Seed signals from last completed scan so UI shows real numbers, not 0
            var lastScan = await _store.GetLastCompletedScan();
            if (lastScan.HasValue)
            {
                var ls = lastScan.Value;
                DateTimeOffset? startedAt = null, completedAt = null;
                if (ls.StartedAt != null && DateTimeOffset.TryParse(ls.StartedAt, out var sa)) startedAt = sa;
                if (ls.CompletedAt != null && DateTimeOffset.TryParse(ls.CompletedAt, out var ca)) completedAt = ca;
                _sig.Seed(ls.FilesScanned, ls.FilesHashed, ls.Errors, startedAt, completedAt);
            }

            // Auto-resume: if the last scan_run was interrupted (started but never completed),
            // automatically restart the scan instead of waiting for the user to click "Scan"
            var hasIncomplete = await _store.HasIncompleteScan();
            if (hasIncomplete && roots.Count > 0)
            {
                _log.LogInformation("Incomplete scan detected from previous run — auto-resuming scan");
                _scanRequested.Set();
            }
            else
            {
                _log.LogInformation("DB has {Files:N0} indexed files — ready (watchers active, scan on demand)", fileCount);
            }
        }

        // Main loop: wait for scan requests
        while (!stop.IsCancellationRequested)
        {
            try
            {
                _scanRequested.Wait(stop);
            }
            catch (OperationCanceledException) { break; }

            _scanRequested.Reset();
            await RunMultiPassScanAsync(stop);
            await ProcessQueueAsync(stop);
        }
    }

    /// <summary>
    /// Multi-pass scan — fully optimised pipeline:
    /// Pass 1 (Catalog): Parallel enumeration → batched DB writes
    /// Pass 2 (Hash):    Producer-consumer with batched DB writes, skip-unchanged, adaptive concurrency
    /// Pass 3 (Deep):    Content analysis — FTS5 text indexing + perceptual hashing
    /// Pass 4 (Refine):  Near-duplicate grouping
    /// Pass 5 (Blocks):  Block hashing ONLY for files with duplicate SHA-256 (deferred from Pass 2)
    /// </summary>
    private async Task RunMultiPassScanAsync(CancellationToken serviceStopping)
    {
        _scanCts = CancellationTokenSource.CreateLinkedTokenSource(serviceStopping);
        var ct = _scanCts.Token;

        var roots = await _store.GetRoots();
        if (roots.Count == 0) { _log.LogWarning("No roots to scan."); return; }

        var sortedRoots = roots
            .OrderBy(r => TieredIndexConfig.ClassifyFolder(r))
            .ToList();

        var runId = await _store.StartScanRun();
        _sig.Reset();
        _sig.SetRunning(true);
        CurrentSchedulerState = SchedulerState.Running;
        var sw = Stopwatch.StartNew();

        // Adaptive concurrency: use ProcessorCount for I/O-bound work, clamped by user CPU cap
        var ioConcurrency = Math.Max(4, Math.Min(Environment.ProcessorCount, _scanConcurrency * 2));

        try
        {
            // DS-SCH-007: Deferred scheduling — wait until scheduled window if applicable
            if (IsDeferredTime())
            {
                CurrentSchedulerState = SchedulerState.Deferred;
                _log.LogInformation("Scan deferred — outside scheduled hours");
                while (IsDeferredTime() && !ct.IsCancellationRequested)
                {
                    await Task.Delay(60_000, ct); // Re-check every minute
                }
                if (ct.IsCancellationRequested) return;
                CurrentSchedulerState = SchedulerState.Running;
            }

            // DS-DISK-002: Disk pressure check — pause if disk < 5% free
            if (IsDiskPressure())
            {
                _log.LogWarning("Low disk space detected — throttling indexing");
                CurrentSchedulerState = SchedulerState.Paused;
                while (IsDiskPressure() && !ct.IsCancellationRequested)
                {
                    await Task.Delay(30_000, ct); // Re-check every 30 seconds
                }
                if (ct.IsCancellationRequested) return;
                CurrentSchedulerState = SchedulerState.Running;
            }

            // A3: Initialize folder_coverage for each root before scanning
            foreach (var root in sortedRoots)
            {
                var displayName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar));
                if (string.IsNullOrEmpty(displayName)) displayName = root;
                var stage = Jds.Core.TieredIndexConfig.ClassifyFolder(root) switch
                {
                    Jds.Core.TieredIndexConfig.FolderPriority.Library => 1,
                    Jds.Core.TieredIndexConfig.FolderPriority.UserData => 2,
                    _ => 3
                };
                await _store.UpsertFolderCoverage(root, displayName, stage, "manual");
                await _store.UpdateFolderStatus(root, "cataloging");
            }

            // ═══════════════════════════════════════════════════════
            // PASS 1: INCREMENTAL CATALOG
            //   1. Load known paths+mtimes from DB (fast single query)
            //   2. Enumerate disk — skip files already in DB with same mtime
            //   3. Only upsert NEW or CHANGED files (typically <1% on rescan)
            //   4. Delete stale DB entries for files no longer on disk
            // ═══════════════════════════════════════════════════════
            _sig.Phase = "Pass 1: Cataloging";
            _log.LogInformation("═══ Pass 1: Incremental Catalog ═══");

            // Step 1: Load known files index from DB
            var knownFiles = await _store.GetKnownFilesIndex();
            var knownCount = knownFiles.Count;
            _log.LogInformation("  DB has {Known:N0} known files, checking disk for changes...", knownCount);

            const int CatalogBatchSize = 2000;
            var dirsTracked = new ConcurrentDictionary<string, byte>();
            var seenPaths = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            long newOrChanged = 0;

            // A3: Per-root file counts for folder_coverage tracking
            var rootFileCounts = new ConcurrentDictionary<string, (long total, long indexed, long sizeBytes)>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in sortedRoots) rootFileCounts[r] = (0, 0, 0);
            long rootUpdateCounter = 0;

            var catalogChannel = Channel.CreateBounded<(string Path, long Size, DateTime MtimeUtc)>(
                new BoundedChannelOptions(8000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

            var consumerTask = Task.Run(async () =>
            {
                var batch = new List<(string Path, long Size, DateTime MtimeUtc)>(CatalogBatchSize);
                long flushed = 0;
                await foreach (var item in catalogChannel.Reader.ReadAllAsync(ct))
                {
                    batch.Add(item);
                    if (batch.Count >= CatalogBatchSize)
                    {
                        await _store.UpsertCatalogBatch(batch);
                        flushed += batch.Count;
                        batch.Clear();
                        Console.Write($"  {flushed:N0}({sw.Elapsed.TotalSeconds:N1}s)...");
                    }
                }
                if (batch.Count > 0)
                {
                    await _store.UpsertCatalogBatch(batch);
                    flushed += batch.Count;
                }
                Interlocked.Exchange(ref newOrChanged, flushed);
            }, ct);

            var producerTasks = sortedRoots
                .Where(Directory.Exists)
                .Select(root => Task.Run(async () =>
                {
                    _log.LogInformation("  Scanning {Root}", root);
                    try
                    {
                        foreach (var f in EnumerateFilesSafe(root))
                        {
                            ct.ThrowIfCancellationRequested();
                            _sig.IncFilesScanned();
                            seenPaths.TryAdd(f, 0);

                            var dir = Path.GetDirectoryName(f);
                            if (dir != null && dirsTracked.TryAdd(dir, 0)) _sig.IncDirectoriesVisited();

                            try
                            {
                                var fi = new FileInfo(f);

                                // A3: Track per-root file counts
                                var attrRoot = AttributeToRoot(f, sortedRoots) ?? root;
                                rootFileCounts.AddOrUpdate(attrRoot,
                                    (1, 0, fi.Length),
                                    (_, prev) => (prev.total + 1, prev.indexed, prev.sizeBytes + fi.Length));

                                // A3: Batch-update folder_coverage every 500 files
                                if (Interlocked.Increment(ref rootUpdateCounter) % 500 == 0)
                                {
                                    foreach (var kvp in rootFileCounts)
                                    {
                                        var counts = kvp.Value;
                                        await _store.UpdateFolderCounts(kvp.Key,
                                            (int)counts.total, (int)counts.indexed, 0, counts.sizeBytes);
                                    }
                                }

                                // Skip if file is already in DB with same mtime (unchanged)
                                if (knownFiles.TryGetValue(f, out var dbMtime) && fi.LastWriteTimeUtc.Ticks == dbMtime)
                                    continue; // ← THIS is the key optimisation: skip unchanged files

                                await catalogChannel.Writer.WriteAsync((f, fi.Length, fi.LastWriteTimeUtc), ct);
                            }
                            catch (OperationCanceledException) { throw; }
                            catch { /* skip files we can't stat */ }
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (UnauthorizedAccessException ex)
                    {
                        _log.LogWarning("Root inaccessible (access denied): {Root} — {Msg}", root, ex.Message);
                        await _store.SetFolderError(root, ex.Message);
                    }
                    catch (DirectoryNotFoundException ex)
                    {
                        _log.LogWarning("Root not found: {Root} — {Msg}", root, ex.Message);
                        await _store.SetFolderError(root, ex.Message);
                    }
                }, ct))
                .ToArray();

            await Task.WhenAll(producerTasks);
            catalogChannel.Writer.Complete();
            await consumerTask;

            // A3: Final update of per-root file counts after Pass 1
            foreach (var kvp in rootFileCounts)
            {
                var counts = kvp.Value;
                await _store.UpdateFolderCounts(kvp.Key,
                    (int)counts.total, (int)counts.indexed, 0, counts.sizeBytes);
            }

            // Step 4: Remove stale DB entries (files deleted from disk since last scan)
            var staleFiles = new List<string>();
            foreach (var knownPath in knownFiles.Keys)
            {
                if (!seenPaths.ContainsKey(knownPath))
                    staleFiles.Add(knownPath);
            }
            if (staleFiles.Count > 0)
            {
                const int DeleteBatch = 2000;
                for (int i = 0; i < staleFiles.Count; i += DeleteBatch)
                {
                    var chunk = staleFiles.GetRange(i, Math.Min(DeleteBatch, staleFiles.Count - i));
                    await _store.DeleteBatch(chunk);
                }
                _log.LogInformation("  Pruned {Stale:N0} stale DB entries (files deleted from disk)", staleFiles.Count);
            }

            Console.WriteLine(); // end inline progress line
            var pass1Ms = sw.Elapsed.TotalMilliseconds;
            var totalCataloged = _sig.FilesScanned;
            _adaptive.RecordPassMetrics(1, pass1Ms, (int)totalCataloged, (int)_sig.Errors);
            _log.LogInformation("Pass 1 complete: {Total:N0} files on disk, {New:N0} new/changed, {Dirs:N0} dirs in {Sec:N1}s",
                totalCataloged, newOrChanged, dirsTracked.Count, sw.Elapsed.TotalSeconds);

            // Free the large lookup dictionaries — no longer needed
            knownFiles = null!;

            // ═══════════════════════════════════════════════════════
            // PASS 2: HASH — Producer-consumer, batched DB writes
            //   No mtime re-check needed: Pass 1 already reset sha256 for changed files.
            //   Only files with sha256='' need hashing (new + changed).
            // ═══════════════════════════════════════════════════════
            _sig.Phase = "Pass 2: Hashing";
            _log.LogInformation("═══ Pass 2: SHA-256 Hashing — concurrency {Conc} ═══", ioConcurrency);

            // A3: Set all roots to hashing status
            foreach (var root in sortedRoots)
                await _store.UpdateFolderStatus(root, "hashing");

            var rootHashCounts = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in sortedRoots) rootHashCounts[r] = 0;

            // Get files that need hashing (new files + files whose mtime changed → sha256 was reset by Pass 1)
            var toHash = (await _store.GetUnhashedFiles(500_000)).Select(u => u.Path).ToList();
            var skippedCount = totalCataloged - toHash.Count;
            if (skippedCount > 0)
                _log.LogInformation("  Skipping {Skipped:N0} already-hashed unchanged files, hashing {ToHash:N0}",
                    skippedCount, toHash.Count);

            // Hash producer-consumer pipeline
            const int HashBatchSize = 200;
            long hashCount = 0;
            long cpuCheckCounter = 0;

            var hashChannel = Channel.CreateBounded<(string Path, long Size, DateTime MtimeUtc, string Sha256)>(
                new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

            // ── DB Writer Consumer: batches hash results and flushes to SQLite ──
            var hashWriterTask = Task.Run(async () =>
            {
                var batch = new List<(string Path, long Size, DateTime MtimeUtc, string Sha256)>(HashBatchSize);
                await foreach (var item in hashChannel.Reader.ReadAllAsync(ct))
                {
                    batch.Add(item);
                    if (batch.Count >= HashBatchSize)
                    {
                        await _store.UpsertHashBatch(batch);
                        batch.Clear();
                    }
                }
                if (batch.Count > 0) await _store.UpsertHashBatch(batch);
            }, ct);

            // ── Hash Workers: parallel file readers ──
            var hashSemaphore = new SemaphoreSlim(ioConcurrency);
            var hashTasks = new List<Task>(toHash.Count);

            foreach (var path in toHash)
            {
                ct.ThrowIfCancellationRequested();

                await hashSemaphore.WaitAsync(ct);
                hashTasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        // CPU governor every 50 files instead of every file
                        if (Interlocked.Increment(ref cpuCheckCounter) % 50 == 0)
                        {
                            await _cpu.WaitForBelowAsync(EffectiveCpuMax, ct);

                            // A4: Update scheduler state based on CpuGovernor status
                            var cpuStatus = _cpu.GetStatus(EffectiveCpuMax);
                            if (IsOnBattery())
                            {
                                CurrentSchedulerState = SchedulerState.BatteryProtected;
                                await Task.Delay(5000, ct);
                            }
                            else if (cpuStatus.FullscreenDetected)
                                CurrentSchedulerState = SchedulerState.CourtesyPaused;
                            else if (!cpuStatus.IsUserIdle)
                                CurrentSchedulerState = SchedulerState.LowImpact;
                            else
                                CurrentSchedulerState = SchedulerState.Running;

                            // DS-MEM-001: Memory pressure — pause briefly if working set too high
                            if (IsMemoryPressure())
                            {
                                _log.LogInformation("Memory pressure detected ({MB:N0} MB), throttling...",
                                    Environment.WorkingSet / 1048576);
                                await Task.Delay(2000, ct);
                                GC.Collect(2, GCCollectionMode.Optimized, false);
                            }
                        }

                        var fi = new FileInfo(path);
                        if (!fi.Exists) return; // File.Exists + FileInfo = 2 I/O calls; just use FileInfo

                        var ext = Path.GetExtension(path).ToLowerInvariant();
                        if (_cfg.SkipExtensions.Contains(ext)) return;
                        if (fi.Length == 0) return;
                        if (_currentScanOptions.SkipSmallFiles && fi.Length < _currentScanOptions.SmallFileThreshold) return;

                        // DS-PERM-003: EFS encrypted files — catalog metadata only, skip content hashing
                        if (IsFileEncrypted(path))
                        {
                            await hashChannel.Writer.WriteAsync((path, fi.Length, fi.LastWriteTimeUtc, "EFS-ENCRYPTED"), ct);
                            Interlocked.Increment(ref hashCount);
                            _sig.IncFilesHashed();
                            var encRoot = AttributeToRoot(path, sortedRoots);
                            if (encRoot != null)
                                rootHashCounts.AddOrUpdate(encRoot, 1, (_, prev) => prev + 1);
                            return;
                        }

                        var sha = await _hash.Sha256Async(path, ct);
                        await hashChannel.Writer.WriteAsync((path, fi.Length, fi.LastWriteTimeUtc, sha), ct);

                        var count = Interlocked.Increment(ref hashCount);
                        _sig.IncFilesHashed();

                        // A3: Track per-root hash counts
                        var hashRoot = AttributeToRoot(path, sortedRoots);
                        if (hashRoot != null)
                            rootHashCounts.AddOrUpdate(hashRoot, 1, (_, prev) => prev + 1);

                        if (count % 5000 == 0)
                            Console.Write($"  {count:N0}({sw.Elapsed.TotalSeconds:N1}s)...");
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (UnauthorizedAccessException ex)
                    {
                        _sig.IncError();
                        _log.LogWarning("Hash access denied on {Path}: {Msg}", path, ex.Message);
                        var errorRoot = AttributeToRoot(path, sortedRoots);
                        if (errorRoot != null)
                            await _store.SetFolderError(errorRoot, ex.Message);
                    }
                    catch (DirectoryNotFoundException ex)
                    {
                        _sig.IncError();
                        _log.LogWarning("Hash directory not found for {Path}: {Msg}", path, ex.Message);
                        var errorRoot = AttributeToRoot(path, sortedRoots);
                        if (errorRoot != null)
                            await _store.SetFolderError(errorRoot, ex.Message);
                    }
                    catch (Exception ex)
                    {
                        _sig.IncError();
                        if (Interlocked.Read(ref hashCount) % 1000 == 0) // don't spam logs
                            _log.LogWarning("Hash error on {Path}: {Msg}", path, ex.Message);
                    }
                    finally
                    {
                        hashSemaphore.Release();
                    }
                }, ct));
            }

            await Task.WhenAll(hashTasks);
            hashChannel.Writer.Complete();
            await hashWriterTask;

            Console.WriteLine(); // end inline progress line
            var pass2Ms = sw.Elapsed.TotalMilliseconds - pass1Ms;
            var hashRate = hashCount > 0 ? hashCount / (pass2Ms / 1000.0) : 0;
            _adaptive.RecordPassMetrics(2, pass2Ms, (int)hashCount, (int)_sig.Errors);
            _log.LogInformation("Pass 2 complete: {Hashed:N0} files hashed at {Rate:N0}/sec in {Sec:N1}s",
                hashCount, hashRate, sw.Elapsed.TotalSeconds);

            // A3: Update per-root hash counts after Pass 2
            foreach (var kvp in rootHashCounts)
            {
                if (rootFileCounts.TryGetValue(kvp.Key, out var counts))
                {
                    await _store.UpdateFolderCounts(kvp.Key,
                        (int)counts.total, (int)counts.indexed, (int)kvp.Value, counts.sizeBytes);
                }
            }

            // ═══════════════════════════════════════════════════════
            // PASS 3: DEEP — Content analysis (FTS5 + perceptual hashing)
            // ═══════════════════════════════════════════════════════
            if (_currentScanOptions.DeepScan)
            {
                _sig.Phase = "Pass 3: Content Analysis";
                _log.LogInformation("═══ Pass 3: Deep Content Analysis — concurrency {Conc} ═══", ioConcurrency);

                long contentCount = 0;
                var contentSemaphore = new SemaphoreSlim(ioConcurrency);
                var contentTasks = new List<Task>();

                // Only process files that weren't already content-indexed
                // (use the unhashed set from this run as proxy for "new" files)
                var filesToAnalyze = toHash; // only newly hashed files need content analysis

                foreach (var path in filesToAnalyze)
                {
                    ct.ThrowIfCancellationRequested();

                    await contentSemaphore.WaitAsync(ct);
                    contentTasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            if (Interlocked.Increment(ref cpuCheckCounter) % 50 == 0)
                                await _cpu.WaitForBelowAsync(EffectiveCpuMax, ct);

                            var ext = Path.GetExtension(path).ToLowerInvariant();
                            if (!File.Exists(path)) return;
                            var fi = new FileInfo(path);

                            // Content indexing for text-based files (FTS5)
                            if (IsTextBasedFile(ext) && fi.Length <= 2_000_000)
                            {
                                var fileId = await _store.GetFileId(path);
                                if (fileId > 0)
                                {
                                    var content = await File.ReadAllTextAsync(path, ct);
                                    if (!string.IsNullOrWhiteSpace(content))
                                    {
                                        await _store.IndexFileContent(fileId, path, Path.GetFileName(path), content);
                                        Interlocked.Increment(ref contentCount);
                                    }
                                }
                            }

                            // Perceptual hash for images
                            var category = ContentAnalyzer.Classify(ext);
                            if (category == ContentAnalyzer.ContentCategory.Image && fi.Length > 64)
                            {
                                var phash = await ContentAnalyzer.ComputePerceptualHashAsync(path, ct);
                                if (phash != null)
                                    await _store.SetPerceptualHash(path, phash);
                            }

                            // Video fingerprinting — extract frame hashes via FFmpeg
                            if (category == ContentAnalyzer.ContentCategory.Video && fi.Length > 1_048_576) // > 1 MB
                            {
                                if (!await _store.HasVideoFrameHashes(path))
                                {
                                    var frameHashes = await Jds.Core.VideoFingerprinter.ExtractFrameHashesAsync(path, intervalSec: 4, ct: ct);
                                    if (frameHashes.Count > 0)
                                    {
                                        await _store.SaveVideoFrameHashes(path, frameHashes);
                                        Interlocked.Increment(ref contentCount);
                                    }
                                }
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { /* swallow per-file content errors */ }
                        finally
                        {
                            contentSemaphore.Release();
                        }
                    }, ct));
                }

                await Task.WhenAll(contentTasks);

                var pass3Ms = sw.Elapsed.TotalMilliseconds - pass1Ms - pass2Ms;
                _adaptive.RecordPassMetrics(3, pass3Ms, (int)contentCount, (int)_sig.Errors);
                _log.LogInformation("Pass 3 complete: {Content:N0} files content-indexed in {Sec:N1}s",
                    contentCount, sw.Elapsed.TotalSeconds);
            }

            // ═══════════════════════════════════════════════════════
            // PASS 4: REFINE — Near-duplicate grouping
            // ═══════════════════════════════════════════════════════
            if (_currentScanOptions.DeepScan)
            {
                _sig.Phase = "Pass 4: Near-Duplicate Detection";
                _log.LogInformation("═══ Pass 4: Near-Duplicate Detection ═══");

                try
                {
                    var imageHashes = await _store.GetPerceptualHashes();
                    if (imageHashes.Count > 1)
                    {
                        var analysisResults = imageHashes
                            .Select(h => (h.Path, new ContentAnalysisResult(
                                ContentAnalyzer.ContentCategory.Image,
                                h.PerceptualHash, null, null, null)))
                            .ToList();

                        var groups = _nearDupeDetector.FindGroups(
                            analysisResults.Select(a => (a.Path, a.Item2)).ToList(),
                            NearDuplicateDetector.StrictnessLevel.Balanced);

                        if (groups.Count > 0)
                        {
                            await _store.SaveNearDuplicateGroups(groups);
                            _log.LogInformation("  Found {Groups} near-duplicate groups ({Members} total files)",
                                groups.Count, groups.Sum(g => g.Members.Count));
                        }
                    }
                }
                catch (Exception ex) { _log.LogWarning(ex, "Near-duplicate detection error"); }

                _log.LogInformation("Pass 4 complete in {Sec:N1}s", sw.Elapsed.TotalSeconds);
            }

            // ═══════════════════════════════════════════════════════
            // PASS 5: BLOCK HASHING — ONLY for files with duplicate SHA-256
            // This is the key insight: block hashing is expensive (reads entire file
            // in 1MB chunks) and only useful for subset/containment detection.
            // Instead of doing it for ALL files, we only do it for files whose
            // SHA-256 appears 2+ times = actual duplicates that need analysis.
            // ═══════════════════════════════════════════════════════
            if (_currentScanOptions.DeepScan)
            {
                _sig.Phase = "Pass 5: Block Hashing (duplicates only)";
                _log.LogInformation("═══ Pass 5: Block Hashing (duplicates only) ═══");

                try
                {
                    // Get all exact duplicate groups — these are the ONLY files that need block hashes
                    var dupeGroups = await _store.QueryExactDuplicateGroups(2);
                    var dupePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (dynamic g in dupeGroups)
                    {
                        foreach (string p in g.paths)
                            dupePaths.Add(p);
                    }

                    if (dupePaths.Count > 0)
                    {
                        _log.LogInformation("  Block-hashing {Count:N0} files from duplicate groups", dupePaths.Count);

                        long blockCount = 0;
                        var blockBatch = new List<(string Path, List<(int idx, string hash)> Blocks)>();
                        var blockSemaphore = new SemaphoreSlim(ioConcurrency);
                        var blockResults = new ConcurrentBag<(string Path, List<(int idx, string hash)> Blocks)>();

                        var blockTasks = dupePaths.Select(path => Task.Run(async () =>
                        {
                            await blockSemaphore.WaitAsync(ct);
                            try
                            {
                                if (!File.Exists(path)) return;
                                var blocks = await _hash.BlockHashesAsync(path, 1 << 20, ct);
                                if (blocks.Count > 0)
                                {
                                    blockResults.Add((path, blocks));
                                    Interlocked.Increment(ref blockCount);
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch { }
                            finally { blockSemaphore.Release(); }
                        }, ct)).ToArray();

                        await Task.WhenAll(blockTasks);

                        // Batch write all block hashes — use GetRange instead of Skip/Take (O(N) vs O(N²))
                        var blockList = blockResults.ToList();
                        const int BlockBatchSize = 50;
                        for (int i = 0; i < blockList.Count; i += BlockBatchSize)
                        {
                            var chunkSize = Math.Min(BlockBatchSize, blockList.Count - i);
                            var chunk = blockList.GetRange(i, chunkSize);
                            await _store.UpsertBlocksBatch(chunk);
                        }

                        _log.LogInformation("  Block-hashed {Count:N0} duplicate files", blockCount);
                    }
                    else
                    {
                        _log.LogInformation("  No duplicates found — skipping block hashing");
                    }
                }
                catch (Exception ex) { _log.LogWarning(ex, "Block hashing error"); }

                _log.LogInformation("Pass 5 complete in {Sec:N1}s", sw.Elapsed.TotalSeconds);
            }

            // A3: Mark all roots as scan-complete (monitored)
            foreach (var root in sortedRoots)
                await _store.SetFolderScanComplete(root);

            // ═══════════════════════════════════════════════════════
            // SCAN COMPLETE
            // ═══════════════════════════════════════════════════════
            _sig.Phase = "Completed";
            _sig.CompletedAt = DateTimeOffset.UtcNow;
            await _store.CompleteScanRun(runId, _sig.FilesScanned, _sig.FilesHashed, _sig.Errors);
            var totalRate = _sig.FilesScanned / sw.Elapsed.TotalSeconds;
            _log.LogInformation(
                "════ SCAN DONE: {Files:N0} cataloged, {Hashed:N0} hashed in {Sec:N1}s ({Rate:N0} files/sec) ════",
                _sig.FilesScanned, _sig.FilesHashed, sw.Elapsed.TotalSeconds, totalRate);

            _adaptive.RequestAnalysis();
            CurrentSchedulerState = _watchers.Count > 0 ? SchedulerState.Monitoring : SchedulerState.Idle;
        }
        catch (OperationCanceledException)
        {
            _sig.Phase = "Stopped";
            _sig.CompletedAt = DateTimeOffset.UtcNow;
            await _store.CompleteScanRun(runId, _sig.FilesScanned, _sig.FilesHashed, _sig.Errors);
            _log.LogInformation("Scan cancelled after {Sec:N1}s", sw.Elapsed.TotalSeconds);
            // Keep Paused state if RequestStop set it, otherwise set Idle
            if (CurrentSchedulerState != SchedulerState.Paused)
                CurrentSchedulerState = SchedulerState.Idle;
        }
        catch (Exception ex)
        {
            CurrentSchedulerState = SchedulerState.Error;
            _sig.Phase = "Error";
            _sig.CompletedAt = DateTimeOffset.UtcNow;
            await _store.CompleteScanRun(runId, _sig.FilesScanned, _sig.FilesHashed, _sig.Errors);
            _log.LogError(ex, "Scan failed after {Sec:N1}s", sw.Elapsed.TotalSeconds);
        }
        finally
        {
            _sig.SetRunning(false);
        }
    }

    /// <summary>Hash a single file and upsert it into the DB. Used for watcher queue events.</summary>
    private async Task HashAndUpsertFile(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) { await _store.Delete(path); return; }
        if (Directory.Exists(path)) return;
        if (ShouldSkipPath(path)) return;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (_cfg.SkipExtensions.Contains(ext)) return;

        var fi = new FileInfo(path);
        if (fi.Length == 0) { await _store.UpsertEmpty(path); return; }

        var sha = await _hash.Sha256Async(path, ct);
        await _store.Upsert(path, fi.Length, fi.LastWriteTimeUtc, sha, new List<(int, string)>());
    }

    private async Task ProcessQueueAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested && !_scanRequested.IsSet)
        {
            if (!_queue.TryDequeue(out var path))
            {
                await Task.Delay(500, stop);
                continue;
            }

            try
            {
                await _cpu.WaitForBelowAsync(EffectiveCpuMax, stop);
                await HashAndUpsertFile(path, stop);

                // Also content-index text files on watcher events
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (IsTextBasedFile(ext) && File.Exists(path))
                {
                    var fi = new FileInfo(path);
                    if (fi.Length <= 2_000_000)
                    {
                        var fileId = await _store.GetFileId(path);
                        if (fileId > 0)
                        {
                            var content = await File.ReadAllTextAsync(path, stop);
                            if (!string.IsNullOrWhiteSpace(content))
                                await _store.IndexFileContent(fileId, path, Path.GetFileName(path), content);
                        }
                    }
                }
                Interlocked.Increment(ref _eventsProcessed);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Watcher queue error on {Path}", path);
            }
        }
    }

    // ---- File System Watchers ----

    private void SetupWatchers(IEnumerable<string> roots)
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();

        foreach (var root in roots.Distinct())
        {
            if (!Directory.Exists(root))
            {
                _log.LogWarning("Root not found: {Root}", root);
                continue;
            }

            var fsw = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                // Include DirectoryName to catch folder deletion/rename events
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                             | NotifyFilters.Size | NotifyFilters.LastWrite
            };

            fsw.Created += (_, e) =>
            {
                Interlocked.Increment(ref _rawEventsObserved);
                _lastEventTime = DateTimeOffset.UtcNow;
                _recentEvents.Enqueue(new { path = e.FullPath, type = e.ChangeType.ToString(), time = DateTimeOffset.UtcNow });
                while (_recentEvents.Count > MaxRecentEvents) _recentEvents.TryDequeue(out _);

                if (!ShouldSkipPath(e.FullPath))
                {
                    if (_queue.Count < MaxWatcherQueueSize)
                    {
                        _queue.Enqueue(e.FullPath);
                        Interlocked.Increment(ref _eventsQueued);
                    }
                    else
                    {
                        Interlocked.Increment(ref _eventsDropped);
                    }
                }
            };
            fsw.Changed += (_, e) =>
            {
                Interlocked.Increment(ref _rawEventsObserved);
                _lastEventTime = DateTimeOffset.UtcNow;
                _recentEvents.Enqueue(new { path = e.FullPath, type = e.ChangeType.ToString(), time = DateTimeOffset.UtcNow });
                while (_recentEvents.Count > MaxRecentEvents) _recentEvents.TryDequeue(out _);

                if (!ShouldSkipPath(e.FullPath))
                {
                    if (_queue.Count < MaxWatcherQueueSize)
                    {
                        _queue.Enqueue(e.FullPath);
                        Interlocked.Increment(ref _eventsQueued);
                    }
                    else
                    {
                        Interlocked.Increment(ref _eventsDropped);
                    }
                }
            };
            fsw.Renamed += (_, e) =>
            {
                Interlocked.Increment(ref _rawEventsObserved);
                _lastEventTime = DateTimeOffset.UtcNow;
                _recentEvents.Enqueue(new { path = e.FullPath, type = e.ChangeType.ToString(), time = DateTimeOffset.UtcNow });
                while (_recentEvents.Count > MaxRecentEvents) _recentEvents.TryDequeue(out _);

                if (_queue.Count >= MaxWatcherQueueSize)
                {
                    Interlocked.Increment(ref _eventsDropped);
                    return;
                }
                if (!string.IsNullOrEmpty(e.OldFullPath) && !ShouldSkipPath(e.OldFullPath))
                {
                    _queue.Enqueue(e.OldFullPath);
                    Interlocked.Increment(ref _eventsQueued);
                }
                if (!ShouldSkipPath(e.FullPath))
                {
                    _queue.Enqueue(e.FullPath);
                    Interlocked.Increment(ref _eventsQueued);
                }
            };
            // CRITICAL FIX: Do NOT call ShouldSkipPath for deletions!
            // The file/folder is already gone, so File.GetAttributes() will throw,
            // and ShouldSkipPath's catch returns true, causing ALL deletions to be skipped.
            fsw.Deleted += async (_, e) =>
            {
                Interlocked.Increment(ref _rawEventsObserved);
                _lastEventTime = DateTimeOffset.UtcNow;
                _recentEvents.Enqueue(new { path = e.FullPath, type = e.ChangeType.ToString(), time = DateTimeOffset.UtcNow });
                while (_recentEvents.Count > MaxRecentEvents) _recentEvents.TryDequeue(out _);

                try
                {
                    Interlocked.Increment(ref _eventsQueued);
                    // Could be a single file or an entire folder deletion
                    await _store.Delete(e.FullPath);
                    // Also remove all files under this path (handles folder deletions)
                    await _store.DeleteByPathPrefix(e.FullPath + Path.DirectorySeparatorChar);
                    Interlocked.Increment(ref _eventsProcessed);
                }
                catch { /* Swallow — file may not be in index */ }
            };

            fsw.EnableRaisingEvents = true;
            _watchers.Add(fsw);
        }

        _log.LogInformation("Watching {Count} root(s)", _watchers.Count);
    }

    // ---- A3: Per-folder coverage tracking helpers ----

    private static string NormalizePath(string p) =>
        Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();

    private static string? AttributeToRoot(string filePath, List<string> roots)
    {
        var normalized = NormalizePath(filePath);
        string? bestMatch = null;
        int bestLen = 0;
        foreach (var root in roots)
        {
            var normRoot = NormalizePath(root);
            if ((normalized.StartsWith(normRoot + Path.DirectorySeparatorChar.ToString().ToUpperInvariant()) ||
                 normalized == normRoot) && normRoot.Length > bestLen)
            {
                bestMatch = root;
                bestLen = normRoot.Length;
            }
        }
        return bestMatch;
    }

    // ---- Safe enumeration ----

    private IEnumerable<string> EnumerateFilesSafe(string root)
    {
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
        };

        // Include or exclude hidden files based on policy
        if (!_includeHiddenFiles)
            opts.AttributesToSkip |= FileAttributes.Hidden;

        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(root, "*", opts); }
        catch { yield break; }

        foreach (var f in files)
            if (!ShouldSkipPath(f))
                yield return f;
    }

    private static bool ShouldSkipPath(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
        }
        catch { return true; }

        if (path.Contains(@"\System Volume Information\", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.Contains(@"\$RECYCLE.BIN\", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>DS-MEM-001: Check if current process is under memory pressure.</summary>
    private static bool IsMemoryPressure()
    {
        try
        {
            var workingSet = Environment.WorkingSet;
            return workingSet > MemoryPressureThresholdMB * 1024 * 1024;
        }
        catch { return false; }
    }

    /// <summary>DS-ENV-001: Get current user's profile directory for scope isolation.</summary>
    private static string GetCurrentUserProfile()
    {
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    /// <summary>DS-ENV-001: Check if a path belongs to current user's scope.</summary>
    private static bool IsWithinUserScope(string path)
    {
        try
        {
            var userProfile = GetCurrentUserProfile();
            if (string.IsNullOrEmpty(userProfile)) return true; // Can't determine, allow

            var normalizedPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            var normalizedProfile = Path.GetFullPath(userProfile).TrimEnd(Path.DirectorySeparatorChar);

            // Path is within user scope if:
            // 1. It's under the current user's profile directory, OR
            // 2. It's not under C:\Users at all (e.g., D:\Data — shared data)
            var usersDir = Path.GetFullPath(Path.Combine(Path.GetPathRoot(normalizedProfile) ?? "C:\\", "Users"));

            if (normalizedPath.StartsWith(usersDir, StringComparison.OrdinalIgnoreCase))
            {
                // It's under C:\Users — must be current user's subtree
                return normalizedPath.StartsWith(normalizedProfile, StringComparison.OrdinalIgnoreCase);
            }

            return true; // Not under C:\Users, allow (shared drives, etc.)
        }
        catch { return true; }
    }

    /// <summary>DS-PERM-003: Check if a file is EFS-encrypted (returns metadata-only flag).</summary>
    private static bool IsFileEncrypted(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.Encrypted) == FileAttributes.Encrypted;
        }
        catch { return false; }
    }

    /// <summary>DS-DISK-001/002: Check if disk has sufficient space for indexing operations.</summary>
    private bool IsDiskPressure()
    {
        try
        {
            var dbDir = AppContext.BaseDirectory;
            var driveRoot = Path.GetPathRoot(dbDir) ?? "C:\\";
            var drive = new DriveInfo(driveRoot);
            var freePercent = (double)drive.AvailableFreeSpace / drive.TotalSize;
            return freePercent < 0.05; // Less than 5% free
        }
        catch { return false; }
    }

    // ---- Battery detection (DS-SCH-005) ----

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;      // 0=offline(battery), 1=online(AC), 255=unknown
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    private static bool IsOnBattery()
    {
        try
        {
            if (GetSystemPowerStatus(out var ps))
                return ps.ACLineStatus == 0; // 0 = offline (on battery)
        }
        catch { }
        return false;
    }

    // ---- Deferred scheduling (DS-SCH-007) ----

    private bool IsDeferredTime()
    {
        var scheduleMode = _store.GetSetting("scheduleMode").GetAwaiter().GetResult();
        if (scheduleMode != "scheduled") return false; // Default: no deferral

        var hour = DateTime.Now.Hour;
        // Default scheduled window: 1am-6am — outside this window = deferred
        return hour < 1 || hour >= 6;
    }

    private static void SetLowPriority()
    {
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch { }
    }

    /// <summary>
    /// File extensions known to contain human-readable text content.
    /// These files will have their content indexed for full-text search.
    /// </summary>
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Documents
        ".txt", ".md", ".markdown", ".rst", ".csv", ".tsv", ".log", ".ini", ".cfg", ".conf",
        ".properties", ".env", ".yml", ".yaml", ".toml",
        // Web & markup
        ".html", ".htm", ".xml", ".xhtml", ".svg", ".json", ".jsonl", ".css", ".scss", ".less",
        // Programming languages
        ".cs", ".java", ".py", ".js", ".ts", ".jsx", ".tsx", ".cpp", ".c", ".h", ".hpp",
        ".go", ".rs", ".rb", ".php", ".swift", ".kt", ".kts", ".scala", ".lua", ".r",
        ".pl", ".pm", ".m", ".mm", ".dart", ".zig", ".nim", ".ex", ".exs", ".erl", ".clj",
        // Shell & scripting
        ".sh", ".bash", ".zsh", ".fish", ".bat", ".cmd", ".ps1", ".psm1",
        // Data & config
        ".sql", ".graphql", ".gql", ".proto", ".tf", ".hcl",
        // Build & project
        ".sln", ".csproj", ".fsproj", ".vbproj", ".vcxproj", ".gradle", ".cmake",
        ".dockerfile", ".makefile", ".gitignore", ".gitattributes", ".editorconfig",
        // Other text
        ".rtf", ".tex", ".bib", ".nfo", ".info", ".readme", ".license", ".changelog"
    };

    private static bool IsTextBasedFile(string ext)
        => !string.IsNullOrEmpty(ext) && TextExtensions.Contains(ext);
}
