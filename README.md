# DeepSearch

**A local-first background file intelligence service.**
Search everything on your machine. Zero config. Fully offline. AI-powered.

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8.0-purple.svg)](https://dotnet.microsoft.com/)
[![React](https://img.shields.io/badge/React-19-61dafb.svg)](https://react.dev/)
[![PRs Welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

---

## Three Ways to Search

DeepSearch gives you three surfaces to find and manage your files:

1. **Global Hotkey Overlay** -- Press `Ctrl+Shift+Space` from anywhere. A lightweight search bar appears on top of whatever you are doing. Type, find, open. Dismiss with Escape.

2. **Web Search Homepage** -- A clean, Google-like search page at `localhost:5173`. No clutter, no sidebars. Just a search bar, smart chips, and instant results.

3. **Full Dashboard** -- When you need the full picture: indexing coverage, duplicate intelligence, smart cleanup recommendations, storage analytics, and AI insights. All accessible from the sidebar.

---

## How It Works

DeepSearch runs as a background service that automatically discovers and indexes your user folders (Documents, Downloads, Pictures, Videos, Music, Desktop). No configuration needed.

```
Install  -->  Service starts  -->  Folders auto-discovered  -->  Indexing begins  -->  Search ready
```

- **Zero config.** The service finds your user profile folders and starts indexing immediately.
- **Background-first.** Indexing happens silently. The CPU governor backs off when you are using your machine.
- **Local AI.** Connects to Ollama for natural language search, duplicate explanations, and deletion risk analysis. Your files never leave your computer.
- **Privacy-first.** No cloud accounts. No telemetry. No file uploads. Everything runs on localhost.

---

## Quick Start

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js 20+](https://nodejs.org/) (for the web UI)
- [Ollama](https://ollama.ai/) (optional, for AI features)

### 1. Clone and start the service

```bash
git clone https://github.com/mgurunath/DeepDuplicateFinder.git
cd DeepDuplicateFinder/DeepDupService
dotnet run
```

The service starts on `http://localhost:5178` and begins indexing your user folders automatically.

### 2. Start the web UI

```bash
cd DeepDuplicateFinder/WebUI
npm install
npm run dev
```

Open `http://localhost:5173` -- you land on a clean search homepage. Search improves as indexing progresses.

### 3. (Optional) Enable AI features

```bash
ollama serve
ollama pull llama3.2
```

DeepSearch auto-detects Ollama and enables natural language queries, AI insights, and deletion risk analysis.

### 4. (Optional) Launch the desktop overlay

Open the WinUI 3 app for system tray integration and the `Ctrl+Shift+Space` global hotkey overlay. The app can run in `--background` mode (tray icon only, no window).

---

## Demo

Screenshots and demo recordings are in the [`demo/`](demo/) directory. See [demo/README.md](demo/README.md) for details.

---

## Features

### Search
- **Unified search bar** with power operators (`size:>100MB`, `ext:pdf`, `type:image`) and natural language
- **SearchOrchestrator** pipeline: parse, execute (parallel text + AI), merge and rank, filter
- **Smart chips** for common queries (Recent Documents, Large Duplicates, Wasted Space)
- **File preview** for images, documents, archives, and text files

### Indexing
- **Auto-discovery** of user profile folders (Documents, Downloads, Pictures, Videos, Music, Desktop)
- **Folder coverage tracking** with per-folder progress (cataloging, hashing, monitored status)
- **5-pass scan pipeline** with SHA-256 content hashing
- **CPU governor** with configurable cap (5-95%) to prevent workflow disruption
- **Courtesy mode** that throttles automatically when you are actively using your machine
- **FileSystemWatcher** for real-time change detection after initial scan

### Intelligence
- **Local LLM integration** via Ollama (Llama, Mistral, Gemma, and more)
- **AI-powered insights** across 8 analytical categories
- **Natural language queries** -- ask questions about your files in plain English
- **Deletion risk assessment** -- AI evaluates what you lose before you delete
- **Duplicate origin analysis** -- explains why duplicates exist (download copies, backup sprawl, cloud sync)

### Duplicate Detection
- **Exact duplicates** via SHA-256 hash matching
- **Near-duplicate detection** for renamed or slightly modified files
- **Folder-level duplicates** for overlapping directory structures
- **Video overlap detection** using frame analysis (requires FFmpeg)

### Desktop Integration (WinUI 3)
- **Global hotkey overlay** (`Ctrl+Shift+Space`) -- search from anywhere
- **System tray** with quick actions (Show Overlay, Open Dashboard, Pause Indexing)
- **Start on login** with `--background` mode (tray icon only)
- **Single-instance** enforcement with mutex

---

## Architecture

```
+---------------------------------------------------------------+
|                      DeepSearch Platform                       |
+---------------------------------------------------------------+
|                                                                |
|  +-------------------+    +---------------------+              |
|  | WinUI 3 Desktop   |    |  React 19 WebUI     |             |
|  | Hotkey Overlay     |    |  Search + Dashboard |             |
|  | System Tray        |    |  (Vite 7 + Tailwind)|             |
|  +--------+----------+    +---------+-----------+              |
|           |                         |                          |
|           +-----------+-------------+                          |
|                       |                                        |
|             +---------v-----------+                            |
|             | ASP.NET Core API    |                            |
|             | (localhost:5178)    |                            |
|             | 50+ REST endpoints |                            |
|             +---------+-----------+                            |
|                       |                                        |
|        +--------------+--------------+                         |
|        |              |              |                         |
|   +----v-----+  +-----v------+ +----v-----------+             |
|   |  SQLite  |  | IndexWorker| | Intelligence   |             |
|   |  + Dapper|  | + CPU Gov  | | Engine (Ollama)|             |
|   |  + FTS5  |  | + Watchers | | + LLM Router   |             |
|   +----------+  +------+-----+ +----------------+             |
|                        |                                       |
|               +--------v--------+                              |
|               | Folder Coverage |                              |
|               | State Machine   |                              |
|               | (per-root tracking)                            |
|               +-----------------+                              |
+---------------------------------------------------------------+
```

For a detailed breakdown, see [ARCHITECTURE.md](ARCHITECTURE.md).

---

## Tech Stack

| Layer       | Technology                        | Purpose                             |
|-------------|-----------------------------------|-------------------------------------|
| Backend     | ASP.NET Core (.NET 8)             | REST API, scan orchestration        |
| Database    | SQLite + Dapper + FTS5            | File index, settings, full-text     |
| AI Engine   | Ollama (local LLM)                | Insights, NL queries, risk assess   |
| Frontend    | React 19 + Vite 7 + Tailwind v4  | Search homepage + dashboard         |
| Desktop     | WinUI 3 (Windows App SDK)         | Global hotkey overlay, system tray  |
| Icons       | Lucide React                      | UI iconography                      |

---

## Project Structure

```
DeepDuplicateFinder/
|-- DeepDupService/              # Backend service
|   |-- Program.cs               # 50+ API endpoints
|   |-- IndexWorker.cs           # Scan engine + coverage tracking + watchers
|   |-- Store.cs                 # SQLite data access + folder_coverage
|   |-- Hashing.cs               # SHA-256 content hashing
|   |-- CpuGovernor.cs           # CPU throttling + courtesy mode
|   |-- Intelligence/            # LLM integration (Ollama, router, adaptive)
|   +-- JDS/                     # Core library (tiered indexing, content analysis)
|
|-- DeepDuplicateFinder/         # Desktop client (WinUI 3)
|   |-- App.xaml.cs              # Single-instance, tray, startup registration
|   |-- MainWindow.xaml.cs       # Dashboard + hotkey registration
|   |-- SearchOverlayWindow.xaml # Global search overlay
|   |-- ServiceClient.cs         # HTTP client for backend API
|   +-- WebUI/                   # Embedded web frontend
|       |-- src/
|       |   |-- App.jsx          # Dual-mode router (search vs dashboard)
|       |   |-- api.js           # API client (50+ endpoints)
|       |   |-- DataContext.jsx  # Dashboard polling (3-tier, visibility-aware)
|       |   |-- pages/
|       |   |   |-- SearchHome.jsx      # Clean search homepage
|       |   |   |-- SearchResults.jsx   # Results + SearchOrchestrator
|       |   |   |-- CommandCenter.jsx   # Coverage-first dashboard
|       |   |   |-- ScanEngine.jsx      # Duplicate intelligence
|       |   |   |-- SmartCleanup.jsx    # Cleanup recommendations
|       |   |   +-- SettingsPage.jsx    # Config + folder coverage table
|       |   |-- components/      # Reusable UI components
|       |   +-- sidebars/        # Dashboard sidebar panels
|       +-- package.json
|
|-- docs/                        # Documentation
|   |-- API.md                   # REST API reference
|   +-- openapi.yaml             # OpenAPI 3.0.3 specification
|
|-- ARCHITECTURE.md              # System design
|-- CONTRIBUTING.md              # Contribution guidelines
|-- CODE_OF_CONDUCT.md           # Community standards
|-- SECURITY.md                  # Security policy
|-- ROADMAP.md                   # Project roadmap
+-- README.md                    # This file
```

---

## Documentation

- [ARCHITECTURE.md](ARCHITECTURE.md) -- system design, data model, indexing pipeline
- [ROADMAP.md](ROADMAP.md) -- project vision and planned features
- [CONTRIBUTING.md](CONTRIBUTING.md) -- how to contribute, dev setup, code style
- [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) -- community standards
- [SECURITY.md](SECURITY.md) -- vulnerability reporting, privacy model
- [docs/API.md](docs/API.md) -- full REST API reference
- [docs/openapi.yaml](docs/openapi.yaml) -- machine-readable API specification

---

## License

Copyright 2026 JaitraLabs

Licensed under the Apache License, Version 2.0. See [LICENSE](LICENSE) for the full text.

This project includes third-party software. See [NOTICE](NOTICE) for attribution details.
