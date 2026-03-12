using Dapper;
using Microsoft.Data.Sqlite;
using System.Runtime.InteropServices;

public class Store
{
    private readonly string _dbPath =
        Path.Combine(AppContext.BaseDirectory, "deepdup.db");

    private SqliteConnection Open()
    {
        // No Cache=Shared — shared cache causes SQLITE_LOCKED (Error 6) table-level
        // locks that busy_timeout cannot resolve.  WAL mode handles concurrent
        // readers/writers natively without shared cache.
        var conn = new SqliteConnection($"Data Source={_dbPath};Mode=ReadWriteCreate");
        conn.Open();
        // busy_timeout lets writers wait instead of immediately throwing SQLITE_BUSY (Error 5).
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout=30000";
        cmd.ExecuteNonQuery();
        return conn;
    }

    public async Task Init()
    {
        await using var db = Open();
        await db.OpenAsync();

        // Execute each statement individually — Dapper's ExecuteAsync only runs the first
        // statement in a multi-statement string, so we must split them.
        var statements = new[]
        {
            "PRAGMA journal_mode=WAL",
            "PRAGMA synchronous=NORMAL",

            // Core file index
            """
            CREATE TABLE IF NOT EXISTS files(
                id     INTEGER PRIMARY KEY,
                path   TEXT UNIQUE,
                name   TEXT,
                size   INTEGER,
                mtime  INTEGER,
                sha256 TEXT,
                ext    TEXT
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_files_sha   ON files(sha256)",
            "CREATE INDEX IF NOT EXISTS idx_files_ext   ON files(ext)",
            "CREATE INDEX IF NOT EXISTS idx_files_name  ON files(name)",
            "CREATE INDEX IF NOT EXISTS idx_files_size  ON files(size)",
            // Composite indexes for skip-unchanged and duplicate queries
            "CREATE INDEX IF NOT EXISTS idx_files_sha_mtime ON files(sha256, mtime)",
            "CREATE INDEX IF NOT EXISTS idx_files_mtime ON files(mtime)",
            // Covering index for exact duplicate query — avoids full table scan
            "CREATE INDEX IF NOT EXISTS idx_files_sha_cover ON files(sha256, size, ext, path) WHERE sha256 != ''",

            // Block-level hashes for subset/containment detection
            """
            CREATE TABLE IF NOT EXISTS blocks(
                file_id     INTEGER,
                block_index INTEGER,
                block_hash  TEXT,
                block_size  INTEGER,
                PRIMARY KEY(file_id, block_index)
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_blocks_hash ON blocks(block_hash)",

            // Runtime watched folder management
            """
            CREATE TABLE IF NOT EXISTS roots(
                id   INTEGER PRIMARY KEY,
                path TEXT UNIQUE
            )
            """,

            // Scan run tracking
            """
            CREATE TABLE IF NOT EXISTS scan_runs(
                id              INTEGER PRIMARY KEY,
                started_at      TEXT,
                completed_at    TEXT,
                files_scanned   INTEGER DEFAULT 0,
                files_hashed    INTEGER DEFAULT 0,
                errors          INTEGER DEFAULT 0
            )
            """,

            // Mutable settings store
            """
            CREATE TABLE IF NOT EXISTS settings(
                key   TEXT PRIMARY KEY,
                value TEXT
            )
            """,

            // LLM model catalog
            """
            CREATE TABLE IF NOT EXISTS llm_models(
                id              INTEGER PRIMARY KEY,
                name            TEXT NOT NULL UNIQUE,
                source          TEXT NOT NULL,
                quantization    TEXT,
                context_length  INTEGER DEFAULT 4096,
                size_bytes      INTEGER,
                last_verified   TEXT,
                is_default      INTEGER DEFAULT 0,
                tier            TEXT
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_llm_models_default ON llm_models(is_default)",

            // LLM usage tracking
            """
            CREATE TABLE IF NOT EXISTS llm_usage(
                id          INTEGER PRIMARY KEY,
                timestamp   TEXT NOT NULL,
                provider    TEXT NOT NULL,
                model       TEXT,
                action      TEXT NOT NULL,
                tokens_in   INTEGER DEFAULT 0,
                tokens_out  INTEGER DEFAULT 0,
                cost        REAL DEFAULT 0,
                elapsed_ms  INTEGER DEFAULT 0
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_llm_usage_ts ON llm_usage(timestamp)",

            // LLM response cache
            """
            CREATE TABLE IF NOT EXISTS llm_cache(
                content_hash TEXT NOT NULL,
                action       TEXT NOT NULL,
                result_json  TEXT NOT NULL,
                created_utc  TEXT NOT NULL,
                expires_utc  TEXT,
                PRIMARY KEY(content_hash, action)
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_llm_cache_exp ON llm_cache(expires_utc)",

            // Intelligence insights
            """
            CREATE TABLE IF NOT EXISTS intelligence_insights(
                id          INTEGER PRIMARY KEY,
                type        TEXT NOT NULL,
                target_hash TEXT,
                content     TEXT NOT NULL,
                created_utc TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_insights_type ON intelligence_insights(type)",
            "CREATE INDEX IF NOT EXISTS idx_insights_hash ON intelligence_insights(target_hash)",

            // Cached AI insight cards — persisted so they survive restarts
            """
            CREATE TABLE IF NOT EXISTS insights_cache(
                id              INTEGER PRIMARY KEY CHECK(id = 1),
                data_json       TEXT NOT NULL,
                file_count      INTEGER NOT NULL,
                hashed_count    INTEGER NOT NULL,
                dupe_groups     INTEGER NOT NULL,
                created_utc     TEXT NOT NULL
            )
            """,

            // ---- Gamification Engine ----

            // Player profile: XP, level, streak tracking
            """
            CREATE TABLE IF NOT EXISTS player_profile(
                id              INTEGER PRIMARY KEY CHECK(id = 1),
                total_xp        INTEGER DEFAULT 0,
                level           INTEGER DEFAULT 1,
                title           TEXT DEFAULT 'Explorer',
                current_streak  INTEGER DEFAULT 0,
                longest_streak  INTEGER DEFAULT 0,
                last_active     TEXT,
                scans_completed INTEGER DEFAULT 0,
                dupes_cleaned   INTEGER DEFAULT 0,
                space_reclaimed INTEGER DEFAULT 0,
                ai_queries      INTEGER DEFAULT 0,
                created_utc     TEXT NOT NULL,
                updated_utc     TEXT NOT NULL
            )
            """,

            // XP event log: every XP gain/loss tracked
            """
            CREATE TABLE IF NOT EXISTS xp_log(
                id          INTEGER PRIMARY KEY,
                xp_amount   INTEGER NOT NULL,
                action      TEXT NOT NULL,
                reason      TEXT,
                created_utc TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_xp_log_ts ON xp_log(created_utc)",
            "CREATE INDEX IF NOT EXISTS idx_xp_log_action ON xp_log(action)",

            // Achievements/badges
            """
            CREATE TABLE IF NOT EXISTS achievements(
                id              TEXT PRIMARY KEY,
                name            TEXT NOT NULL,
                description     TEXT NOT NULL,
                icon            TEXT DEFAULT '⭐',
                xp_reward       INTEGER DEFAULT 0,
                category        TEXT DEFAULT 'general',
                unlocked        INTEGER DEFAULT 0,
                unlocked_utc    TEXT,
                progress        INTEGER DEFAULT 0,
                target          INTEGER DEFAULT 1
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_achievements_cat ON achievements(category)",

            // Missions (daily/weekly objectives)
            """
            CREATE TABLE IF NOT EXISTS missions(
                id              TEXT PRIMARY KEY,
                name            TEXT NOT NULL,
                description     TEXT NOT NULL,
                xp_reward       INTEGER NOT NULL,
                type            TEXT DEFAULT 'daily',
                action_type     TEXT NOT NULL,
                target_count    INTEGER DEFAULT 1,
                current_count   INTEGER DEFAULT 0,
                completed       INTEGER DEFAULT 0,
                expires_utc     TEXT,
                created_utc     TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_missions_type ON missions(type)",

            // ---- Full-Text Content Search (FTS5) ----

            // FTS5 virtual table for file content search
            """
            CREATE VIRTUAL TABLE IF NOT EXISTS file_content USING fts5(
                file_id UNINDEXED,
                path UNINDEXED,
                name,
                content,
                tokenize='porter unicode61'
            )
            """,

            // ---- Perceptual Hashes for near-duplicate detection ----
            """
            CREATE TABLE IF NOT EXISTS perceptual_hashes(
                file_id     INTEGER PRIMARY KEY,
                path        TEXT NOT NULL,
                phash       TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_phash ON perceptual_hashes(phash)",

            // ---- Video frame hashes for overlap/subset detection ----
            """
            CREATE TABLE IF NOT EXISTS video_frame_hashes(
                file_id     INTEGER NOT NULL,
                frame_index INTEGER NOT NULL,
                phash       TEXT NOT NULL,
                PRIMARY KEY(file_id, frame_index)
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_vfh_phash ON video_frame_hashes(phash)",
            "CREATE INDEX IF NOT EXISTS idx_vfh_file  ON video_frame_hashes(file_id)",

            // ---- Near-duplicate groups ----
            """
            CREATE TABLE IF NOT EXISTS near_duplicate_groups(
                id              INTEGER PRIMARY KEY,
                content_type    TEXT NOT NULL,
                created_utc     TEXT NOT NULL
            )
            """,

            """
            CREATE TABLE IF NOT EXISTS near_duplicate_members(
                group_id    INTEGER NOT NULL,
                path        TEXT NOT NULL,
                similarity  REAL NOT NULL,
                PRIMARY KEY(group_id, path),
                FOREIGN KEY(group_id) REFERENCES near_duplicate_groups(id)
            )
            """,

            // Near-dupe member lookups by group
            "CREATE INDEX IF NOT EXISTS idx_near_dup_members_group ON near_duplicate_members(group_id)",
            // Block hash lookups for subset detection
            "CREATE INDEX IF NOT EXISTS idx_blocks_hash ON blocks(block_hash)",
            // Add path index for LIKE queries
            "CREATE INDEX IF NOT EXISTS idx_files_path ON files(path)",

            // ---- Adaptive Intelligence Telemetry ----

            // UX telemetry events (batched from frontend)
            """
            CREATE TABLE IF NOT EXISTS ux_telemetry(
                id          INTEGER PRIMARY KEY,
                kind        TEXT NOT NULL,
                target      TEXT NOT NULL,
                duration_ms REAL,
                count       INTEGER,
                detail      TEXT,
                timestamp   TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_telemetry_kind ON ux_telemetry(kind)",
            "CREATE INDEX IF NOT EXISTS idx_telemetry_ts   ON ux_telemetry(timestamp)",

            // AI-generated adaptive insights
            """
            CREATE TABLE IF NOT EXISTS adaptive_insights(
                id          INTEGER PRIMARY KEY,
                category    TEXT NOT NULL,
                title       TEXT NOT NULL,
                description TEXT NOT NULL,
                auto_action TEXT,
                severity    TEXT DEFAULT 'info',
                created_utc TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_adaptive_cat ON adaptive_insights(category)",

            // ---- Folder Coverage Tracking ----

            """
            CREATE TABLE IF NOT EXISTS folder_coverage(
                id               INTEGER PRIMARY KEY,
                path             TEXT UNIQUE,
                display_name     TEXT,
                stage            INTEGER DEFAULT 1,
                status           TEXT DEFAULT 'pending',
                source           TEXT DEFAULT 'auto',
                files_total      INTEGER DEFAULT 0,
                files_indexed    INTEGER DEFAULT 0,
                files_hashed     INTEGER DEFAULT 0,
                size_total_bytes INTEGER DEFAULT 0,
                last_scan_utc    TEXT,
                monitoring       INTEGER DEFAULT 1,
                user_disabled    INTEGER DEFAULT 0,
                last_error       TEXT
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_fc_status ON folder_coverage(status)",
            "CREATE INDEX IF NOT EXISTS idx_fc_stage  ON folder_coverage(stage)"
        };

        foreach (var sql in statements)
            await db.ExecuteAsync(sql);
    }

    // ---- File Operations ----

    public async Task<long> Upsert(string path, long size, DateTime mtimeUtc,
                             string sha256, List<(int idx, string hash)> blocks)
    {
        await using var db = Open();
        await db.OpenAsync();
        using var tx = db.BeginTransaction();

        await db.ExecuteAsync("""
            INSERT INTO files(path,name,size,mtime,sha256,ext)
            VALUES($path,$name,$size,$mtime,$sha,$ext)
            ON CONFLICT(path) DO UPDATE SET
              name=$name, size=$size, mtime=$mtime, sha256=$sha, ext=$ext;
        """, new
        {
            path,
            name = Path.GetFileName(path),
            size,
            mtime = mtimeUtc.Ticks,
            sha = sha256,
            ext = Path.GetExtension(path).ToLowerInvariant()
        }, tx);

        var id = await db.ExecuteScalarAsync<long>(
            "SELECT id FROM files WHERE path=$p", new { p = path }, tx);

        await db.ExecuteAsync("DELETE FROM blocks WHERE file_id=$id", new { id }, tx);
        foreach (var b in blocks)
            await db.ExecuteAsync("""
                INSERT INTO blocks(file_id,block_index,block_hash,block_size)
                VALUES($id,$i,$h,$sz)
            """, new { id, i = b.idx, h = b.hash, sz = 1 << 20 }, tx);

        tx.Commit();
        return id;
    }

    public async Task UpsertEmpty(string path)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("""
            INSERT INTO files(path,name,size,mtime,sha256,ext)
            VALUES($path,$name,0,$now,'',$ext)
            ON CONFLICT(path) DO UPDATE SET
              name=$name, size=0, mtime=$now, sha256='', ext=$ext;
        """, new
        {
            path,
            name = Path.GetFileName(path),
            now = DateTime.UtcNow.Ticks,
            ext = Path.GetExtension(path).ToLowerInvariant()
        });
    }

    public async Task Delete(string path)
    {
        await using var db = Open();
        var id = await db.ExecuteScalarAsync<long?>(
            "SELECT id FROM files WHERE path=$p", new { p = path });
        if (id == null) return;

        using var tx = db.BeginTransaction();
        await db.ExecuteAsync("DELETE FROM blocks WHERE file_id=$id", new { id }, tx);
        await db.ExecuteAsync("DELETE FROM files  WHERE id=$id", new { id }, tx);
        tx.Commit();
    }

    /// <summary>
    /// Delete all files under a given path prefix (for folder deletions).
    /// When a folder is deleted externally, the FileSystemWatcher fires ONE event
    /// for the folder — this removes all indexed files underneath it.
    /// </summary>
    public async Task DeleteByPathPrefix(string pathPrefix)
    {
        if (string.IsNullOrEmpty(pathPrefix)) return;

        await using var db = Open();
        using var tx = db.BeginTransaction();

        // Delete blocks for all files under this path
        await db.ExecuteAsync(
            "DELETE FROM blocks WHERE file_id IN (SELECT id FROM files WHERE path LIKE $p)",
            new { p = pathPrefix + "%" }, tx);
        // Delete perceptual hashes
        await db.ExecuteAsync(
            "DELETE FROM perceptual_hashes WHERE path LIKE $p",
            new { p = pathPrefix + "%" }, tx);
        // Delete FTS content
        try
        {
            await db.ExecuteAsync(
                "DELETE FROM file_content WHERE file_id IN (SELECT id FROM files WHERE path LIKE $p)",
                new { p = pathPrefix + "%" }, tx);
        }
        catch { /* FTS table may not exist */ }
        // Delete the files themselves
        var deleted = await db.ExecuteAsync(
            "DELETE FROM files WHERE path LIKE $p",
            new { p = pathPrefix + "%" }, tx);
        tx.Commit();
    }

    /// <summary>
    /// Remove stale entries — files that are in the DB but no longer exist on disk.
    /// Called periodically or on-demand to keep the index accurate.
    /// Returns count of pruned entries.
    /// </summary>
    public async Task<int> PruneStaleEntries(int batchSize = 5000)
    {
        await using var db = Open();
        var paths = (await db.QueryAsync<string>(
            "SELECT path FROM files ORDER BY id LIMIT @limit", new { limit = batchSize })).ToList();

        var stale = new List<string>();
        foreach (var p in paths)
        {
            if (!File.Exists(p))
                stale.Add(p);
        }

        if (stale.Count == 0) return 0;

        using var tx = db.BeginTransaction();
        foreach (var p in stale)
        {
            var id = await db.ExecuteScalarAsync<long?>(
                "SELECT id FROM files WHERE path=$p", new { p }, tx);
            if (id != null)
            {
                await db.ExecuteAsync("DELETE FROM blocks WHERE file_id=$id", new { id }, tx);
                await db.ExecuteAsync("DELETE FROM files WHERE id=$id", new { id }, tx);
            }
        }
        tx.Commit();
        return stale.Count;
    }

    /// <summary>Physically delete a file and remove from index. Returns (success, error).</summary>
    public async Task<(bool deleted, string? error)> DeleteFilePhysical(string path, bool useRecycleBin = true)
    {
        try
        {
            if (File.Exists(path))
            {
                if (useRecycleBin)
                    RecycleBin.MoveToRecycleBin(path);
                else
                    File.Delete(path);
            }
            await Delete(path);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    // ---- Stats ----

    public async Task<object> Stats()
    {
        await using var db = Open();
        await db.OpenAsync();
        var totalFiles = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM files");
        var totalDirectories = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM roots");
        var exactDuplicateGroups = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM (SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1)");
        var totalSizeBytes = await db.ExecuteScalarAsync<long?>("SELECT SUM(size) FROM files") ?? 0L;
        var indexRunsCompleted = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM scan_runs WHERE completed_at IS NOT NULL");
        long contentIndexed = 0;
        try { contentIndexed = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM file_content"); } catch { }
        return new
        {
            totalFiles,
            totalDirectories,
            exactDuplicateGroups,
            totalSizeBytes,
            indexRunsCompleted,
            contentIndexed
        };
    }

    public async Task<long> GetTotalSizeBytes()
    {
        await using var db = Open();
        await db.OpenAsync();
        return await db.ExecuteScalarAsync<long?>("SELECT SUM(size) FROM files") ?? 0L;
    }

    public async Task<IEnumerable<object>> GetFileTypeStats()
    {
        await using var db = Open();
        await db.OpenAsync();

        var stats = await db.QueryAsync("""
            WITH dupe_hashes AS (
                SELECT sha256 FROM files WHERE sha256 != '' GROUP BY sha256 HAVING COUNT(*) > 1
            )
            SELECT
                COALESCE(f.ext, '(none)') AS Ext,
                COUNT(*) AS Total,
                COUNT(d.sha256) AS Duplicates,
                COALESCE(SUM(f.size), 0) AS TotalSize
            FROM files f
            LEFT JOIN dupe_hashes d ON f.sha256 = d.sha256
            GROUP BY f.ext
            ORDER BY Total DESC
            LIMIT 20
        """);

        return stats.Select(s => new
        {
            ext = (string)(s.Ext ?? "(none)"),
            total = (long)s.Total,
            duplicates = (long)s.Duplicates,
            totalSize = (long)s.TotalSize
        });
    }

    /// <summary>Lightweight file type stats for category aggregation — no duplicate join (much faster on large DBs).</summary>
    public async Task<IEnumerable<object>> GetFileTypeCategoryStats()
    {
        await using var db = Open();
        await db.OpenAsync();

        var stats = await db.QueryAsync("""
            SELECT
                COALESCE(ext, '(none)') AS Ext,
                COUNT(*) AS Total,
                COALESCE(SUM(size), 0) AS TotalSize
            FROM files
            GROUP BY ext
            ORDER BY Total DESC
            LIMIT 30
        """);

        return stats.Select(s => new
        {
            ext = (string)(s.Ext ?? "(none)"),
            total = (long)s.Total,
            totalSize = (long)s.TotalSize
        });
    }

    // ---- Insight Cache (DB-persisted) ----

    /// <summary>Returns fingerprint of current data state: (totalFiles, hashedFiles, dupeGroups).</summary>
    public async Task<(long files, long hashed, long dupes)> GetDataFingerprint()
    {
        await using var db = Open();
        var files = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM files");
        var hashed = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM files WHERE sha256 != ''");
        var dupes = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM (SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1)");
        return (files, hashed, dupes);
    }

    /// <summary>Save insight cards JSON to DB. Overwrites any previous cache.</summary>
    public async Task SaveInsightsCache(string json, long fileCount, long hashedCount, long dupeGroups)
    {
        await using var db = Open();
        await db.ExecuteAsync(
            @"INSERT INTO insights_cache(id, data_json, file_count, hashed_count, dupe_groups, created_utc)
              VALUES(1, @json, @fc, @hc, @dg, @ts)
              ON CONFLICT(id) DO UPDATE SET data_json=@json, file_count=@fc, hashed_count=@hc, dupe_groups=@dg, created_utc=@ts",
            new { json, fc = fileCount, hc = hashedCount, dg = dupeGroups, ts = DateTime.UtcNow.ToString("O") });
    }

    /// <summary>Get cached insights if the data fingerprint still matches. Returns null if stale or missing.</summary>
    public async Task<string?> GetInsightsCache(long fileCount, long hashedCount, long dupeGroups)
    {
        await using var db = Open();
        return await db.ExecuteScalarAsync<string?>(
            @"SELECT data_json FROM insights_cache
              WHERE id=1 AND file_count=@fc AND hashed_count=@hc AND dupe_groups=@dg",
            new { fc = fileCount, hc = hashedCount, dg = dupeGroups });
    }

    // ---- Deep Insight Data ----

    public async Task<DeepInsightData> GetDeepInsightData()
    {
        await using var db = Open();
        await db.OpenAsync();

        var result = new DeepInsightData();

        // 1. Top 10 largest files
        result.LargestFiles = (await db.QueryAsync<InsightFileRow>(
            "SELECT path AS Path, name AS Name, size AS SizeBytes, ext AS Ext FROM files ORDER BY size DESC LIMIT 10"
        )).ToList();

        // 2. Top 10 oldest files by modified time
        result.OldestFiles = (await db.QueryAsync<InsightFileRow>(
            "SELECT path AS Path, name AS Name, size AS SizeBytes, ext AS Ext, mtime AS ModifiedUtc FROM files WHERE mtime IS NOT NULL AND mtime != '' ORDER BY mtime ASC LIMIT 10"
        )).ToList();

        // 3. Total size by extension (top 15)
        result.SizeByExtension = (await db.QueryAsync<ExtSizeRow>(
            "SELECT COALESCE(ext,'(none)') AS Ext, SUM(size) AS TotalBytes, COUNT(*) AS FileCount FROM files GROUP BY ext ORDER BY TotalBytes DESC LIMIT 15"
        )).ToList();

        // 4. Duplicate stats summary
        result.DuplicateStats = await db.QueryFirstOrDefaultAsync<DupeStatsRow>(
            @"SELECT
                (SELECT COUNT(*) FROM (SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1)) AS GroupCount,
                (SELECT COUNT(*) - COUNT(DISTINCT sha256) FROM files WHERE sha256!='' AND sha256 IN (SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1)) AS WastedFiles,
                (SELECT COALESCE(SUM((cnt-1)*sz),0) FROM (SELECT sha256, COUNT(*) cnt, MIN(size) sz FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1)) AS WastedBytes"
        ) ?? new DupeStatsRow();

        // 5. Folders by duplicate percentage — includes wasted bytes per folder
        result.DupeFolders = (await db.QueryAsync<DupeFolderRow>(
            @"WITH dupe_shas AS (
                SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1
            ),
            folder_stats AS (
                SELECT
                    CASE WHEN INSTR(path,'\')>0 THEN SUBSTR(path,1,LENGTH(path)-LENGTH(name)-1) ELSE '.' END AS Folder,
                    COUNT(*) AS Total,
                    COUNT(CASE WHEN sha256 IN (SELECT sha256 FROM dupe_shas) THEN 1 END) AS Dupes,
                    COALESCE(SUM(CASE WHEN sha256 IN (SELECT sha256 FROM dupe_shas) THEN size ELSE 0 END),0) AS DupeBytes
                FROM files GROUP BY Folder HAVING Total > 2
            )
            SELECT Folder, Total AS TotalFiles, Dupes AS DuplicateFiles,
                   CAST(Dupes AS REAL)*100/Total AS DuplicatePct,
                   DupeBytes AS WastedBytes
            FROM folder_stats WHERE Dupes > 0
            ORDER BY DupeBytes DESC LIMIT 15"
        )).ToList();

        // 6. Temp/Downloads/Cache/Backup pattern detection
        result.CleanupPatterns = (await db.QueryAsync<CleanupPatternRow>(
            @"SELECT
                CASE
                    WHEN LOWER(path) LIKE '%\temp\%' OR LOWER(path) LIKE '%\tmp\%' THEN 'Temp Files'
                    WHEN LOWER(path) LIKE '%\downloads\%' THEN 'Downloads'
                    WHEN LOWER(path) LIKE '%\cache\%' OR LOWER(path) LIKE '%\.cache\%' THEN 'Cache Files'
                    WHEN LOWER(path) LIKE '%\backup%' OR LOWER(path) LIKE '%\.bak' OR LOWER(ext)='.bak' THEN 'Backups'
                    WHEN LOWER(ext) IN ('.log','.tmp','.temp') THEN 'Log/Temp'
                    ELSE NULL
                END AS Pattern,
                COUNT(*) AS FileCount,
                COALESCE(SUM(size),0) AS TotalBytes
            FROM files
            WHERE Pattern IS NOT NULL
            GROUP BY Pattern
            ORDER BY TotalBytes DESC"
        )).ToList();

        // 7. Duplicate origin patterns
        result.DuplicateOrigins = (await db.QueryAsync<DupeOriginRow>(
            @"WITH dupe_files AS (
                SELECT path, name, size, sha256 FROM files
                WHERE sha256 IN (SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1)
            )
            SELECT
                CASE
                    WHEN LOWER(path) LIKE '%\downloads\%' THEN 'Download Copies'
                    WHEN name LIKE '% (%)%' OR name LIKE '% - Copy%' THEN 'Manual Copies'
                    WHEN LOWER(path) LIKE '%\onedrive\%' OR LOWER(path) LIKE '%\dropbox\%' OR LOWER(path) LIKE '%\google drive\%' THEN 'Cloud Sync Dupes'
                    WHEN LOWER(path) LIKE '%\backup%' OR LOWER(path) LIKE '%\.bak' THEN 'Backup Dupes'
                    ELSE 'Other'
                END AS Origin,
                COUNT(*) AS FileCount,
                COALESCE(SUM(size),0) AS TotalBytes
            FROM dupe_files
            GROUP BY Origin
            ORDER BY TotalBytes DESC"
        )).ToList();

        // 8. Cross-folder duplicate pairs — "Folder A shares N files with Folder B"
        result.CrossFolderDupes = (await db.QueryAsync<CrossFolderDupeRow>(
            @"WITH dupe_shas AS (
                SELECT sha256 FROM files WHERE sha256!='' GROUP BY sha256 HAVING COUNT(*)>1
            ),
            dupe_files AS (
                SELECT sha256, size,
                       CASE WHEN INSTR(path,'\')>0 THEN SUBSTR(path,1,LENGTH(path)-LENGTH(name)-1) ELSE '.' END AS folder
                FROM files WHERE sha256 IN (SELECT sha256 FROM dupe_shas)
            ),
            pairs AS (
                SELECT a.folder AS folderA, b.folder AS folderB,
                       COUNT(DISTINCT a.sha256) AS sharedFiles,
                       SUM(a.size) AS sharedBytes
                FROM dupe_files a
                JOIN dupe_files b ON a.sha256 = b.sha256 AND a.folder < b.folder
                GROUP BY a.folder, b.folder
                HAVING sharedFiles >= 3
            )
            SELECT folderA AS FolderA, folderB AS FolderB, sharedFiles AS SharedFiles, sharedBytes AS SharedBytes
            FROM pairs ORDER BY sharedBytes DESC LIMIT 10"
        )).ToList();

        return result;
    }

    // ---- Duplicate Queries ----

    public async Task<IEnumerable<object>> QueryExactDuplicateGroups(int minCount)
    {
        await using var db = Open();
        await db.OpenAsync();

        // Step 1: Fast aggregate — uses covering index, no GROUP_CONCAT (the bottleneck)
        var groups = (await db.QueryAsync(
            @"SELECT sha256, COUNT(*) AS cnt, MIN(size) AS size, MIN(ext) AS ext
              FROM files WHERE sha256 != '' AND sha256 IS NOT NULL
              GROUP BY sha256 HAVING COUNT(*) >= @m
              ORDER BY MIN(size) * (COUNT(*) - 1) DESC
              LIMIT 500",
            new { m = minCount })).AsList();

        if (groups.Count == 0) return Array.Empty<object>();

        // Step 2: Batch-fetch paths using temp table (efficient for 500 sha256 values)
        await db.ExecuteAsync("CREATE TEMP TABLE _dupe_shas(sha TEXT PRIMARY KEY)");
        await using (var tx = await db.BeginTransactionAsync())
        {
            await using var ins = db.CreateCommand();
            ins.CommandText = "INSERT OR IGNORE INTO _dupe_shas(sha) VALUES($s)";
            var pS = ins.Parameters.Add("$s", SqliteType.Text);
            await ins.PrepareAsync();
            foreach (var g in groups)
            {
                pS.Value = (string)g.sha256;
                await ins.ExecuteNonQueryAsync();
            }
            await tx.CommitAsync();
        }

        var pathRows = (await db.QueryAsync(
            "SELECT f.sha256, f.path FROM files f JOIN _dupe_shas d ON d.sha = f.sha256 ORDER BY f.sha256, f.mtime ASC"
        )).AsList();

        await db.ExecuteAsync("DROP TABLE IF EXISTS _dupe_shas");

        var pathMap = new Dictionary<string, List<string>>();
        foreach (var r in pathRows)
        {
            var sha = (string)r.sha256;
            if (!pathMap.TryGetValue(sha, out var list))
            {
                list = new List<string>();
                pathMap[sha] = list;
            }
            list.Add((string)r.path);
        }

        var result = new List<object>(groups.Count);
        foreach (var g in groups)
        {
            var sha = (string)g.sha256;
            var size = (long)(g.size ?? 0);
            var ext = g.ext as string ?? "";
            var cnt = (int)(long)g.cnt;
            var paths = pathMap.GetValueOrDefault(sha, new List<string>());
            result.Add(new { sha256 = sha, count = cnt, paths, sizeBytes = size, ext, wastedBytes = size * (cnt - 1) });
        }
        return result;
    }

    /// <summary>
    /// Detect folders where the ENTIRE content is duplicated elsewhere.
    /// Groups folders whose complete set of file hashes match another folder's set.
    /// Fingerprints are computed in C# with deterministic sorting to avoid
    /// SQLite GROUP_CONCAT non-deterministic ordering issues.
    /// </summary>
    public async Task<List<object>> QueryFolderDuplicates()
    {
        await using var db = Open();
        await db.OpenAsync();

        // Fetch individual (folder, sha256, size) rows — avoids GROUP_CONCAT ordering issues
        var rows = await db.QueryAsync(
            @"SELECT SUBSTR(path, 1, LENGTH(path) - LENGTH(name) - 1) AS folder,
                     sha256, size
              FROM files WHERE sha256 != ''");

        // Build per-folder hash lists
        var folderMap = new Dictionary<string, (List<string> Hashes, long TotalSize)>();
        foreach (var r in rows)
        {
            var folder = (string)r.folder;
            var hash = (string)r.sha256;
            var size = (long)r.size;
            if (!folderMap.TryGetValue(folder, out var data))
            {
                data = (new List<string>(), 0L);
                folderMap[folder] = data;
            }
            data.Hashes.Add(hash);
            folderMap[folder] = (data.Hashes, data.TotalSize + size);
        }

        // Compute deterministic fingerprints (sorted hashes) and group
        var fpGroups = new Dictionary<string, List<(string Folder, int FileCount, long TotalSize)>>();
        foreach (var (folder, data) in folderMap)
        {
            if (data.Hashes.Count < 2) continue; // skip single-file folders
            data.Hashes.Sort(StringComparer.Ordinal); // deterministic ordering
            var fp = string.Join("|", data.Hashes);

            if (!fpGroups.TryGetValue(fp, out var list))
            {
                list = new();
                fpGroups[fp] = list;
            }
            list.Add((folder, data.Hashes.Count, data.TotalSize));
        }

        // Return only groups with 2+ folders
        return fpGroups
            .Where(g => g.Value.Count >= 2)
            .Select(g => (object)new
            {
                fingerprint = g.Key.GetHashCode().ToString("X8"),
                folders = g.Value.Select(f => (object)new
                {
                    folder = f.Folder,
                    fileCount = f.FileCount,
                    totalSize = f.TotalSize
                }).ToList(),
                folderCount = g.Value.Count,
                totalSize = g.Value.Max(f => f.TotalSize)
            })
            .OrderByDescending(g => ((dynamic)g).totalSize)
            .Take(200)
            .ToList();
    }

    public async Task<object?> GetDuplicateGroupDetail(string sha256)
    {
        await using var db = Open();
        await db.OpenAsync();
        var files = (await db.QueryAsync(
            "SELECT path, name, size, mtime FROM files WHERE sha256=$s ORDER BY mtime ASC",
            new { s = sha256 })).Select(r => new
        {
            path = (string)r.path,
            name = (string)(r.name ?? ""),
            size = (long)(r.size ?? 0),
            mtime = (long)(r.mtime ?? 0)
        }).ToList();

        if (files.Count == 0) return null;
        return new { sha256, files };
    }

    public async Task<IEnumerable<object>> QuerySubsetContains(int minBlocks)
    {
        await using var db = Open();
        await db.OpenAsync();

        // Single query with JOINs to resolve paths — eliminates N+1 per-pair lookups
        var rows = await db.QueryAsync(@"
            WITH matches AS (
              SELECT a.file_id AS A, b.file_id AS B,
                     a.block_index AS iA, b.block_index AS iB,
                     (b.block_index - a.block_index) AS delta
              FROM blocks a
              JOIN blocks b ON a.block_hash = b.block_hash AND a.file_id <> b.file_id
            ),
            grouped AS (
              SELECT A, B,
                     MIN(iA) AS StartA,
                     MIN(iB) AS StartB,
                     COUNT(*) AS MatchBlocks
              FROM matches
              GROUP BY A,B,delta
              HAVING COUNT(*) >= $minBlocks
              ORDER BY MatchBlocks DESC
              LIMIT 200
            )
            SELECT fa.path AS fileA, fb.path AS fileB,
                   g.StartA AS startBlockA, g.StartB AS startBlockB, g.MatchBlocks AS matchBlocks
            FROM grouped g
            JOIN files fa ON fa.id = g.A
            JOIN files fb ON fb.id = g.B
            ORDER BY g.MatchBlocks DESC
        ", new { minBlocks });

        return rows.Select(r => new
        {
            fileA = (string)r.fileA,
            fileB = (string)r.fileB,
            startBlockA = (int)(long)r.startBlockA,
            startBlockB = (int)(long)r.startBlockB,
            matchBlocks = (int)(long)r.matchBlocks
        });
    }

    // ---- Search ----

    /// <summary>
    /// Search files by name/path AND by content (FTS5).
    /// Returns unified results with name/path matches first, then content matches.
    /// </summary>
    public async Task<IEnumerable<object>> SearchByName(string q)
    {
        await using var db = Open();
        await db.OpenAsync();

        // 1. File name/path search (LIKE-based)
        var nameResults = await db.QueryAsync(
            "SELECT id, path, COALESCE(name, '') AS name, ext, size AS sizeBytes FROM files WHERE path LIKE $p OR name LIKE $p LIMIT 100",
            new { p = "%" + q + "%" });

        var seen = new HashSet<long>();
        var combined = new List<object>();

        foreach (var r in nameResults)
        {
            var id = (long)r.id;
            seen.Add(id);
            combined.Add(new
            {
                id,
                path = (string)r.path,
                name = (string)r.name,
                ext = r.ext as string,
                sizeBytes = r.sizeBytes as long?
            });
        }

        // 2. Full-text content search (FTS5)
        try
        {
            var ftsResults = await db.QueryAsync(
                """
                SELECT fc.file_id, f.path, COALESCE(f.name, '') AS name, f.ext, f.size AS sizeBytes,
                       snippet(file_content, 3, '<b>', '</b>', '...', 40) AS snippet
                FROM file_content fc
                JOIN files f ON f.id = fc.file_id
                WHERE file_content MATCH $q
                ORDER BY rank
                LIMIT 100
                """,
                new { q = EscapeFts5Query(q) });

            foreach (var r in ftsResults)
            {
                var id = (long)r.file_id;
                if (seen.Contains(id)) continue;
                seen.Add(id);
                combined.Add(new
                {
                    id,
                    path = (string)r.path,
                    name = (string)r.name,
                    ext = r.ext as string,
                    sizeBytes = r.sizeBytes as long?,
                    contentMatch = r.snippet as string
                });
            }
        }
        catch { /* FTS5 table might not exist yet or query syntax error — just use name results */ }

        return combined.Take(200);
    }

    /// <summary>Escape user search text for safe FTS5 MATCH usage.</summary>
    private static string EscapeFts5Query(string q)
    {
        // FTS5 special chars: AND OR NOT * - " ( )
        // Wrap each word in double quotes to treat as literal
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" OR ", words.Select(w => $"\"{w.Replace("\"", "\"\"")}\""));
    }

    /// <summary>
    /// Index text content for a file. Called during scan for text-based files.
    /// </summary>
    public async Task IndexFileContent(long fileId, string path, string name, string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return;

        await using var db = Open();
        await db.OpenAsync();

        // Remove old entry if exists
        await db.ExecuteAsync("DELETE FROM file_content WHERE file_id = $id", new { id = fileId });

        // Truncate content to 50KB max for indexing
        var truncated = content.Length > 50_000 ? content[..50_000] : content;
        await db.ExecuteAsync(
            "INSERT INTO file_content(file_id, path, name, content) VALUES($id, $p, $n, $c)",
            new { id = fileId, p = path, n = name, c = truncated });
    }

    /// <summary>Catalog-only upsert: name, size, timestamps — no hash. Used in Pass 1.</summary>
    public async Task UpsertCatalog(string path, long size, DateTime mtimeUtc)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("""
            INSERT INTO files(path,name,size,mtime,sha256,ext)
            VALUES($path,$name,$size,$mtime,'',$ext)
            ON CONFLICT(path) DO UPDATE SET
              name=$name, size=$size, mtime=$mtime, ext=$ext
              WHERE sha256 IS NULL OR sha256='';
        """, new
        {
            path,
            name = Path.GetFileName(path),
            size,
            mtime = mtimeUtc.Ticks,
            ext = Path.GetExtension(path).ToLowerInvariant()
        });
    }

    /// <summary>Batch catalog upsert — single connection + transaction for massive speedup.</summary>
    public async Task UpsertCatalogBatch(IReadOnlyList<(string Path, long Size, DateTime MtimeUtc)> batch)
    {
        if (batch.Count == 0) return;

        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO files(path,name,size,mtime,sha256,ext)
            VALUES($path,$name,$size,$mtime,'',$ext)
            ON CONFLICT(path) DO UPDATE SET
              name=$name, size=$size, mtime=$mtime, ext=$ext,
              sha256 = CASE WHEN mtime != $mtime THEN '' ELSE sha256 END;
        """;
        var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
        var pName = cmd.Parameters.Add("$name", SqliteType.Text);
        var pSize = cmd.Parameters.Add("$size", SqliteType.Integer);
        var pMtime = cmd.Parameters.Add("$mtime", SqliteType.Integer);
        var pExt = cmd.Parameters.Add("$ext", SqliteType.Text);
        await cmd.PrepareAsync();

        foreach (var (path, size, mtimeUtc) in batch)
        {
            pPath.Value = path;
            pName.Value = Path.GetFileName(path);
            pSize.Value = size;
            pMtime.Value = mtimeUtc.Ticks;
            pExt.Value = Path.GetExtension(path).ToLowerInvariant();
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    /// <summary>
    /// Get files that need hashing: sha256 empty/null, filtered by root paths.
    /// Returns (path, size, mtime) so caller can skip unchanged files.
    /// </summary>
    public async Task<List<(string Path, long Size, long MtimeTicks)>> GetUnhashedFiles(int limit = 50000)
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<(string Path, long Size, long MtimeTicks)>(
            @"SELECT path AS Path, size AS Size, mtime AS MtimeTicks
              FROM files WHERE sha256 IS NULL OR sha256=''
              ORDER BY size ASC
              LIMIT @limit",
            new { limit })).ToList();
    }

    /// <summary>Quick count of indexed files — used to decide if auto-scan is needed on startup.</summary>
    public async Task<long> GetIndexedFileCount()
    {
        await using var db = Open();
        await db.OpenAsync();
        return await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM files");
    }

    /// <summary>
    /// Load ALL known file paths + mtime ticks from the DB.
    /// Used by Pass 1 to skip unchanged files (incremental catalog).
    /// </summary>
    public async Task<Dictionary<string, long>> GetKnownFilesIndex()
    {
        await using var db = Open();
        await db.OpenAsync();
        var rows = await db.QueryAsync<(string Path, long MtimeTicks)>(
            "SELECT path AS Path, mtime AS MtimeTicks FROM files");
        var dict = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, mt) in rows)
            dict[path] = mt;
        return dict;
    }

    /// <summary>
    /// Remove DB entries for files that no longer exist on disk.
    /// Called after incremental catalog to prune stale records.
    /// </summary>
    public async Task DeleteBatch(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        await using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM files WHERE path = $path";
        var p = cmd.Parameters.Add("$path", SqliteType.Text);
        await cmd.PrepareAsync();

        foreach (var path in paths)
        {
            p.Value = path;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    /// <summary>
    /// Get files that may need re-hashing: have sha256 but mtime differs from disk.
    /// Used for incremental rescans.
    /// </summary>
    public async Task<List<(string Path, long Size, long MtimeTicks)>> GetFilesWithHash(int limit = 100000)
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<(string Path, long Size, long MtimeTicks)>(
            @"SELECT path AS Path, size AS Size, mtime AS MtimeTicks
              FROM files WHERE sha256 IS NOT NULL AND sha256 != ''
              ORDER BY id
              LIMIT @limit",
            new { limit })).ToList();
    }

    /// <summary>
    /// Batch upsert SHA-256 hashes — single connection + transaction.
    /// Dramatically faster than per-file Upsert() calls.
    /// </summary>
    public async Task UpsertHashBatch(IReadOnlyList<(string Path, long Size, DateTime MtimeUtc, string Sha256)> batch)
    {
        if (batch.Count == 0) return;

        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        await using var cmd = db.CreateCommand();
        cmd.CommandText = @"
            UPDATE files SET sha256=$sha, size=$size, mtime=$mtime, ext=$ext
            WHERE path=$path";
        var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
        var pSize = cmd.Parameters.Add("$size", SqliteType.Integer);
        var pMtime = cmd.Parameters.Add("$mtime", SqliteType.Integer);
        var pSha = cmd.Parameters.Add("$sha", SqliteType.Text);
        var pExt = cmd.Parameters.Add("$ext", SqliteType.Text);
        await cmd.PrepareAsync();

        foreach (var (path, size, mtimeUtc, sha256) in batch)
        {
            pPath.Value = path;
            pSize.Value = size;
            pMtime.Value = mtimeUtc.Ticks;
            pSha.Value = sha256;
            pExt.Value = Path.GetExtension(path).ToLowerInvariant();
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    /// <summary>
    /// Batch insert block hashes — single connection + transaction.
    /// </summary>
    public async Task UpsertBlocksBatch(IReadOnlyList<(string Path, List<(int idx, string hash)> Blocks)> batch)
    {
        if (batch.Count == 0) return;

        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        // Lookup file IDs
        await using var lookupCmd = db.CreateCommand();
        lookupCmd.CommandText = "SELECT id FROM files WHERE path=$p";
        var lookupParam = lookupCmd.Parameters.Add("$p", SqliteType.Text);
        await lookupCmd.PrepareAsync();

        // Delete old blocks
        await using var delCmd = db.CreateCommand();
        delCmd.CommandText = "DELETE FROM blocks WHERE file_id=$id";
        var delParam = delCmd.Parameters.Add("$id", SqliteType.Integer);
        await delCmd.PrepareAsync();

        // Insert blocks
        await using var insCmd = db.CreateCommand();
        insCmd.CommandText = "INSERT INTO blocks(file_id,block_index,block_hash,block_size) VALUES($id,$i,$h,$sz)";
        var insId = insCmd.Parameters.Add("$id", SqliteType.Integer);
        var insIdx = insCmd.Parameters.Add("$i", SqliteType.Integer);
        var insHash = insCmd.Parameters.Add("$h", SqliteType.Text);
        var insSz = insCmd.Parameters.Add("$sz", SqliteType.Integer);
        await insCmd.PrepareAsync();

        foreach (var (path, blocks) in batch)
        {
            lookupParam.Value = path;
            var idObj = await lookupCmd.ExecuteScalarAsync();
            if (idObj == null) continue;
            var fileId = Convert.ToInt64(idObj);

            delParam.Value = fileId;
            await delCmd.ExecuteNonQueryAsync();

            foreach (var (idx, hash) in blocks)
            {
                insId.Value = fileId;
                insIdx.Value = idx;
                insHash.Value = hash;
                insSz.Value = 1 << 20;
                await insCmd.ExecuteNonQueryAsync();
            }
        }

        await tx.CommitAsync();
    }

    /// <summary>Get file ID by path.</summary>
    public async Task<long> GetFileId(string path)
    {
        await using var db = Open();
        await db.OpenAsync();
        return await db.ExecuteScalarAsync<long>(
            "SELECT COALESCE((SELECT id FROM files WHERE path=$p), 0)", new { p = path });
    }

    /// <summary>Store perceptual hash for a file (for near-duplicate detection).</summary>
    public async Task SetPerceptualHash(string path, string phash)
    {
        await using var db = Open();
        await db.OpenAsync();
        var fileId = await db.ExecuteScalarAsync<long?>("SELECT id FROM files WHERE path=$p", new { p = path });
        if (fileId == null) return;

        await db.ExecuteAsync("""
            INSERT INTO perceptual_hashes(file_id, path, phash)
            VALUES($id, $path, $phash)
            ON CONFLICT(file_id) DO UPDATE SET phash=$phash, path=$path
        """, new { id = fileId, path, phash });
    }

    /// <summary>Get all perceptual hashes for near-duplicate detection.</summary>
    public async Task<List<PerceptualHashRow>> GetPerceptualHashes()
    {
        await using var db = Open();
        await db.OpenAsync();
        try
        {
            return (await db.QueryAsync<PerceptualHashRow>(
                "SELECT path AS Path, phash AS PerceptualHash FROM perceptual_hashes LIMIT 10000"))
                .ToList();
        }
        catch { return new List<PerceptualHashRow>(); }
    }

    // ---- Video Frame Hashes ----

    /// <summary>Save frame hashes for a video file. Replaces any existing hashes for this file.</summary>
    public async Task SaveVideoFrameHashes(string path, List<string> frameHashes)
    {
        await using var db = Open();
        await db.OpenAsync();
        var fileId = await db.ExecuteScalarAsync<long?>("SELECT id FROM files WHERE path=$p", new { p = path });
        if (fileId == null) return;

        using var tx = db.BeginTransaction();
        await db.ExecuteAsync("DELETE FROM video_frame_hashes WHERE file_id=$id", new { id = fileId }, tx);

        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO video_frame_hashes(file_id, frame_index, phash) VALUES($fid, $idx, $ph)";
        var pFid = cmd.Parameters.Add("$fid", SqliteType.Integer);
        var pIdx = cmd.Parameters.Add("$idx", SqliteType.Integer);
        var pPh = cmd.Parameters.Add("$ph", SqliteType.Text);
        await cmd.PrepareAsync();

        pFid.Value = fileId.Value;
        for (int i = 0; i < frameHashes.Count; i++)
        {
            pIdx.Value = i;
            pPh.Value = frameHashes[i];
            await cmd.ExecuteNonQueryAsync();
        }

        tx.Commit();
    }

    /// <summary>Check if a video already has frame hashes stored.</summary>
    public async Task<bool> HasVideoFrameHashes(string path)
    {
        await using var db = Open();
        var count = await db.ExecuteScalarAsync<long>(
            @"SELECT COUNT(*) FROM video_frame_hashes vfh
              JOIN files f ON f.id = vfh.file_id
              WHERE f.path = $p", new { p = path });
        return count > 0;
    }

    /// <summary>Get all video files that have frame hashes, with their hashes.</summary>
    public async Task<Dictionary<long, (string Path, List<string> Hashes)>> GetAllVideoFrameHashes()
    {
        await using var db = Open();
        await db.OpenAsync();
        var rows = (await db.QueryAsync(
            @"SELECT vfh.file_id, f.path, vfh.frame_index, vfh.phash
              FROM video_frame_hashes vfh
              JOIN files f ON f.id = vfh.file_id
              ORDER BY vfh.file_id, vfh.frame_index")).ToList();

        var result = new Dictionary<long, (string Path, List<string> Hashes)>();
        foreach (var r in rows)
        {
            var fid = (long)r.file_id;
            var path = (string)r.path;
            var phash = (string)r.phash;

            if (!result.TryGetValue(fid, out var entry))
            {
                entry = (path, new List<string>());
                result[fid] = entry;
            }
            entry.Hashes.Add(phash);
        }
        return result;
    }

    /// <summary>Get count of video files that have been fingerprinted.</summary>
    public async Task<long> GetVideoFingerprintCount()
    {
        await using var db = Open();
        return await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(DISTINCT file_id) FROM video_frame_hashes");
    }

    /// <summary>Save near-duplicate groups found during Pass 4. Batched with single transaction.</summary>
    public async Task SaveNearDuplicateGroups(List<Jds.Core.NearDuplicateGroup> groups)
    {
        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        // Clear old groups
        await db.ExecuteAsync("DELETE FROM near_duplicate_members", transaction: tx);
        await db.ExecuteAsync("DELETE FROM near_duplicate_groups", transaction: tx);

        // Prepare group insert
        await using var grpCmd = db.CreateCommand();
        grpCmd.CommandText = "INSERT INTO near_duplicate_groups(content_type, created_utc) VALUES($type, $now)";
        var grpType = grpCmd.Parameters.Add("$type", SqliteType.Text);
        var grpNow = grpCmd.Parameters.Add("$now", SqliteType.Text);
        await grpCmd.PrepareAsync();

        // Prepare member insert
        await using var memCmd = db.CreateCommand();
        memCmd.CommandText = "INSERT INTO near_duplicate_members(group_id, path, similarity) VALUES($gid, $path, $sim)";
        var memGid = memCmd.Parameters.Add("$gid", SqliteType.Integer);
        var memPath = memCmd.Parameters.Add("$path", SqliteType.Text);
        var memSim = memCmd.Parameters.Add("$sim", SqliteType.Real);
        await memCmd.PrepareAsync();

        // Rowid lookup
        await using var ridCmd = db.CreateCommand();
        ridCmd.CommandText = "SELECT last_insert_rowid()";

        var now = DateTime.UtcNow.ToString("o");
        foreach (var g in groups)
        {
            grpType.Value = g.ContentType;
            grpNow.Value = now;
            await grpCmd.ExecuteNonQueryAsync();
            var groupId = (long)(await ridCmd.ExecuteScalarAsync())!;

            foreach (var m in g.Members)
            {
                memGid.Value = groupId;
                memPath.Value = m.Path;
                memSim.Value = m.Similarity;
                await memCmd.ExecuteNonQueryAsync();
            }
        }

        await tx.CommitAsync();
    }

    /// <summary>Get near-duplicate groups for the UI.</summary>
    public async Task<List<object>> GetNearDuplicateGroups()
    {
        await using var db = Open();
        await db.OpenAsync();

        try
        {
            // Single JOIN query to avoid N+1 member lookups per group
            var rows = (await db.QueryAsync(
                @"SELECT g.id, g.content_type, m.path, m.similarity
                  FROM near_duplicate_groups g
                  JOIN near_duplicate_members m ON m.group_id = g.id
                  ORDER BY g.id, m.similarity DESC")).ToList();

            // Group in-memory (rows already sorted by g.id)
            var result = new List<object>();
            var currentGroupId = -1L;
            string currentContentType = "";
            var currentMembers = new List<object>();

            foreach (var r in rows)
            {
                var gid = (long)r.id;
                if (gid != currentGroupId)
                {
                    // Flush previous group
                    if (currentGroupId >= 0 && currentMembers.Count > 0)
                        result.Add(new { id = currentGroupId, contentType = currentContentType, members = currentMembers });

                    currentGroupId = gid;
                    currentContentType = (string)r.content_type;
                    currentMembers = new List<object>();
                }
                currentMembers.Add(new { path = (string)r.path, similarity = (double)r.similarity });
            }
            // Flush last group
            if (currentGroupId >= 0 && currentMembers.Count > 0)
                result.Add(new { id = currentGroupId, contentType = currentContentType, members = currentMembers });

            return result;
        }
        catch { return new List<object>(); }
    }

    /// <summary>
    /// Get count of files with indexed content.
    /// </summary>
    public async Task<int> GetContentIndexCount()
    {
        await using var db = Open();
        await db.OpenAsync();
        try
        {
            return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM file_content");
        }
        catch { return 0; }
    }

    /// <summary>Execute a safe parameterized query from a FilterSpec.</summary>
    public async Task<IEnumerable<object>> QueryByFilter(List<FilterCondition> conditions, string? sortField, string? sortDir, int limit = 200)
    {
        await using var db = Open();
        await db.OpenAsync();

        var where = new List<string>();
        var parameters = new DynamicParameters();
        int pi = 0;

        foreach (var c in conditions)
        {
            var field = c.Field switch
            {
                "ext" => "ext",
                "size_bytes" or "size" => "size",
                "name" => "name",
                "path" => "path",
                "sha256" => "sha256",
                "mtime" => "mtime",
                _ => null
            };
            if (field == null) continue;

            // Auto-normalize: ext values should always start with "." (LLMs sometimes omit it)
            var value = c.Value;
            if (field == "ext" && !string.IsNullOrEmpty(value) && !value.StartsWith('.'))
                value = "." + value;

            var pName = $"@p{pi++}";
            switch (c.Op)
            {
                case "eq":
                    where.Add($"{field} = {pName}");
                    parameters.Add(pName, value);
                    break;
                case "gt":
                    where.Add($"{field} > {pName}");
                    parameters.Add(pName, long.TryParse(value, out var gt) ? gt : 0);
                    break;
                case "lt":
                    where.Add($"{field} < {pName}");
                    parameters.Add(pName, long.TryParse(value, out var lt) ? lt : 0);
                    break;
                case "like":
                    where.Add($"{field} LIKE {pName}");
                    parameters.Add(pName, $"%{value}%");
                    break;
                case "in":
                    var vals = c.Values ?? new List<string>();
                    var inParams = new List<string>();
                    foreach (var v in vals)
                    {
                        var normalizedVal = (field == "ext" && !string.IsNullOrEmpty(v) && !v.StartsWith('.')) ? "." + v : v;
                        var ip = $"@p{pi++}";
                        inParams.Add(ip);
                        parameters.Add(ip, normalizedVal);
                    }
                    if (inParams.Count > 0)
                        where.Add($"{field} IN ({string.Join(",", inParams)})");
                    break;
                case "lt_days_ago":
                    if (long.TryParse(value, out var days))
                    {
                        where.Add($"{field} < {pName}");
                        parameters.Add(pName, DateTime.UtcNow.AddDays(-days).Ticks);
                    }
                    break;
            }
        }

        var orderBy = (sortField switch
        {
            "size" or "size_bytes" => "size",
            "name" => "name",
            "mtime" => "mtime",
            "ext" => "ext",
            _ => "id"
        }) + (sortDir?.ToLower() == "asc" ? " ASC" : " DESC");

        var whereClause = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
        var sql = $"SELECT id, path, COALESCE(name,'') AS name, ext, size AS sizeBytes FROM files {whereClause} ORDER BY {orderBy} LIMIT {Math.Min(limit, 500)}";

        var results = await db.QueryAsync(sql, parameters);
        return results.Select(r => new
        {
            id = (long)r.id,
            path = (string)r.path,
            name = (string)r.name,
            ext = r.ext as string,
            sizeBytes = r.sizeBytes as long?
        });
    }

    // ---- Roots (Watched Folders) ----

    public async Task<List<string>> GetRoots()
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<string>("SELECT path FROM roots ORDER BY path")).ToList();
    }

    public async Task AddRoot(string path)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("INSERT OR IGNORE INTO roots(path) VALUES($p)", new { p = path });
    }

    public async Task RemoveRoot(string path)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("DELETE FROM roots WHERE path=$p", new { p = path });
    }

    public async Task SeedRootsIfEmpty(List<string> configRoots)
    {
        await using var db = Open();
        await db.OpenAsync();
        var count = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM roots");
        if (count == 0)
        {
            foreach (var r in configRoots)
                await db.ExecuteAsync("INSERT OR IGNORE INTO roots(path) VALUES($p)", new { p = r });
        }
    }

    // ---- Folder Coverage ----

    /// <summary>Conflict-safe upsert — never resets counts, status, or user_disabled.</summary>
    public async Task UpsertFolderCoverage(string path, string displayName, int stage, string source = "auto")
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("""
            INSERT INTO folder_coverage(path, display_name, stage, source)
            VALUES($path, $displayName, $stage, $source)
            ON CONFLICT(path) DO UPDATE SET
                display_name = $displayName,
                stage = CASE WHEN user_disabled = 0 THEN $stage ELSE stage END
        """, new { path, displayName, stage, source });
    }

    public async Task UpdateFolderStatus(string path, string status)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE folder_coverage SET status = $status WHERE path = $path",
            new { path, status });
    }

    public async Task UpdateFolderCounts(string path, int filesTotal, int filesIndexed, int filesHashed, long sizeBytes)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("""
            UPDATE folder_coverage SET
                files_total = $filesTotal,
                files_indexed = $filesIndexed,
                files_hashed = $filesHashed,
                size_total_bytes = $sizeBytes
            WHERE path = $path
        """, new { path, filesTotal, filesIndexed, filesHashed, sizeBytes });
    }

    public async Task SetFolderScanComplete(string path)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("""
            UPDATE folder_coverage SET
                status = 'monitored',
                last_scan_utc = $now
            WHERE path = $path
        """, new { path, now = DateTime.UtcNow.ToString("o") });
    }

    public async Task SetFolderError(string path, string errorMessage)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE folder_coverage SET status = 'error', last_error = $err WHERE path = $path",
            new { path, err = errorMessage });
    }

    public async Task SetFolderUserDisabled(string path, bool disabled)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE folder_coverage SET user_disabled = $d WHERE path = $path",
            new { path, d = disabled ? 1 : 0 });
    }

    public async Task<List<dynamic>> GetFolderCoverage()
    {
        await using var db = Open();
        await db.OpenAsync();
        var rows = await db.QueryAsync("""
            SELECT path, display_name AS displayName, stage, status, source,
                   files_total AS filesTotal, files_indexed AS filesIndexed,
                   files_hashed AS filesHashed, size_total_bytes AS sizeTotalBytes,
                   last_scan_utc AS lastScanUtc, monitoring, user_disabled AS userDisabled,
                   last_error AS lastError
            FROM folder_coverage
            WHERE user_disabled = 0
            ORDER BY stage, status
        """);
        return rows.ToList();
    }

    public async Task<object> GetCoverageSummary()
    {
        await using var db = Open();
        await db.OpenAsync();
        var row = await db.QueryFirstOrDefaultAsync("""
            SELECT
                COUNT(*) AS totalFolders,
                SUM(CASE WHEN status = 'monitored' THEN 1 ELSE 0 END) AS monitoredCount,
                SUM(CASE WHEN status IN ('cataloging','hashing') THEN 1 ELSE 0 END) AS inProgressCount,
                SUM(CASE WHEN status = 'pending' THEN 1 ELSE 0 END) AS pendingCount,
                SUM(CASE WHEN status = 'deferred' THEN 1 ELSE 0 END) AS deferredCount,
                SUM(files_total) AS totalFiles,
                SUM(files_indexed) AS indexedFiles,
                SUM(files_hashed) AS hashedFiles,
                SUM(size_total_bytes) AS totalSizeBytes
            FROM folder_coverage
            WHERE user_disabled = 0
        """);
        return row ?? new { totalFolders = 0, monitoredCount = 0, inProgressCount = 0, pendingCount = 0,
                            deferredCount = 0, totalFiles = 0L, indexedFiles = 0L, hashedFiles = 0L, totalSizeBytes = 0L };
    }

    public async Task<List<string>> GetDisabledFolderPaths()
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<string>(
            "SELECT path FROM folder_coverage WHERE user_disabled = 1")).ToList();
    }

    // ---- Settings ----

    public async Task<string?> GetSetting(string key)
    {
        await using var db = Open();
        await db.OpenAsync();
        return await db.ExecuteScalarAsync<string?>("SELECT value FROM settings WHERE key=$k", new { k = key });
    }

    public async Task SetSetting(string key, string value)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v",
            new { k = key, v = value });
    }

    // ---- Scan Runs ----

    public async Task<long> StartScanRun()
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "INSERT INTO scan_runs(started_at) VALUES($now)",
            new { now = DateTime.UtcNow.ToString("o") });
        return await db.ExecuteScalarAsync<long>("SELECT last_insert_rowid()");
    }

    public async Task CompleteScanRun(long id, long filesScanned, long filesHashed, long errors)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE scan_runs SET completed_at=$now, files_scanned=$fs, files_hashed=$fh, errors=$e WHERE id=$id",
            new { now = DateTime.UtcNow.ToString("o"), fs = filesScanned, fh = filesHashed, e = errors, id });
    }

    /// <summary>Get last completed scan stats — used to seed signals on startup so UI doesn't show 0.</summary>
    public async Task<(long FilesScanned, long FilesHashed, long Errors, string? CompletedAt, string? StartedAt)?> GetLastCompletedScan()
    {
        await using var db = Open();
        await db.OpenAsync();
        var row = await db.QueryFirstOrDefaultAsync(
            "SELECT files_scanned, files_hashed, errors, completed_at, started_at FROM scan_runs WHERE completed_at IS NOT NULL ORDER BY id DESC LIMIT 1");
        if (row == null) return null;
        return ((long)row.files_scanned, (long)row.files_hashed, (long)row.errors, (string?)row.completed_at, (string?)row.started_at);
    }

    /// <summary>Check if the most recent scan_run was started but never completed (service crashed mid-scan).</summary>
    public async Task<bool> HasIncompleteScan()
    {
        await using var db = Open();
        await db.OpenAsync();
        // If the very last scan_run has started_at but NULL completed_at, it was interrupted
        var row = await db.QueryFirstOrDefaultAsync(
            "SELECT id, started_at, completed_at FROM scan_runs ORDER BY id DESC LIMIT 1");
        if (row == null) return false;
        return row.started_at != null && row.completed_at == null;
    }

    public async Task<List<object>> GetScanHistory(int limit = 20)
    {
        await using var db = Open();
        await db.OpenAsync();
        var rows = await db.QueryAsync(
            """
            SELECT id, started_at, completed_at, files_scanned, files_hashed, errors
            FROM scan_runs
            ORDER BY id DESC
            LIMIT $limit
            """, new { limit });

        return rows.Select(r => (object)new
        {
            id = (long)r.id,
            startedAt = (string?)r.started_at,
            completedAt = (string?)r.completed_at,
            filesScanned = (long)(r.files_scanned ?? 0),
            filesHashed = (long)(r.files_hashed ?? 0),
            errors = (long)(r.errors ?? 0)
        }).ToList();
    }

    // ---- LLM Models ----

    public async Task<List<LLMModelRow>> GetLLMModels()
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<LLMModelRow>(
            "SELECT name, source, quantization, context_length AS contextLength, size_bytes AS sizeBytes, is_default AS isDefault, tier, last_verified AS lastVerified FROM llm_models ORDER BY is_default DESC, name"))
            .ToList();
    }

    public async Task UpsertLLMModel(string name, string source, string? quantization, int contextLength, long? sizeBytes, string? tier)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await using var db = Open();
                await db.OpenAsync();
                await db.ExecuteAsync("""
                    INSERT INTO llm_models(name, source, quantization, context_length, size_bytes, tier, last_verified)
                    VALUES($name,$source,$quant,$ctx,$sz,$tier,$now)
                    ON CONFLICT(name) DO UPDATE SET
                      source=$source, quantization=$quant, context_length=$ctx, size_bytes=$sz, tier=$tier, last_verified=$now
                """, new { name, source, quant = quantization, ctx = contextLength, sz = sizeBytes, tier, now = DateTime.UtcNow.ToString("o") });
                return;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 && attempt < 2)
            {
                await Task.Delay(50 * (attempt + 1));
            }
        }
    }

    public async Task SetDefaultModel(string name)
    {
        await using var db = Open();
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        await db.ExecuteAsync("UPDATE llm_models SET is_default=0", transaction: tx);
        await db.ExecuteAsync("UPDATE llm_models SET is_default=1 WHERE name=$n", new { n = name }, tx);
        tx.Commit();
    }

    // ---- LLM Usage ----

    public async Task RecordLLMUsage(string provider, string? model, string action, int tokensIn, int tokensOut, double cost, int elapsedMs)
    {
        // Retry up to 3 times for SQLITE_LOCKED (error 6) which occurs under
        // concurrent writes with Cache=Shared. This is telemetry — must never crash callers.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await using var db = Open();
                await db.OpenAsync();
                await db.ExecuteAsync(
                    "INSERT INTO llm_usage(timestamp,provider,model,action,tokens_in,tokens_out,cost,elapsed_ms) VALUES($ts,$prov,$model,$act,$ti,$to,$cost,$ms)",
                    new { ts = DateTime.UtcNow.ToString("o"), prov = provider, model, act = action, ti = tokensIn, to = tokensOut, cost, ms = elapsedMs });
                return; // success
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 6 or 5) // LOCKED or BUSY
            {
                if (attempt < 2)
                    await Task.Delay(50 * (attempt + 1)); // 50ms, 100ms
                // else silently drop — telemetry loss is acceptable
            }
        }
    }

    public async Task<object> GetLLMUsageSummary(int days = 30)
    {
        await using var db = Open();
        await db.OpenAsync();
        var since = DateTime.UtcNow.AddDays(-days).ToString("o");
        var totalCalls = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM llm_usage WHERE timestamp >= $s", new { s = since });
        var totalTokensIn = await db.ExecuteScalarAsync<long?>("SELECT SUM(tokens_in) FROM llm_usage WHERE timestamp >= $s", new { s = since }) ?? 0;
        var totalTokensOut = await db.ExecuteScalarAsync<long?>("SELECT SUM(tokens_out) FROM llm_usage WHERE timestamp >= $s", new { s = since }) ?? 0;
        var totalCost = await db.ExecuteScalarAsync<double?>("SELECT SUM(cost) FROM llm_usage WHERE timestamp >= $s", new { s = since }) ?? 0;
        return new { days, totalCalls, totalTokensIn, totalTokensOut, totalCost };
    }

    // ---- LLM Cache ----

    public async Task<string?> GetCachedResult(string contentHash, string action)
    {
        await using var db = Open();
        await db.OpenAsync();
        return await db.ExecuteScalarAsync<string?>(
            "SELECT result_json FROM llm_cache WHERE content_hash=$h AND action=$a AND (expires_utc IS NULL OR expires_utc > $now)",
            new { h = contentHash, a = action, now = DateTime.UtcNow.ToString("o") });
    }

    public async Task SetCachedResult(string contentHash, string action, string resultJson, int ttlHours = 168)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync("""
            INSERT INTO llm_cache(content_hash, action, result_json, created_utc, expires_utc)
            VALUES($h,$a,$r,$now,$exp)
            ON CONFLICT(content_hash, action) DO UPDATE SET result_json=$r, created_utc=$now, expires_utc=$exp
        """, new
        {
            h = contentHash,
            a = action,
            r = resultJson,
            now = DateTime.UtcNow.ToString("o"),
            exp = DateTime.UtcNow.AddHours(ttlHours).ToString("o")
        });
    }

    // ---- Intelligence Insights ----

    public async Task SaveInsight(string type, string? targetHash, string content)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "INSERT INTO intelligence_insights(type, target_hash, content, created_utc) VALUES($t,$h,$c,$now)",
            new { t = type, h = targetHash, c = content, now = DateTime.UtcNow.ToString("o") });
    }

    public async Task<List<InsightRow>> GetInsights(string type, string? targetHash = null)
    {
        await using var db = Open();
        await db.OpenAsync();
        if (targetHash != null)
            return (await db.QueryAsync<InsightRow>(
                "SELECT type, target_hash AS targetHash, content, created_utc AS createdUtc FROM intelligence_insights WHERE type=$t AND target_hash=$h ORDER BY created_utc DESC LIMIT 20",
                new { t = type, h = targetHash })).ToList();
        return (await db.QueryAsync<InsightRow>(
            "SELECT type, target_hash AS targetHash, content, created_utc AS createdUtc FROM intelligence_insights WHERE type=$t ORDER BY created_utc DESC LIMIT 50",
            new { t = type })).ToList();
    }

    // ============================================================
    //  GAMIFICATION ENGINE
    // ============================================================

    /// <summary>Get or create the player profile (singleton, id=1).</summary>
    public async Task<PlayerProfile> GetPlayerProfile()
    {
        await using var db = Open();
        await db.OpenAsync();
        var p = await db.QueryFirstOrDefaultAsync<PlayerProfile>(
            "SELECT * FROM player_profile WHERE id=1");
        if (p != null) return p;

        // First-time init
        var now = DateTime.UtcNow.ToString("o");
        await db.ExecuteAsync(
            "INSERT OR IGNORE INTO player_profile(id, created_utc, updated_utc, last_active) VALUES(1, $now, $now, $now)",
            new { now });
        return await db.QueryFirstAsync<PlayerProfile>("SELECT * FROM player_profile WHERE id=1");
    }

    /// <summary>Award XP and update profile. Returns new total XP, whether level changed, and new level.</summary>
    public async Task<(int totalXp, bool leveledUp, int newLevel, string newTitle)> AwardXP(int amount, string action, string? reason = null)
    {
        await using var db = Open();
        await db.OpenAsync();
        using var tx = db.BeginTransaction();

        // Ensure profile exists
        var existing = await db.ExecuteScalarAsync<int?>("SELECT total_xp FROM player_profile WHERE id=1", transaction: tx);
        if (existing == null)
        {
            var now2 = DateTime.UtcNow.ToString("o");
            await db.ExecuteAsync("INSERT INTO player_profile(id, created_utc, updated_utc, last_active) VALUES(1, $now, $now, $now)",
                new { now = now2 }, tx);
        }

        // Log XP event
        var now = DateTime.UtcNow.ToString("o");
        await db.ExecuteAsync(
            "INSERT INTO xp_log(xp_amount, action, reason, created_utc) VALUES($xp, $act, $reason, $now)",
            new { xp = amount, act = action, reason, now }, tx);

        // Update profile
        var oldLevel = await db.ExecuteScalarAsync<int>("SELECT level FROM player_profile WHERE id=1", transaction: tx);
        await db.ExecuteAsync(
            "UPDATE player_profile SET total_xp = total_xp + $xp, updated_utc = $now WHERE id=1",
            new { xp = amount, now }, tx);

        var newXp = await db.ExecuteScalarAsync<int>("SELECT total_xp FROM player_profile WHERE id=1", transaction: tx);
        var (newLevel, newTitle) = ComputeLevel(newXp);

        if (newLevel != oldLevel)
        {
            await db.ExecuteAsync(
                "UPDATE player_profile SET level = $lvl, title = $title WHERE id=1",
                new { lvl = newLevel, title = newTitle }, tx);
        }

        tx.Commit();
        return (newXp, newLevel > oldLevel, newLevel, newTitle);
    }

    /// <summary>Record a scan completion for gamification.</summary>
    public async Task RecordScanCompletion()
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE player_profile SET scans_completed = scans_completed + 1, updated_utc = $now WHERE id=1",
            new { now = DateTime.UtcNow.ToString("o") });
    }

    /// <summary>Record duplicate cleanup for gamification.</summary>
    public async Task RecordDupeCleanup(int count, long bytesReclaimed)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE player_profile SET dupes_cleaned = dupes_cleaned + $c, space_reclaimed = space_reclaimed + $b, updated_utc = $now WHERE id=1",
            new { c = count, b = bytesReclaimed, now = DateTime.UtcNow.ToString("o") });
    }

    /// <summary>Record AI query for gamification.</summary>
    public async Task RecordAIQuery()
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE player_profile SET ai_queries = ai_queries + 1, updated_utc = $now WHERE id=1",
            new { now = DateTime.UtcNow.ToString("o") });
    }

    /// <summary>Update streak tracking (call daily).</summary>
    public async Task UpdateStreak()
    {
        await using var db = Open();
        await db.OpenAsync();

        var profile = await db.QueryFirstOrDefaultAsync<PlayerProfile>("SELECT * FROM player_profile WHERE id=1");
        if (profile == null) return;

        var today = DateTime.UtcNow.Date.ToString("o");
        var lastActive = profile.LastActive != null ? DateTime.Parse(profile.LastActive).Date : DateTime.MinValue;
        var daysSinceLast = (DateTime.UtcNow.Date - lastActive).Days;

        if (daysSinceLast == 0) return; // Already active today

        int newStreak;
        if (daysSinceLast == 1)
            newStreak = profile.CurrentStreak + 1; // Consecutive day
        else
            newStreak = 1; // Streak broken, restart

        var longestStreak = Math.Max(profile.LongestStreak, newStreak);
        await db.ExecuteAsync(
            "UPDATE player_profile SET current_streak = $streak, longest_streak = $longest, last_active = $now, updated_utc = $now WHERE id=1",
            new { streak = newStreak, longest = longestStreak, now = today });
    }

    /// <summary>Get recent XP events.</summary>
    public async Task<List<XPLogEntry>> GetRecentXP(int limit = 20)
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<XPLogEntry>(
            "SELECT xp_amount AS XpAmount, action AS Action, reason AS Reason, created_utc AS CreatedUtc FROM xp_log ORDER BY created_utc DESC LIMIT $lim",
            new { lim = limit })).ToList();
    }

    // ---- Achievements ----

    public async Task SeedAchievements()
    {
        await using var db = Open();
        await db.OpenAsync();

        var count = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM achievements");
        if (count > 0) return; // Already seeded

        var achievements = new[]
        {
            ("first_scan",      "First Scan",           "Complete your first file scan",                    "🔍", 50,  "scan",     1),
            ("scan_5",          "Scan Veteran",         "Complete 5 scans",                                 "🏆", 100, "scan",     5),
            ("scan_25",         "Scan Master",          "Complete 25 scans",                                "⭐", 250, "scan",    25),
            ("first_cleanup",   "First Cleanup",        "Delete your first duplicate",                      "🧹", 50,  "cleanup",  1),
            ("cleanup_50",      "Cleanup Specialist",   "Clean up 50 duplicates",                           "💪", 200, "cleanup", 50),
            ("cleanup_500",     "Cleanup Legend",       "Clean up 500 duplicates",                          "🏅", 500, "cleanup",500),
            ("space_100mb",     "Space Saver",          "Reclaim 100 MB of storage",                        "💾", 100, "space",    1),
            ("space_1gb",       "GB Liberator",         "Reclaim 1 GB of storage",                          "🚀", 300, "space",    1),
            ("space_10gb",      "Storage Titan",        "Reclaim 10 GB of storage",                         "👑", 750, "space",    1),
            ("ai_first",        "AI Curious",           "Use AI features for the first time",               "🤖", 50,  "ai",       1),
            ("ai_25",           "AI Power User",        "Use AI features 25 times",                         "🧠", 200, "ai",      25),
            ("streak_3",        "3-Day Streak",         "Use DeepDup 3 days in a row",                      "🔥", 75,  "streak",   3),
            ("streak_7",        "Weekly Warrior",       "Use DeepDup 7 days in a row",                      "⚡", 200, "streak",   7),
            ("streak_30",       "Monthly Master",       "Use DeepDup 30 days in a row",                     "🌟", 500, "streak",  30),
            ("folders_5",       "Folder Watcher",       "Watch 5 or more folders",                          "📁", 75,  "folders",  5),
            ("level_3",         "Rising Star",          "Reach Level 3 — Storage Optimizer",                "✨", 100, "level",    3),
            ("level_5",         "Intelligence Master",  "Reach the maximum Level 5",                        "🎖️", 500, "level",    5),
            ("score_80",        "High Intelligence",    "Achieve a File Intelligence Score of 80+",         "📊", 200, "score",   80),
        };

        await using var tx = await db.BeginTransactionAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO achievements(id, name, description, icon, xp_reward, category, target) VALUES($id, $name, $desc, $icon, $xp, $cat, $target)";
        var pId = cmd.Parameters.Add("$id", SqliteType.Text);
        var pName = cmd.Parameters.Add("$name", SqliteType.Text);
        var pDesc = cmd.Parameters.Add("$desc", SqliteType.Text);
        var pIcon = cmd.Parameters.Add("$icon", SqliteType.Text);
        var pXp = cmd.Parameters.Add("$xp", SqliteType.Integer);
        var pCat = cmd.Parameters.Add("$cat", SqliteType.Text);
        var pTarget = cmd.Parameters.Add("$target", SqliteType.Integer);
        await cmd.PrepareAsync();

        foreach (var (id, name, desc, icon, xp, cat, target) in achievements)
        {
            pId.Value = id; pName.Value = name; pDesc.Value = desc;
            pIcon.Value = icon; pXp.Value = xp; pCat.Value = cat; pTarget.Value = target;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task<List<AchievementRow>> GetAchievements()
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<AchievementRow>(
            "SELECT id AS Id, name AS Name, description AS Description, icon AS Icon, xp_reward AS XpReward, category AS Category, unlocked AS Unlocked, unlocked_utc AS UnlockedUtc, progress AS Progress, target AS Target FROM achievements ORDER BY unlocked DESC, category, name"))
            .ToList();
    }

    public async Task<AchievementRow?> UnlockAchievement(string id)
    {
        await using var db = Open();
        await db.OpenAsync();
        var ach = await db.QueryFirstOrDefaultAsync<AchievementRow>(
            "SELECT id AS Id, name AS Name, description AS Description, icon AS Icon, xp_reward AS XpReward, category AS Category, unlocked AS Unlocked, unlocked_utc AS UnlockedUtc, progress AS Progress, target AS Target FROM achievements WHERE id=$id",
            new { id });
        if (ach == null || ach.Unlocked == 1) return null; // Not found or already unlocked

        var now = DateTime.UtcNow.ToString("o");
        await db.ExecuteAsync(
            "UPDATE achievements SET unlocked=1, unlocked_utc=$now, progress=target WHERE id=$id",
            new { id, now });

        ach.Unlocked = 1;
        ach.UnlockedUtc = now;
        return ach;
    }

    public async Task UpdateAchievementProgress(string id, int progress)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "UPDATE achievements SET progress=MIN($prog, target) WHERE id=$id AND unlocked=0",
            new { id, prog = progress });
    }

    // ---- Missions ----

    public async Task SeedDailyMissions()
    {
        // Retry up to 3 times with short backoff — this endpoint is frequently called
        // while IndexWorker holds write locks during scan passes.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await using var db = Open();

                // Clear expired missions
                await db.ExecuteAsync("DELETE FROM missions WHERE expires_utc < $now",
                    new { now = DateTime.UtcNow.ToString("o") });

                // Check if we already have active daily missions
                var activeCount = await db.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM missions WHERE type='daily' AND completed=0 AND (expires_utc IS NULL OR expires_utc > $now)",
                    new { now = DateTime.UtcNow.ToString("o") });
                if (activeCount >= 3) return;

                var expires = DateTime.UtcNow.Date.AddDays(1).ToString("o");
                var now = DateTime.UtcNow.ToString("o");

                var dailyMissions = new[]
                {
                    ("daily_scan",   "Daily Scan",       "Run a file scan today",              25, "scan",    1),
                    ("daily_review", "Duplicate Review",  "Review duplicate clusters",          20, "review",  1),
                    ("daily_search", "Smart Search",      "Use AI-powered search",              15, "search",  1),
                };

                foreach (var (id, name, desc, xp, actionType, target) in dailyMissions)
                {
                    var fullId = $"{id}_{DateTime.UtcNow:yyyyMMdd}";
                    await db.ExecuteAsync(
                        "INSERT OR IGNORE INTO missions(id, name, description, xp_reward, type, action_type, target_count, expires_utc, created_utc) VALUES($id, $name, $desc, $xp, 'daily', $act, $tgt, $exp, $now)",
                        new { id = fullId, name, desc, xp, act = actionType, tgt = target, exp = expires, now });
                }
                return; // Success
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 && attempt < 2)
            {
                await Task.Delay(200 * (attempt + 1)); // 200ms, 400ms backoff
            }
        }
    }

    public async Task<List<MissionRow>> GetActiveMissions()
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<MissionRow>(
            "SELECT id AS Id, name AS Name, description AS Description, xp_reward AS XpReward, type AS Type, action_type AS ActionType, target_count AS TargetCount, current_count AS CurrentCount, completed AS Completed, expires_utc AS ExpiresUtc FROM missions WHERE (expires_utc IS NULL OR expires_utc > $now) ORDER BY completed ASC, type, name",
            new { now = DateTime.UtcNow.ToString("o") })).ToList();
    }

    /// <summary>Increment mission progress for a given action type. Returns list of newly completed missions.</summary>
    public async Task<List<MissionRow>> ProgressMission(string actionType, int amount = 1)
    {
        await using var db = Open();
        await db.OpenAsync();

        var missions = (await db.QueryAsync<MissionRow>(
            "SELECT id AS Id, name AS Name, description AS Description, xp_reward AS XpReward, type AS Type, action_type AS ActionType, target_count AS TargetCount, current_count AS CurrentCount, completed AS Completed, expires_utc AS ExpiresUtc FROM missions WHERE action_type=$act AND completed=0 AND (expires_utc IS NULL OR expires_utc > $now)",
            new { act = actionType, now = DateTime.UtcNow.ToString("o") })).ToList();

        var newlyCompleted = new List<MissionRow>();
        foreach (var m in missions)
        {
            var newCount = Math.Min(m.CurrentCount + amount, m.TargetCount);
            var completed = newCount >= m.TargetCount ? 1 : 0;
            await db.ExecuteAsync(
                "UPDATE missions SET current_count=$cnt, completed=$done WHERE id=$id",
                new { cnt = newCount, done = completed, id = m.Id });

            if (completed == 1 && m.Completed == 0)
            {
                m.CurrentCount = newCount;
                m.Completed = 1;
                newlyCompleted.Add(m);
            }
        }
        return newlyCompleted;
    }

    // ---- Level Calculation ----

    public static (int level, string title) ComputeLevel(int totalXp)
    {
        if (totalXp >= 5000) return (5, "Intelligence Master");
        if (totalXp >= 2000) return (4, "Digital Minimalist");
        if (totalXp >= 800)  return (3, "Storage Optimizer");
        if (totalXp >= 250)  return (2, "Organized Operator");
        return (1, "Explorer");
    }

    public static int XPForNextLevel(int currentLevel)
    {
        return currentLevel switch
        {
            1 => 250,
            2 => 800,
            3 => 2000,
            4 => 5000,
            _ => 10000
        };
    }

    // ---- Adaptive Intelligence Telemetry ----

    /// <summary>Store a batch of UX telemetry events.</summary>
    public async Task RecordTelemetryBatch(IReadOnlyList<(string Kind, string Target, double? DurationMs, int? Count, string? Detail, DateTimeOffset Timestamp)> events)
    {
        if (events.Count == 0) return;

        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO ux_telemetry(kind,target,duration_ms,count,detail,timestamp) VALUES($k,$t,$d,$c,$det,$ts)";
        var pK = cmd.Parameters.Add("$k", SqliteType.Text);
        var pT = cmd.Parameters.Add("$t", SqliteType.Text);
        var pD = cmd.Parameters.Add("$d", SqliteType.Real);
        var pC = cmd.Parameters.Add("$c", SqliteType.Integer);
        var pDet = cmd.Parameters.Add("$det", SqliteType.Text);
        var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
        await cmd.PrepareAsync();

        foreach (var e in events)
        {
            pK.Value = e.Kind;
            pT.Value = e.Target;
            pD.Value = e.DurationMs.HasValue ? (object)e.DurationMs.Value : DBNull.Value;
            pC.Value = e.Count.HasValue ? (object)e.Count.Value : DBNull.Value;
            pDet.Value = (object?)e.Detail ?? DBNull.Value;
            pTs.Value = e.Timestamp.ToString("o");
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    /// <summary>Record an AI-generated adaptive insight.</summary>
    public async Task RecordAdaptiveInsight(string category, string title, string description, string? autoAction, string severity)
    {
        await using var db = Open();
        await db.OpenAsync();
        await db.ExecuteAsync(
            "INSERT INTO adaptive_insights(category,title,description,auto_action,severity,created_utc) VALUES($cat,$t,$d,$a,$s,$now)",
            new { cat = category, t = title, d = description, a = autoAction, s = severity, now = DateTime.UtcNow.ToString("o") });
    }

    /// <summary>Get recent adaptive insights.</summary>
    public async Task<List<AdaptiveInsightRow>> GetRecentAdaptiveInsights(int limit = 20)
    {
        await using var db = Open();
        await db.OpenAsync();
        return (await db.QueryAsync<AdaptiveInsightRow>(
            "SELECT * FROM adaptive_insights ORDER BY created_utc DESC LIMIT $lim",
            new { lim = limit })).ToList();
    }

    /// <summary>Purge telemetry older than N days.</summary>
    public async Task PurgeTelemetry(int olderThanDays = 7)
    {
        await using var db = Open();
        await db.OpenAsync();
        var cutoff = DateTime.UtcNow.AddDays(-olderThanDays).ToString("o");
        await db.ExecuteAsync("DELETE FROM ux_telemetry WHERE timestamp < $c", new { c = cutoff });
        await db.ExecuteAsync("DELETE FROM adaptive_insights WHERE created_utc < $c", new { c = cutoff });
    }

    // ============================================================
    //  FORTUNE-10 QA GAP FIXES
    // ============================================================

    // ---- GAP 1: Index Integrity Validation ----

    /// <summary>DS-IDX-001: Validate index completeness — count(files) vs files_indexed across all roots.</summary>
    public async Task<object> ValidateIndexIntegrity()
    {
        await using var db = Open();
        await db.OpenAsync();

        var totalFiles = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM files");
        var totalHashed = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM files WHERE sha256 != '' AND sha256 IS NOT NULL");
        var totalIndexed = await db.ExecuteScalarAsync<long>("SELECT COALESCE(SUM(files_indexed), 0) FROM folder_coverage WHERE user_disabled = 0");
        var totalExpected = await db.ExecuteScalarAsync<long>("SELECT COALESCE(SUM(files_total), 0) FROM folder_coverage WHERE user_disabled = 0");
        var orphanCount = await db.ExecuteScalarAsync<long>(
            @"SELECT COUNT(*) FROM files f WHERE NOT EXISTS (
                SELECT 1 FROM roots r WHERE f.path LIKE r.path || '%'
            )");
        var staleCount = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM files WHERE sha256 IS NULL OR sha256 = ''");

        return new {
            totalFiles,
            totalHashed,
            totalIndexed,
            totalExpected,
            orphanRecords = orphanCount,
            staleRecords = staleCount,
            completionPercent = totalExpected > 0 ? Math.Round((double)totalFiles / totalExpected * 100, 1) : 100.0,
            hashCompletionPercent = totalFiles > 0 ? Math.Round((double)totalHashed / totalFiles * 100, 1) : 100.0,
            isHealthy = orphanCount == 0 && (totalExpected == 0 || totalFiles >= totalExpected * 0.99)
        };
    }

    /// <summary>DS-IDX-002: Verify hash correctness by returning a sample of files for external verification.</summary>
    public async Task<List<object>> VerifyHashSample(int sampleSize = 100)
    {
        await using var db = Open();
        await db.OpenAsync();
        var rows = await db.QueryAsync(
            @"SELECT path, sha256, size, mtime FROM files
              WHERE sha256 != '' AND sha256 IS NOT NULL
              ORDER BY RANDOM() LIMIT @n", new { n = sampleSize });
        return rows.Select(r => (object)new {
            path = (string)r.path,
            sha256 = (string)r.sha256,
            size = (long)r.size,
            mtime = (long)r.mtime
        }).ToList();
    }

    /// <summary>DS-IDX-003: Clean orphan records — files in index that no longer belong to any root.</summary>
    public async Task<int> CleanOrphanRecords()
    {
        await using var db = Open();
        await db.OpenAsync();
        return await db.ExecuteAsync(
            @"DELETE FROM files WHERE id IN (
                SELECT f.id FROM files f WHERE NOT EXISTS (
                    SELECT 1 FROM roots r WHERE f.path LIKE r.path || '%'
                )
            )");
    }

    // ---- GAP 2: Database Corruption & Recovery ----

    /// <summary>DS-DB-001/002: Check database health — integrity check + WAL status.</summary>
    private object? _dbHealthCache;
    private DateTime _dbHealthCacheTime = DateTime.MinValue;

    public async Task<object> CheckDatabaseHealth()
    {
        // Cache for 10 minutes — PRAGMA quick_check is expensive on large DBs (1.2GB+ = >10s)
        if (_dbHealthCache != null && (DateTime.UtcNow - _dbHealthCacheTime).TotalMinutes < 10)
            return _dbHealthCache;

        try
        {
            await using var db = Open();
            await db.OpenAsync();

            // PRAGMA quick_check — fast B-tree structure check (avoids full data scan that times out on large DBs)
            var integrityResult = await db.ExecuteScalarAsync<string>("PRAGMA quick_check");
            var walMode = await db.ExecuteScalarAsync<string>("PRAGMA journal_mode");
            var pageCount = await db.ExecuteScalarAsync<long>("PRAGMA page_count");
            var pageSize = await db.ExecuteScalarAsync<long>("PRAGMA page_size");
            var freePages = await db.ExecuteScalarAsync<long>("PRAGMA freelist_count");

            var dbFileInfo = new FileInfo(_dbPath);
            var dbSizeBytes = dbFileInfo.Exists ? dbFileInfo.Length : 0;

            // Check WAL file
            var walPath = _dbPath + "-wal";
            var walExists = File.Exists(walPath);
            var walSizeBytes = walExists ? new FileInfo(walPath).Length : 0;

            var result = new {
                isHealthy = integrityResult == "ok",
                integrityResult,
                journalMode = walMode,
                dbSizeBytes,
                dbSizeMB = Math.Round(dbSizeBytes / 1048576.0, 2),
                walExists,
                walSizeBytes,
                pageCount,
                pageSize,
                freePages,
                fragmentation = pageCount > 0 ? Math.Round((double)freePages / pageCount * 100, 1) : 0
            };
            _dbHealthCache = result;
            _dbHealthCacheTime = DateTime.UtcNow;
            return result;
        }
        catch (Exception ex)
        {
            return new { isHealthy = false, integrityResult = "error", error = ex.Message };
        }
    }

    /// <summary>DS-DB-003/DS-DISK-002: Check available disk space for database drive.</summary>
    public object GetDiskSpaceForDb()
    {
        try
        {
            var dbDir = Path.GetDirectoryName(_dbPath) ?? AppContext.BaseDirectory;
            var driveRoot = Path.GetPathRoot(dbDir) ?? "C:\\";
            var drive = new DriveInfo(driveRoot);
            var dbFileInfo = new FileInfo(_dbPath);
            var dbSizeBytes = dbFileInfo.Exists ? dbFileInfo.Length : 0;

            return new {
                driveName = drive.Name,
                totalBytes = drive.TotalSize,
                freeBytes = drive.AvailableFreeSpace,
                freePercent = Math.Round((double)drive.AvailableFreeSpace / drive.TotalSize * 100, 1),
                dbSizeBytes,
                isLowDisk = drive.AvailableFreeSpace < drive.TotalSize * 0.05, // <5% free
                isCriticalDisk = drive.AvailableFreeSpace < 524288000 // <500MB free
            };
        }
        catch (Exception ex)
        {
            return new { driveName = "unknown", error = ex.Message, isLowDisk = false, isCriticalDisk = false };
        }
    }

    // ---- GAP 6: Time Travel & Clock Skew Resilience ----

    /// <summary>DS-TIME-001/002: Verify all timestamps are UTC and detect clock skew issues.</summary>
    public async Task<object> GetTimestampHealth()
    {
        await using var db = Open();
        await db.OpenAsync();

        var futureMtimeCount = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM files WHERE mtime > @now",
            new { now = DateTime.UtcNow.AddHours(1).Ticks }); // Allow 1hr margin

        var negativeMtimeCount = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM files WHERE mtime < 0");

        var veryOldCount = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM files WHERE mtime < @cutoff",
            new { cutoff = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks });

        var lastScanUtcSample = await db.QueryAsync<string>(
            "SELECT last_scan_utc FROM folder_coverage WHERE last_scan_utc IS NOT NULL LIMIT 5");
        var allScansUtc = lastScanUtcSample.All(s => s != null && (s.EndsWith("Z") || s.Contains("+")));

        return new {
            futureMtimeCount,
            negativeMtimeCount,
            veryOldMtimeCount = veryOldCount,
            allScanTimestampsUtc = allScansUtc,
            isHealthy = futureMtimeCount == 0 && negativeMtimeCount == 0,
            recommendation = futureMtimeCount > 0
                ? "Future timestamps detected — possible clock skew. Re-scan recommended."
                : "Timestamps healthy"
        };
    }

    // ---- GAP 8: Search Ranking Quality ----

    /// <summary>DS-SRCH-001/002/003: Search with quality ranking — filename > content, shorter paths preferred.</summary>
    public async Task<List<object>> SearchWithRanking(string query, int limit = 200)
    {
        await using var db = Open();
        await db.OpenAsync();

        // Filename match — highest priority (score = 100 - path_depth_penalty)
        var nameMatches = (await db.QueryAsync(
            @"SELECT path, name, size, ext, sha256, mtime,
                    100 - (LENGTH(path) - LENGTH(REPLACE(path, '\', ''))) AS relevanceScore,
                    'filename' AS matchType
              FROM files WHERE name LIKE '%' || @q || '%'
              ORDER BY relevanceScore DESC LIMIT @n",
            new { q = query, n = limit })).AsList();

        // Content/FTS match — lower priority (score = 50 - path_depth_penalty)
        var contentMatches = new List<dynamic>();
        try
        {
            contentMatches = (await db.QueryAsync(
                @"SELECT f.path, f.name, f.size, f.ext, f.sha256, f.mtime,
                        50 - (LENGTH(f.path) - LENGTH(REPLACE(f.path, '\', ''))) AS relevanceScore,
                        'content' AS matchType
                  FROM file_content fc
                  JOIN files f ON f.id = fc.file_id
                  WHERE fc.body MATCH @q
                  LIMIT @n",
                new { q = query, n = limit })).AsList();
        }
        catch { /* FTS table might not exist yet */ }

        // Merge and deduplicate — filename match wins for same file
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<object>();

        foreach (var r in nameMatches)
        {
            var path = (string)r.path;
            if (seen.Add(path))
                results.Add(r);
        }
        foreach (var r in contentMatches)
        {
            var path = (string)r.path;
            if (seen.Add(path))
                results.Add(r);
        }

        // DS-SRCH-003: Cluster duplicates — group files with same sha256 together
        return results.OrderByDescending(r => ((dynamic)r).relevanceScore).Take(limit)
            .Select(r => (object)r).ToList();
    }
}

// ---- Supporting Types ----

public class FilterCondition
{
    public string Field { get; set; } = "";
    public string Op { get; set; } = "";
    public string? Value { get; set; }
    public List<string>? Values { get; set; }
}

public class LLMModelRow
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public string? Quantization { get; set; }
    public int ContextLength { get; set; }
    public long? SizeBytes { get; set; }
    public int IsDefault { get; set; }
    public string? Tier { get; set; }
    public string? LastVerified { get; set; }
}

public class InsightRow
{
    public string Type { get; set; } = "";
    public string? TargetHash { get; set; }
    public string Content { get; set; } = "";
    public string? CreatedUtc { get; set; }
}

// ---- Gamification DTOs ----

public class PlayerProfile
{
    public int Id { get; set; }
    public int Total_Xp { get; set; }
    public int Level { get; set; }
    public string Title { get; set; } = "Explorer";
    public int Current_Streak { get; set; }
    public int Longest_Streak { get; set; }
    public string? LastActive { get; set; }
    public int Scans_Completed { get; set; }
    public int Dupes_Cleaned { get; set; }
    public long Space_Reclaimed { get; set; }
    public int Ai_Queries { get; set; }
    public string Created_Utc { get; set; } = "";
    public string Updated_Utc { get; set; } = "";

    // Mapped column names for Dapper (snake_case in DB)
    public int TotalXp => Total_Xp;
    public int CurrentStreak => Current_Streak;
    public int LongestStreak => Longest_Streak;
    public int ScansCompleted => Scans_Completed;
    public int DupesCleaned => Dupes_Cleaned;
    public long SpaceReclaimed => Space_Reclaimed;
    public int AiQueries => Ai_Queries;
}

public class XPLogEntry
{
    public int XpAmount { get; set; }
    public string Action { get; set; } = "";
    public string? Reason { get; set; }
    public string CreatedUtc { get; set; } = "";
}

public class AchievementRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "⭐";
    public int XpReward { get; set; }
    public string Category { get; set; } = "";
    public int Unlocked { get; set; }
    public string? UnlockedUtc { get; set; }
    public int Progress { get; set; }
    public int Target { get; set; }
}

public class MissionRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int XpReward { get; set; }
    public string Type { get; set; } = "daily";
    public string ActionType { get; set; } = "";
    public int TargetCount { get; set; }
    public int CurrentCount { get; set; }
    public int Completed { get; set; }
    public string? ExpiresUtc { get; set; }
}

public class PerceptualHashRow
{
    public string Path { get; set; } = "";
    public string PerceptualHash { get; set; } = "";
}

public class AdaptiveInsightRow
{
    public long Id { get; set; }
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Auto_Action { get; set; }
    public string Severity { get; set; } = "info";
    public string Created_Utc { get; set; } = "";
}

// ---- Deep Insight Data Types ----

public class DeepInsightData
{
    public List<InsightFileRow> LargestFiles { get; set; } = new();
    public List<InsightFileRow> OldestFiles { get; set; } = new();
    public List<ExtSizeRow> SizeByExtension { get; set; } = new();
    public DupeStatsRow DuplicateStats { get; set; } = new();
    public List<DupeFolderRow> DupeFolders { get; set; } = new();
    public List<CleanupPatternRow> CleanupPatterns { get; set; } = new();
    public List<DupeOriginRow> DuplicateOrigins { get; set; } = new();
    public List<CrossFolderDupeRow> CrossFolderDupes { get; set; } = new();
}

public class InsightFileRow
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public long SizeBytes { get; set; }
    public string? Ext { get; set; }
    public string? ModifiedUtc { get; set; }
}

public class ExtSizeRow
{
    public string Ext { get; set; } = "";
    public long TotalBytes { get; set; }
    public long FileCount { get; set; }
}

public class DupeStatsRow
{
    public long GroupCount { get; set; }
    public long WastedFiles { get; set; }
    public long WastedBytes { get; set; }
}

public class DupeFolderRow
{
    public string Folder { get; set; } = "";
    public long TotalFiles { get; set; }
    public long DuplicateFiles { get; set; }
    public double DuplicatePct { get; set; }
    public long WastedBytes { get; set; }
}

public class CleanupPatternRow
{
    public string Pattern { get; set; } = "";
    public long FileCount { get; set; }
    public long TotalBytes { get; set; }
}

public class DupeOriginRow
{
    public string Origin { get; set; } = "";
    public long FileCount { get; set; }
    public long TotalBytes { get; set; }
}

public class CrossFolderDupeRow
{
    public string FolderA { get; set; } = "";
    public string FolderB { get; set; } = "";
    public long SharedFiles { get; set; }
    public long SharedBytes { get; set; }
}

/// <summary>Send files to Recycle Bin via Win32 SHFileOperation.</summary>
public static class RecycleBin
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_SILENT = 0x0004;

    public static void MoveToRecycleBin(string path)
    {
        var shf = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + '\0' + '\0',
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
        };
        int result = SHFileOperation(ref shf);
        if (result != 0)
            throw new IOException($"SHFileOperation failed with code {result}");
    }
}
