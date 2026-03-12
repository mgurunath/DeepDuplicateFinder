# DeepSearch Architecture

This document describes the system design, data model, and key subsystems of DeepSearch.

---

## Design Principles

1. **Service-first.** The backend runs as a background service. It indexes and watches files continuously. Clients (web UI, desktop overlay) are optional surfaces that connect to the service API.

2. **Search-first.** The default experience is a clean search page, not a dashboard. Users land on search. The dashboard is available when you need it.

3. **Privacy-first.** Everything runs on localhost. No cloud accounts, no telemetry, no file uploads. AI runs locally via Ollama.

4. **Coverage-first dashboard.** When you open the dashboard, the first thing you see is indexing coverage. How much of your machine is indexed? What folders are being tracked? What is the status of each one?

5. **Graceful degradation.** The system works without AI (Ollama), without the desktop client, without full indexing. Each layer adds capability but none is required.

---

## System Overview

```
+---------------------------------------------------------------+
|                      DeepSearch Platform                       |
+---------------------------------------------------------------+
|                                                                |
|  +-------------------+    +---------------------+              |
|  | WinUI 3 Desktop   |    |  React 19 WebUI     |              |
|  | Hotkey Overlay     |    |  Search + Dashboard |              |
|  | System Tray        |    |  Dual-mode routing  |              |
|  +--------+----------+    +---------+-----------+              |
|           |                         |                          |
|           +-----------+-------------+                          |
|                       |                                        |
|             +---------v-----------+                            |
|             | ASP.NET Core API    |                            |
|             | localhost:5178      |                            |
|             | 50+ endpoints       |                            |
|             +---------+-----------+                            |
|                       |                                        |
|        +--------------+--------------+                         |
|        |              |              |                         |
|   +----v-----+  +-----v------+ +----v-----------+             |
|   |  SQLite  |  | IndexWorker| | Intelligence   |             |
|   |  Dapper  |  | CPU Gov    | | Engine         |             |
|   |  FTS5    |  | Watchers   | | Ollama + Router|             |
|   +----------+  +------+-----+ +----------------+             |
|                        |                                       |
|               +--------v--------+                              |
|               | Folder Coverage |                              |
|               | State Machine   |                              |
|               +-----------------+                              |
+---------------------------------------------------------------+
```

---

## Backend Service (`DeepDupService/`)

### Entry Point: `Program.cs`

The service is a single ASP.NET Core application configured as a hosted service. It defines 50+ REST API endpoints organized by domain:

| Prefix                  | Domain                     |
|-------------------------|----------------------------|
| `/api/health`           | Health check               |
| `/api/diagnostics`      | Service diagnostics        |
| `/api/progress`         | Scan progress + state      |
| `/api/stats`            | File statistics            |
| `/api/dupes/*`          | Duplicate detection        |
| `/api/search`           | File search                |
| `/api/scan/*`           | Scan control               |
| `/api/folders/*`        | Root folder management     |
| `/api/coverage/*`       | Folder coverage tracking   |
| `/api/settings/*`       | Service configuration      |
| `/api/files/*`          | File operations            |
| `/api/intelligence/*`   | AI/LLM features            |
| `/api/gamification/*`   | Achievement system          |
| `/api/privacy/*`        | Privacy vault              |
| `/api/profiles/*`       | User profiles              |
| `/api/adaptive/*`       | Adaptive intelligence      |
| `/api/watcher/status`   | FileSystemWatcher metrics  |

### IndexWorker: Scan Engine

`IndexWorker.cs` is a `BackgroundService` that manages the entire file indexing lifecycle:

**SchedulerState Machine:**

```
Idle --> Running --> LowImpact --> Monitoring
  |        |           |              |
  v        v           v              v
Paused  CourtesyPaused BatteryProtected  Error
                                      |
                                      v
                                   Deferred
```

