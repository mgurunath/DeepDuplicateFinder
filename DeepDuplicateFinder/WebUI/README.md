# DeepSearch Web UI

React 19 frontend for DeepSearch, built with Vite 7 and Tailwind CSS v4.

## Architecture

The web UI operates in two mutually exclusive modes:

### Search Mode (default)
- Full-width layout, no sidebars, no data polling
- `SearchHome` -- clean search homepage with smart chips
- `SearchResults` -- results page with SearchOrchestrator pipeline
- Uses direct `api.*` calls (no DataContext)

### Dashboard Mode
- Sidebar + content layout with DataContext polling
- `CommandCenter` -- coverage-first dashboard landing
- `ScanEngine` -- duplicate intelligence views
- `SmartCleanup` -- cleanup recommendations
- `SettingsPage` -- configuration with folder coverage table
- Wrapped in `DataProvider` for 3-tier visibility-aware polling

## Development

```bash
npm install
npm run dev
```

Dev server starts on `http://localhost:5173` with HMR. Requires the backend service running on `http://localhost:5178`.

## Build

```bash
npm run build
```

Production build outputs to `dist/`.

## Key Files

| File | Purpose |
|------|---------|
| `src/App.jsx` | Dual-mode router (search vs dashboard) |
| `src/api.js` | API client (50+ endpoints) |
| `src/DataContext.jsx` | Dashboard polling tree |
| `src/pages/SearchHome.jsx` | Search homepage |
| `src/pages/SearchResults.jsx` | Results + SearchOrchestrator |
| `src/pages/CommandCenter.jsx` | Coverage-first dashboard |
| `src/pages/SettingsPage.jsx` | Settings + Startup tab |
| `src/components/Sidebar.jsx` | Navigation (Search/Dashboard/System) |

## Stack

- React 19 (functional components + hooks)
- Vite 7 (build tooling)
- Tailwind CSS v4 (utility-first styling)
- Lucide React (iconography)

---

Copyright 2026 JaitraLabs. Licensed under Apache 2.0.
