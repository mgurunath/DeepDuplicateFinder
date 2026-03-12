# DeepSearch REST API Reference

Base URL: `http://localhost:5178`

All endpoints return JSON. No authentication required (localhost only).

---

## Health & Diagnostics

### `GET /api/health`
Health check.

**Response:**
```json
{ "ok": true, "version": "2.0.0" }
```

### `GET /api/diagnostics`
Service diagnostics (uptime, memory, CPU, DB size, throughput).

### `GET /api/progress`
Current scan progress, scheduler state, file counts, and CPU usage.

**Response includes:**
- `schedulerState` -- current state of the IndexWorker (Idle, Running, Monitoring, etc.)
- `phase`, `totalFiles`, `processedFiles`, `percent`
- `cpuPercent`, `cpuCap`

---

## Search

### `GET /api/search?q={query}`
Search indexed files. Supports power operators.

**Parameters:**
- `q` (required) -- search query string

**Power operators:**
- `size:>100MB` -- files larger than 100 MB
- `ext:pdf` -- files with .pdf extension
- `type:image` -- files matching image category
- `name:report` -- filename contains "report"

**Response:** Array of file objects with `name`, `path`, `sizeBytes`, `ext`, `sha256`, `modifiedAt`.

---

## File Statistics

### `GET /api/stats`
Overall file index statistics (total files, total size, indexed count).

### `GET /api/stats/types`
File type breakdown (count and total size per extension).

---

## Duplicate Detection

### `GET /api/dupes/exact?minCount={n}`
Exact duplicates grouped by SHA-256 hash.

**Parameters:**
- `minCount` (optional, default 2) -- minimum copies to qualify as duplicate

### `GET /api/dupes/exact/{sha256}`
All files matching a specific SHA-256 hash.

### `GET /api/dupes/near`
Near-duplicate files (renamed or slightly modified copies).

### `GET /api/dupes/folders`
Folder-level duplicate detection (overlapping directory structures).

### `GET /api/dupes/contains?minBlocks={n}`
Subset containment analysis.

### `GET /api/dupes/video-overlaps`
Video overlap detection (requires FFmpeg).

### `POST /api/dupes/delete-selected`
Delete selected duplicate files.

**Body:**
```json
{ "paths": ["/path/to/file1", "/path/to/file2"] }
```

---

## Scan Control

### `POST /api/scan/start`
Start or resume a scan.

**Body:**
```json
{ "rootPath": "/path/to/folder" }
```

### `POST /api/scan/stop`
Stop the current scan.

### `POST /api/scan/prune`
Remove deleted files from the index.

### `GET /api/scan/history?limit={n}`
List past scan runs.

---

## Folder Management

### `GET /api/folders`
List all watched root folders.

### `POST /api/folders/add`
Add a root folder for indexing.

**Body:**
```json
{ "path": "C:\\Users\\me\\Documents" }
```

### `POST /api/folders/remove`
Remove a root folder.

**Body:**
```json
{ "path": "C:\\Users\\me\\Documents" }
```

---

## Folder Coverage

### `GET /api/coverage`
Per-folder coverage records (status, files indexed, files hashed, progress).

**Response:** Array of folder coverage objects:
```json
[
  {
    "rootPath": "C:\\Users\\me\\Documents",
    "status": "monitored",
    "filesTotal": 12450,
    "filesIndexed": 12450,
    "filesHashed": 12450,
    "lastScanAt": "2026-03-08T10:30:00",
    "source": "auto"
  }
]
```

**Status values:** `pending`, `cataloging`, `hashing`, `monitored`, `deferred`, `excluded`, `error`

### `GET /api/coverage/summary`
Aggregated coverage counts by status.

**Response:**
```json
{
  "monitored": 4,
  "cataloging": 1,
  "hashing": 0,
  "pending": 2,
  "deferred": 0,
  "excluded": 1,
  "error": 0,
  "totalFolders": 8
}
```