States:
- `Idle` -- not scanning, waiting for work
- `Running` -- full-speed indexing active
- `LowImpact` -- running with courtesy mode throttle
- `CourtesyPaused` -- paused due to user activity
- `BatteryProtected` -- paused to save battery
- `Paused` -- manually paused by user
- `Deferred` -- folder deferred for later
- `Monitoring` -- initial scan complete, watching for changes
- `Error` -- scan encountered an error

**Auto-Discovery:**

On startup, the IndexWorker discovers user profile folders:
- Documents, Downloads, Pictures, Videos, Music, Desktop
- Uses `Environment.GetFolderPath()` for each `SpecialFolder`
- Skips already-registered folders and disabled folders
- Inserts discovered roots into both `roots` and `folder_coverage` tables

**5-Pass Scan Pipeline:**

1. **Catalog** -- walk directories, record file metadata (name, path, size, dates)
2. **Hash** -- compute SHA-256 content hashes for duplicate detection
3. **Near-duplicate** -- fuzzy matching for renamed or slightly modified files
4. **Folder-level** -- detect overlapping directory structures
5. **Intelligence** -- generate AI insights if Ollama is available

**Per-Folder Coverage Tracking:**

Each root folder has a coverage record in `folder_coverage`:
- Status: `pending` -> `cataloging` -> `hashing` -> `monitored`
- Files total, files indexed, files hashed (with progress percentages)
- Last scan timestamp, error messages
- Source: `auto` (discovered) or `manual` (user-added)

The IndexWorker updates coverage records every 500 files during scanning, using normalized root attribution (longest-root-wins matching).

**FileSystemWatcher Integration:**

After initial indexing completes, the IndexWorker registers `FileSystemWatcher` instances for each monitored root. Watcher metrics are tracked:
- `rawEventsObserved` -- total filesystem events observed
- `eventsQueued` -- events accepted into the processing queue
- `eventsProcessed` -- events successfully processed
- `eventsDropped` -- events dropped (duplicates, ignored paths)

### Store: Data Access Layer

`Store.cs` provides all SQLite access via Dapper:

**Key Tables:**
- `files` -- file metadata (path, name, size, extension, dates, hash)
- `roots` -- watched root folders
- `folder_coverage` -- per-folder indexing status and progress
- `scan_runs` -- scan history
- `settings` -- key-value configuration store

**Coverage Methods:**
- `UpsertFolderCoverage()` -- conflict-safe insert/update
- `GetFolderCoverage()` -- all folder records
- `GetCoverageSummary()` -- aggregated counts by status
- `SetFolderScanComplete()` -- mark folder as monitored
- `DeferFolder()` / `ExcludeFolder()` / `IncludeFolder()` -- status management

### CpuGovernor

Controls CPU usage during scan operations:
- Configurable cap (5-95% CPU utilization)
- Courtesy mode: detects user activity and throttles accordingly
- Battery protection: further throttles when on battery power

### Intelligence Engine

Located in `Intelligence/`:
- `ILLMProvider` -- interface for LLM providers
- `OllamaProvider` -- Ollama HTTP client (localhost:11434)
- `LLMRouter` -- routes requests to available provider
- `LLMHealthMonitor` -- tracks provider health and availability
- `AdaptiveIntelligence` -- learns user patterns over time

---

## Web Frontend (`WebUI/`)

### Dual-Mode Architecture

The React app operates in two mutually exclusive modes:

**Search Mode** (default):
- Full-width layout, no sidebars, no sidebar data polling
- Pages: `SearchHome`, `SearchResults`
- Direct `api.*` calls (no DataContext)
- Clean, Google-like experience

**Dashboard Mode** (entered via sidebar):
- Sidebar + content layout with DataContext polling
- Pages: `CommandCenter`, `ScanEngine`, `SmartCleanup`, `SettingsPage`, `Storage`, `FileMonitor`
- `DataProvider` wraps dashboard content with polling context
- 3-tier polling: fast (3s), medium (15s), slow (30s)
- Visibility-aware: pauses polling when tab is hidden

**Routing (`App.jsx`):**

