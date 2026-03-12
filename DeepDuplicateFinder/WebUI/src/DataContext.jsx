import { createContext, useContext, useState, useEffect, useCallback, useRef } from 'react';
import * as api from './api';

const DataContext = createContext(null);

// eslint-disable-next-line react-refresh/only-export-components
export function useData() {
  return useContext(DataContext);
}

/**
 * Visibility-aware polling:
 * - Pauses all polling when browser tab is hidden
 * - Fast poll (3s): progress, stats, settings, folders, profile, AI, diagnostics
 * - Medium poll (15s): smartFolders, alerts, storageStatus, cloudStatus, contentCategories
 * - Slow poll (30s): recommendations, achievements, missions, xpFeed, scanHistory, fileTypes, autoTune
 * - Lazy (on-demand only): searchHistory, indexingConfig, archive inspection, file tags, export, diagnostics estimate
 */
export function DataProvider({ children }) {
  // --- Core state (fast poll) ---
  const [connected, setConnected] = useState(false);
  const [progress, setProgress] = useState(null);
  const [stats, setStats] = useState(null);
  const [settings, setSettings] = useState(null);
  const [folders, setFolders] = useState([]);
  const [profile, setProfile] = useState(null);
  const [aiStatus, setAiStatus] = useState(null);
  const [diagnostics, setDiagnostics] = useState(null);

  // --- Medium poll state ---
  const [smartFolders, setSmartFolders] = useState([]);
  const [alerts, setAlerts] = useState([]);
  const [storageStatus, setStorageStatus] = useState(null);
  const [cloudStatus, setCloudStatus] = useState(null);
  const [contentCategories, setContentCategories] = useState([]);
  const [folderCoverage, setFolderCoverage] = useState([]);
  const [coverageSummary, setCoverageSummary] = useState(null);

  // --- Slow poll state ---
  const [recommendations, setRecommendations] = useState([]);
  const [deepInsights, setDeepInsights] = useState(null);
  const [achievements, setAchievements] = useState([]);
  const [missions, setMissions] = useState([]);
  const [xpFeed, setXpFeed] = useState([]);
  const [scanHistory, setScanHistory] = useState([]);
  const [fileTypes, setFileTypes] = useState([]);
  const [autoTune, setAutoTune] = useState(null);

  // --- Lazy state (loaded on demand, not polled) ---
  const [searchHistory, setSearchHistory] = useState([]);
  const [indexingConfig, setIndexingConfig] = useState(null);

  // Visibility tracking
  const visibleRef = useRef(true);
  const fastRef = useRef(null);
  const mediumRef = useRef(null);
  const slowRef = useRef(null);
  const isMountedRef = useRef(true);

  // Track visibility to pause polling when tab is hidden
  useEffect(() => {
    const handleVisibility = () => { visibleRef.current = !document.hidden; };
    document.addEventListener('visibilitychange', handleVisibility);
    return () => document.removeEventListener('visibilitychange', handleVisibility);
  }, []);

  // ── Fast poll (3s): core operational data ──
  const pollCore = useCallback(async () => {
    if (!visibleRef.current) return;
    try {
      const [prog, st, sett, fld, prof, ai, diag] = await Promise.all([
        api.getProgress().catch(() => null),
        api.getStats().catch(() => null),
        api.getSettings().catch(() => null),
        api.getFolders().catch(() => []),
        api.getGamificationProfile().catch(() => null),
        api.getIntelligenceStatus().catch(() => null),
        api.getDiagnostics().catch(() => null),
      ]);
      if (!isMountedRef.current) return;
      setConnected(true);
      if (prog) setProgress(prog);
      if (st) setStats(st);
      if (sett) setSettings(sett);
      setFolders(fld || []);
      if (prof) setProfile(prof);
      if (ai) setAiStatus(ai);
      if (diag) setDiagnostics(diag);
    } catch {
      if (!isMountedRef.current) return;
      setConnected(false);
    }
  }, []);

  // ── Medium poll (15s): secondary operational data ──
  const pollMedium = useCallback(async () => {
    if (!visibleRef.current) return;
    const [sf, al, ss, cs, cc, fc, fcSum] = await Promise.all([
      api.getSmartFolders().catch(() => []),
      api.getAlerts().catch(() => []),
      api.getStorageStatus().catch(() => null),
      api.getCloudStatus().catch(() => null),
      api.getContentCategories().catch(() => []),
      api.getCoverage().catch(() => []),
      api.getCoverageSummary().catch(() => null),
    ]);
    if (!isMountedRef.current) return;
    setSmartFolders(sf || []);
    setAlerts(al || []);
    if (ss) setStorageStatus(ss);
    if (cs) setCloudStatus(cs);
    setContentCategories(cc || []);
    setFolderCoverage(fc || []);
    if (fcSum) setCoverageSummary(fcSum);
  }, []);

  // ── Slow poll (30s): analytics/gamification data ──
  const loadSlowData = useCallback(async () => {
    if (!visibleRef.current) return;
    const [recs, ach, miss, feed, hist, types, tune] = await Promise.all([
      api.getRecommendations().catch(() => []),
      api.getAchievements().catch(() => []),
      api.getMissions().catch(() => []),
      api.getXpFeed().catch(() => []),
      api.getScanHistory(10).catch(() => []),
      api.getFileTypes().catch(() => []),
      api.getAutoTuneState().catch(() => null),
    ]);
    if (!isMountedRef.current) return;
    setRecommendations(recs || []);
    setAchievements(ach || []);
    setMissions(miss || []);
    setXpFeed(feed || []);
    setScanHistory(hist || []);
    setFileTypes(types || []);
    if (tune) setAutoTune(tune);
  }, []);

  // ── Deep insights (on-demand with timeout) ──
  const loadInsights = useCallback(async () => {
    try {
      const timeout = new Promise((_, reject) => setTimeout(() => reject(new Error('timeout')), 10000));
      const ins = await Promise.race([api.getDeepInsights(), timeout]);
      if (!isMountedRef.current) return;
      setDeepInsights(ins || []);
    } catch {
      if (!isMountedRef.current) return;
      setDeepInsights([]);
    }
  }, []);

  // ── Lazy loaders (on-demand, not polled) ──
  const loadSearchHistory = useCallback(async (limit = 20) => {
    try {
      const h = await api.getSearchHistory(limit);
      setSearchHistory(h || []);
      return h || [];
    } catch { setSearchHistory([]); return []; }
  }, []);

  const loadIndexingConfig = useCallback(async () => {
    try {
      const c = await api.getIndexingConfig();
      setIndexingConfig(c);
      return c;
    } catch { return null; }
  }, []);

  // ── Refresh all ──
  const refreshAll = useCallback(async () => {
    await Promise.all([pollCore(), pollMedium(), loadSlowData()]);
  }, [pollCore, pollMedium, loadSlowData]);

  // ── Start polling intervals ──
  useEffect(() => {
    const t = setTimeout(() => { pollCore(); pollMedium(); loadSlowData(); }, 0);
    fastRef.current = setInterval(pollCore, 3000);
    mediumRef.current = setInterval(pollMedium, 15000);
    slowRef.current = setInterval(loadSlowData, 30000);
    return () => {
      isMountedRef.current = false;
      clearTimeout(t);
      clearInterval(fastRef.current);
      clearInterval(mediumRef.current);
      clearInterval(slowRef.current);
    };
  }, [pollCore, pollMedium, loadSlowData]);

  // ── Action methods ──
  const value = {
    // Connection
    connected,

    // Fast poll data
    progress, stats, settings, folders, profile, aiStatus, diagnostics,

    // Medium poll data
    smartFolders, alerts, storageStatus, cloudStatus, contentCategories,
    folderCoverage, coverageSummary,

    // Slow poll data
    recommendations, deepInsights, achievements, missions, xpFeed,
    scanHistory, fileTypes, autoTune,

    // Lazy data
    searchHistory, indexingConfig,

    // Loaders
    loadInsights,
    loadSearchHistory,
    loadIndexingConfig,
    refreshAll,

    // Scan actions
    startScan: async (opts) => { await api.startScan(opts); await pollCore(); },
    stopScan: async () => { await api.stopScan(); await pollCore(); },
    pruneScan: api.pruneScan,

    // Folder actions
    addFolder: async (path) => { await api.addFolder(path); setFolders(await api.getFolders()); },
    removeFolder: async (path) => { await api.removeFolder(path); setFolders(await api.getFolders()); },

    // Settings actions
    setCpu: async (v) => { await api.setCpu(v); setSettings(await api.getSettings()); },
    setCourtesy: async (v) => { await api.setCourtesy(v); setSettings(await api.getSettings()); },
    setHiddenFiles: async (v) => { await api.setHiddenFiles(v); setSettings(await api.getSettings()); },
    setDeleteMode: async (m) => { await api.setDeleteMode(m); setSettings(await api.getSettings()); },
    setIntelligenceMode: async (m) => { await api.setIntelligenceMode(m); const s = await api.getIntelligenceStatus(); setAiStatus(s); },
    setModel: async (n) => { await api.setModel(n); const s = await api.getIntelligenceStatus(); setAiStatus(s); },
    setPrivacySettings: api.setPrivacySettings,
    setPin: api.setPin,

    // Alert actions
    markAlertRead: async (id) => {
      await api.markAlertRead(id);
      setAlerts(prev => prev.map(a => a.id === id ? { ...a, isRead: true } : a));
    },

    // Export (triggers download — returns blob URL or data)
    exportDuplicates: api.exportDuplicates,

    // On-demand inspection
    inspectArchive: api.inspectArchive,

    // File preview
    getFilePreview: api.getFilePreview,

    // File tags (on-demand per file)
    getFileTags: api.getFileTags,

    // Folder coverage actions
    deferFolder: async (path) => { await api.deferFolder(path); setFolderCoverage(await api.getCoverage().catch(() => [])); },
    excludeFolder: async (path) => { await api.excludeFolder(path); setFolderCoverage(await api.getCoverage().catch(() => [])); },
    includeFolder: async (path) => { await api.includeFolder(path); setFolderCoverage(await api.getCoverage().catch(() => [])); },
  };

  return <DataContext.Provider value={value}>{children}</DataContext.Provider>;
}
