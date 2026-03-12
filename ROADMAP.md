# DeepSearch Roadmap

This document outlines the vision, current state, and planned direction for DeepSearch. It is a living document that evolves as the project matures.

---

## Vision

DeepSearch aims to be the definitive local file intelligence platform. One search surface that understands everything on your machine, powered by AI that never leaves your computer.

The long-term goal is to make file management as intuitive as a conversation: tell the system what you want, and it handles the rest -- finding duplicates, explaining storage patterns, recommending cleanups, and executing actions with informed confidence.

---

## Current State (v1.0)

DeepSearch v1.0 establishes a search-first, service-driven platform. The following capabilities are working today:

### Background Service
- Auto-discovery of user profile folders (Documents, Downloads, Pictures, Videos, Music, Desktop)
- Per-folder coverage tracking with 7 status states (pending, cataloging, hashing, monitored, deferred, excluded, error)
- 9-state SchedulerState machine (Idle, Running, LowImpact, CourtesyPaused, BatteryProtected, Paused, Deferred, Monitoring, Error)
- FileSystemWatcher integration with precise event counters
- CPU governor with configurable cap (5-95%) and courtesy mode

### Three Search Surfaces
- **Global hotkey overlay** -- `Ctrl+Shift+Space` from anywhere, 300ms debounce, 8 results, Escape to dismiss
- **Web search homepage** -- clean, full-width search page with smart chips
- **Dashboard search** -- full-featured SearchOrchestrator with parallel text + AI queries, score-based ranking, file type filters

### SearchOrchestrator Pipeline
- Parse power operators (`size:`, `ext:`, `type:`)
- Execute parallel text and AI searches
- Merge and rank results (filename > path > content > AI scoring)
- Client-side filter by file type category
- Coverage-aware incomplete index warnings

### Duplicate Detection
- Exact duplicate detection via SHA-256 hash matching
- Near-duplicate (fuzzy) matching for renamed or slightly modified files
- Folder-level duplicate detection for overlapping directory structures
- Video overlap detection using frame analysis (requires FFmpeg)
- Subset containment analysis

### Intelligence (AI)
- Ollama integration for local LLM inference
- AI-powered duplicate explanations
- Deletion risk assessment
- Deep insight cards across 8 analytical categories
- Natural language queries
- Cleanup recommendations
- Configurable intelligence modes (LocalOnly, LocalPreferred, CloudPreferred, CloudOnly)

### Coverage-First Dashboard
- Service status hero with scheduler state and CPU usage
- Segmented coverage progress bar (monitored, in-progress, pending, deferred)
- Per-folder coverage list with real-time progress
- KPI cards (files indexed, files hashed, duplicates, recoverable)
- Alert feed and quick actions

### Desktop Integration (WinUI 3)
- Single-instance mutex enforcement
- System tray with quick actions
- Start on login with `--background` mode
- P/Invoke hotkey registration for global search overlay

### User Experience
- React 19 dual-mode architecture (search mode vs dashboard mode)
- Visibility-aware 3-tier polling (fast 3s, medium 15s, slow 30s)
- Restructured navigation (Search / Dashboard / System sections)
- Settings page with Startup & Indexing tab showing folder coverage table

---

## Short-Term (Next)

These are the immediate priorities. They improve reliability, usability, and developer experience.

- **Error handling hardening** -- improve graceful degradation when Ollama is unavailable or scans encounter permission errors
- **Batch operations UI** -- allow users to select and act on multiple files from search results
- **Incremental re-scan** -- leverage FileSystemWatcher events to re-index only changed files
- **Export and reporting** -- generate CSV/JSON reports of duplicate findings and storage analytics
- **Test coverage** -- expand unit and integration tests for the backend service
- **Installer / MSIX packaging** -- single-click install experience for Windows

---

## Mid-Term

These features deepen the intelligence layer and expand platform reach.

- **Smart grouping** -- automatically cluster related files (project files, download series, backup chains) and present them as logical groups
- **Scheduled scans** -- configure recurring scan schedules with notification support
- **Plugin architecture** -- allow third-party extensions for custom file type analyzers, storage backends, and insight providers
- **Cross-drive deduplication** -- span duplicate detection across multiple physical drives and network shares
- **Performance dashboard** -- historical charts showing storage growth, cleanup impact, and scan performance trends
- **Ollama model recommendations** -- suggest optimal models based on hardware capabilities and usage patterns
- **Network folder support** -- extend coverage to mapped drives and UNC paths

---

## Long-Term

These represent the broader vision for where DeepSearch is headed.

- **Cross-platform support** -- bring the backend and web UI to macOS and Linux (the WinUI shell remains Windows-only)
- **Semantic file understanding** -- move beyond filename and hash matching to understand file content (document similarity, image perceptual hashing, code clone detection)
- **Automated cleanup workflows** -- define rules that automatically handle duplicates based on user-configured policies (keep newest, prefer specific folders, archive to compressed storage)
- **File provenance tracking** -- trace where a file came from (download URL, copy source, application that created it)
- **Team/family sharing** -- optional peer-to-peer sync of cleanup policies and insights across trusted machines on a local network (no cloud required)
- **Natural language actions** -- move from "search with AI" to "act with AI" -- let users describe what they want done and have the system execute it with appropriate safeguards

---

## Experimental

These ideas are being explored but have no committed timeline. They may be promoted to the roadmap if they prove valuable.

- **Content-aware deduplication** -- detect semantic duplicates (same document saved as .doc and .pdf, same photo at different resolutions)
- **Storage health scoring** -- assign a health score to drives and folders based on fragmentation, duplicate density, and staleness
- **Voice interface** -- interact with DeepSearch through voice commands via local speech-to-text
- **Mobile companion** -- a lightweight mobile app for reviewing scan results and approving cleanup actions remotely (local network only)

---

## How to Influence the Roadmap

This roadmap reflects the maintainer's priorities, but community input matters. If you want to see something prioritized:

1. Open a [GitHub Issue](https://github.com/mgurunath/DeepDuplicateFinder/issues) describing the use case
2. Reference this roadmap and explain why the feature matters to you
3. If you are willing to contribute, mention that -- it accelerates prioritization

---

Copyright 2026 JaitraLabs. Licensed under Apache 2.0.