```jsx
// Search mode: full-width, no wrappers
if (['search-home', 'search-results'].includes(currentPage)) {
    return <SearchPage />;
}
// Dashboard mode: wrapped in DataProvider + Sidebar
return <DataProvider><Sidebar /><DashboardPage /></DataProvider>;
```

### SearchOrchestrator (in `SearchResults.jsx`)

5-step pipeline:
1. **Parse** -- detect power operators (`size:`, `ext:`, `type:`)
2. **Execute** -- parallel `api.search()` + `api.queryAI()` calls
3. **Merge & Rank** -- score-based deduplication (filename match > path > content > AI)
4. **Filter** -- client-side by file type category (documents, images, videos, audio, archives)
5. **Coverage check** -- show banner if index is incomplete

### DataContext (`DataContext.jsx`)

Dashboard-only polling tree:
- `progress` -- scan state, file counts, CPU usage (fast poll)
- `folderCoverage` -- per-folder indexing status (medium poll)
- `coverageSummary` -- aggregated coverage counts (medium poll)
- `health`, `stats`, `roots` -- service state (slow poll)

### Key Pages

| Page | Purpose |
|------|---------|
| `SearchHome` | Clean search homepage with chips and branding |
| `SearchResults` | Full search results with filters and preview |
| `CommandCenter` | Coverage-first dashboard: status hero, coverage bar, folder list, KPIs |
| `ScanEngine` | Duplicate intelligence views |
| `SmartCleanup` | Cleanup recommendations |
| `SettingsPage` | Configuration + Startup & Indexing tab with coverage table |

---

## Desktop Client (`DeepDuplicateFinder/`)

### WinUI 3 Shell

- **Single-instance** enforcement via named mutex
- **Background mode** (`--background` flag): tray icon only, no window on launch
- **Start on login**: registers in `HKCU\...\Run` with `--background`

### Global Hotkey Overlay

`SearchOverlayWindow.xaml.cs`:
- Registered via P/Invoke `RegisterHotKey()` for `Ctrl+Shift+Space`
- 700x500 borderless window, always-on-top, centered 20% from screen top
- `AutoSuggestBox` with 300ms debounce, max 8 results
- Escape to dismiss, click result to reveal in Explorer
- "Open Dashboard" link opens web UI in browser

### ServiceClient

HTTP client connecting to `http://127.0.0.1:5178`:
- Search, progress, folder management, scan control
- `SchedulerState` exposed in `ProgressDto`
- 60-second timeout for long-running operations

---

## Data Model

### SQLite Schema (Key Tables)

```sql
-- File metadata
CREATE TABLE files (
    id INTEGER PRIMARY KEY,
    path TEXT UNIQUE,
    name TEXT, ext TEXT,
    sizeBytes INTEGER,
    createdAt TEXT, modifiedAt TEXT,
    sha256 TEXT,
    indexed_at TEXT
);

-- Watched root folders
CREATE TABLE roots (
    id INTEGER PRIMARY KEY,
    path TEXT UNIQUE,
    addedAt TEXT,
    enabled INTEGER DEFAULT 1
);

-- Per-folder coverage tracking
CREATE TABLE folder_coverage (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    rootPath TEXT UNIQUE NOT NULL,
    status TEXT NOT NULL DEFAULT 'pending',
    filesTotal INTEGER DEFAULT 0,
    filesIndexed INTEGER DEFAULT 0,
    filesHashed INTEGER DEFAULT 0,
    lastScanAt TEXT,
    errorMessage TEXT,
    source TEXT DEFAULT 'auto',
    createdAt TEXT NOT NULL,
    updatedAt TEXT NOT NULL
);
```

---

## Security Model

- All communication is `localhost` only (127.0.0.1:5178)
- No authentication required (single-user, local machine)
- No data leaves the machine
- Ollama runs locally (localhost:11434)
- See [SECURITY.md](SECURITY.md) for the full security policy

---

Copyright 2026 JaitraLabs. Licensed under Apache 2.0.
