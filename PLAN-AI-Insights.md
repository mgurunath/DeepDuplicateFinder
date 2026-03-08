# AI File Intelligence Insights — Implementation Plan

## Context
The user said: "There must be some intelligent insights about the files and duplicates. What this product is having is a treasure trove, it must be best used along with AI and give useful insights to the user."

DeepSearch has rich data (files, duplicates, sizes, types, timestamps, scan history) + Ollama AI integration. Currently, the "Smart Recommendations" panel shows only 3 lines of text. The goal is to build a dedicated AI Insights dashboard that analyzes the full file index and produces rich, actionable intelligence cards.

---

## What Gets Built

**New "AI Insights" view** — a full dashboard accessible from the sidebar, showing categorized insight cards generated from deterministic SQL analysis + optional LLM natural language enhancement.

### Insight Categories:
1. **Storage Health** — What's eating disk space (top file types, largest files, size distribution)
2. **Duplicate Intelligence** — Why duplicates exist (download copies, backup sprawl, cloud sync), how much is wasted
3. **File Staleness** — Ancient untouched files, forgotten downloads, temp file buildup
4. **Risk Alerts** — Folders with >50% duplication, suspiciously large files
5. **Quick Wins** — Concrete cleanup actions (clean temp, remove download dupes, etc.)

### Key Design: Deterministic-First
- SQL queries gather ALL raw statistics (no LLM needed for data)
- Template-based insights always work, even fully offline
- LLM only enhances descriptions with natural language (optional polish layer)
- 5-minute cache on both backend and frontend to avoid hammering LLM

---

## Files to Modify

### 1. `DeepDupService/Store.cs` — Add `GetDeepInsightData()`
New method runs 7 SQL queries in a single connection:
- Top 10 largest files
- Top 10 oldest files (by mtime)
- Total size by extension (top 15)
- Duplicate stats summary (group count, wasted files, wasted bytes)
- Folders by duplicate percentage (top 10 with >5 files)
- Temp/Downloads/Cache/Backup pattern detection
- Duplicate origin patterns (Downloads copies, manual copies, cloud sync dupes, backup dupes)

Returns a `DeepInsightData` class with sub-types for each query result.

### 2. `DeepDupService/Program.cs` — Add `GET /api/intelligence/deep-insights`
- Calls `store.GetDeepInsightData()`
- Builds deterministic insight cards from the raw data (template-based, always works)
- If LLM available: passes JSON summary to LLM for enhanced natural-language descriptions
- Returns `List<DeepInsightDto>` — each with category, title, description, impact, severity, action button info, data points
- Caches in memory for 5 minutes

Insight generation logic:
- Storage health: top extension by size, files >1GB
- Duplicate intel: total wasted space, origin patterns (download copies, backup dupes, etc.)
- Staleness: files untouched for years
- Quick wins: temp/cache folder cleanup opportunities (>100MB)
- Risk alerts: folders with >50% duplication ratio

### 3. `DeepDuplicateFinder/ServiceClient.cs` — Add DTO + API method
```csharp
DeepInsightDto: Category, Title, Description, Impact, Severity,
                ActionLabel?, ActionType?, ActionParam?, DataPoints?
GetDeepInsightsAsync() -> GET /api/intelligence/deep-insights (120s timeout)
```

### 4. `DeepDuplicateFinder/MainWindow.xaml` — Add nav button + InsightsPanel
- New sidebar nav button "AI Insights" (purple brain icon, between Search and Achievements)
- New `InsightsPanel` with:
  - Header with "Refresh Insights" button
  - Loading state (ProgressRing + text)
  - 4-column KPI row: Total Insights | Reclaimable | Warnings | Quick Wins
  - `InsightsCardContainer` StackPanel for programmatic card rendering
- Update `SetViewSections()` to add `insights` parameter

### 5. `DeepDuplicateFinder/MainWindow.xaml.cs` — Add all code-behind
- `NavInsightsBtn_Click` — navigation handler
- `PopulateInsightsPanel()` — fetch insights, populate KPI row, render cards grouped by category
- `BuildInsightCard(DeepInsightDto)` — programmatic card with severity badge, title, description, impact badge, data points, action button
- `InsightActionBtn_Click` — routes actions: `navigate_dupes`, `navigate_search`, `open_folder`
- `ParseColor()` helper, frontend 5-min cache (`_cachedInsights`)
- Category ordering: risk_alert > quick_win > duplicate_intel > storage_health > staleness

---

## Card UI Design
Each insight card is a styled Border containing:
- **Severity badge** (CRITICAL/WARNING/SUGGESTION/INFO) with color coding
- **Title** (bold, T1 color)
- **Description** (T2, wrapping text)
- **Impact badge** (teal background, e.g., "Impact: 2.3 GB")
- **Data points row** (up to 4 key-value pairs)
- **Action button** (right-aligned, routes to dupes/search/folder)

---

## Verification
1. Build both projects (0 warnings, 0 errors)
2. Start backend, hit `GET /api/intelligence/deep-insights` — verify JSON response with insight cards
3. Launch frontend, click "AI Insights" in sidebar — verify loading state, KPI cards, insight cards render
4. Click action buttons on insight cards — verify navigation to dupes/search/folder
5. Click "Refresh Insights" — verify re-fetch
6. Test without LLM running — verify template-based insights still work