### `POST /api/coverage/defer`
Defer a folder for later indexing.

**Body:** `{ "rootPath": "..." }`

### `POST /api/coverage/exclude`
Exclude a folder from indexing.

**Body:** `{ "rootPath": "..." }`

### `POST /api/coverage/include`
Re-include a deferred or excluded folder.

**Body:** `{ "rootPath": "..." }`

---

## Settings

### `GET /api/settings`
Current service configuration.

### `POST /api/settings/cpu`
Set CPU governor cap.

**Body:** `{ "cpuCap": 50 }` (range: 5-95)

### `POST /api/settings/courtesy`
Configure courtesy mode.

**Body:** `{ "enabled": true }`

### `GET /api/settings/courtesy`
Get courtesy mode configuration.

### `POST /api/settings/delete-mode`
Set file deletion mode (trash vs permanent).

### `POST /api/settings/hidden-files`
Configure hidden file handling.

---

## File Operations

### `POST /api/files/delete`
Delete a file (uses configured deletion mode).

**Body:** `{ "path": "/path/to/file" }`

### `GET /api/file/preview?path={path}`
Get file preview data (base64 for images, text content for documents).

---

## Intelligence (AI)

### `GET /api/intelligence/status`
LLM provider status (available, model name, mode).

### `POST /api/intelligence/mode`
Set intelligence mode.

**Body:** `{ "mode": "LocalOnly" }`

Modes: `LocalOnly`, `LocalPreferred`, `CloudPreferred`, `CloudOnly`

### `GET /api/intelligence/models`
List available Ollama models.

### `POST /api/intelligence/model`
Select active model.

**Body:** `{ "model": "llama3.2" }`

### `POST /api/intelligence/query`
Natural language query about your files.

**Body:** `{ "question": "What are the largest duplicate files?" }`

### `POST /api/intelligence/explain-duplicates`
AI explanation of why duplicates exist.

**Body:** `{ "sha256": "abc123..." }`

### `GET /api/intelligence/recommendations`
AI-generated cleanup recommendations.

### `GET /api/intelligence/deep-insights`
Deep insight cards across multiple analytical categories. Cached for 5 minutes.

### `POST /api/intelligence/delete-preflight`
AI risk assessment before deletion.

**Body:** `{ "paths": [...] }`

---

## FileSystemWatcher

### `GET /api/watcher/status`
Watcher metrics: events observed, queued, processed, and dropped.

**Response:**
```json
{
  "rawEventsObserved": 1234,
  "eventsQueued": 890,
  "eventsProcessed": 885,
  "eventsDropped": 344
}
```

---

## Gamification

### `GET /api/gamification/profile`
User XP, level, and streak data.

### `GET /api/gamification/achievements`
Available and earned achievements.

### `GET /api/gamification/missions`
Daily missions and progress.

### `GET /api/gamification/feed`
Activity feed.

### `POST /api/gamification/event`
Record a gamification event.

---

## Privacy

### `GET /api/privacy/status`
Privacy vault status.

### `POST /api/privacy/lock`
Lock the privacy vault.

### `POST /api/privacy/unlock`
Unlock with PIN.

### `POST /api/privacy/set-pin`
Set or change PIN.

### `POST /api/privacy/settings`
Update privacy settings.

---

## Profiles

### `GET /api/profiles`
List user profiles.

### `POST /api/profiles/switch`
Switch active profile.

### `POST /api/profiles/create`
Create a new profile.

### `POST /api/profiles/delete`
Delete a profile.

---

## Adaptive Intelligence

### `GET /api/adaptive/insights`
Adaptive intelligence insights.

### `GET /api/adaptive/summary`
Summary of learned patterns.

### `GET /api/adaptive/tune-state`
Current tuning state.

### `POST /api/adaptive/analyze`
Trigger adaptive analysis.

### `GET /api/adaptive/history?limit={n}`
Analysis history.

---

Copyright 2026 JaitraLabs. Licensed under Apache 2.0.
