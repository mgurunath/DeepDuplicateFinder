import { createContext, useContext, useState, useEffect, useCallback, useRef } from 'react';
import * as api from './api';

const DataContext = createContext(null);

// eslint-disable-next-line react-refresh/only-export-components
export function useData() {
  return useContext(DataContext);
}

export function DataProvider({ children }) {
  const [connected, setConnected] = useState(false);
  const [progress, setProgress] = useState(null);
  const [stats, setStats] = useState(null);
  const [settings, setSettings] = useState(null);
  const [folders, setFolders] = useState([]);
  const [profile, setProfile] = useState(null);
  const [aiStatus, setAiStatus] = useState(null);
  const [diagnostics, setDiagnostics] = useState(null);
  const [recommendations, setRecommendations] = useState([]);
  const [deepInsights, setDeepInsights] = useState(null);
  const [achievements, setAchievements] = useState([]);
  const [missions, setMissions] = useState([]);
  const [xpFeed, setXpFeed] = useState([]);
  const [scanHistory, setScanHistory] = useState([]);
  const [fileTypes, setFileTypes] = useState([]);
  const [autoTune, setAutoTune] = useState(null);
  const pollRef = useRef(null);

  // Poll core data every 3 seconds
  const pollCore = useCallback(async () => {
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
      setConnected(true);
      if (prog) setProgress(prog);
      if (st) setStats(st);
      if (sett) setSettings(sett);
      setFolders(fld || []);
      if (prof) setProfile(prof);
      if (ai) setAiStatus(ai);
      if (diag) setDiagnostics(diag);
    } catch {
      setConnected(false);
    }
  }, []);

  // Load slow data once
  const loadSlowData = useCallback(async () => {
    const [recs, ach, miss, feed, hist, types, tune] = await Promise.all([
      api.getRecommendations().catch(() => []),
      api.getAchievements().catch(() => []),
      api.getMissions().catch(() => []),
      api.getXpFeed().catch(() => []),
      api.getScanHistory(10).catch(() => []),
      api.getFileTypes().catch(() => []),
      api.getAutoTuneState().catch(() => null),
    ]);
    setRecommendations(recs || []);
    setAchievements(ach || []);
    setMissions(miss || []);
    setXpFeed(feed || []);
    setScanHistory(hist || []);
    setFileTypes(types || []);
    if (tune) setAutoTune(tune);
  }, []);

  const loadInsights = useCallback(async () => {
    try {
      const timeout = new Promise((_, reject) => setTimeout(() => reject(new Error('timeout')), 10000));
      const ins = await Promise.race([api.getDeepInsights(), timeout]);
      setDeepInsights(ins || []);
    } catch {
      setDeepInsights([]);
    }
  }, []);

  const refreshAll = useCallback(async () => {
    await Promise.all([pollCore(), loadSlowData()]);
  }, [pollCore, loadSlowData]);

  useEffect(() => {
    // Schedule initial data fetch asynchronously to avoid synchronous setState in effect
    const t = setTimeout(() => { pollCore(); loadSlowData(); }, 0);
    pollRef.current = setInterval(pollCore, 3000);
    const slowInterval = setInterval(loadSlowData, 30000);
    return () => {
      clearTimeout(t);
      clearInterval(pollRef.current);
      clearInterval(slowInterval);
    };
  }, [pollCore, loadSlowData]);

  const value = {
    connected,
    progress,
    stats,
    settings,
    folders,
    profile,
    aiStatus,
    diagnostics,
    recommendations,
    deepInsights,
    achievements,
    missions,
    xpFeed,
    scanHistory,
    fileTypes,
    autoTune,
    loadInsights,
    refreshAll,
    // Actions
    startScan: async (opts) => { await api.startScan(opts); await pollCore(); },
    stopScan: async () => { await api.stopScan(); await pollCore(); },
    addFolder: async (path) => { await api.addFolder(path); setFolders(await api.getFolders()); },
    removeFolder: async (path) => { await api.removeFolder(path); setFolders(await api.getFolders()); },
    setCpu: async (v) => { await api.setCpu(v); setSettings(await api.getSettings()); },
    setCourtesy: async (v) => { await api.setCourtesy(v); setSettings(await api.getSettings()); },
    setHiddenFiles: async (v) => { await api.setHiddenFiles(v); setSettings(await api.getSettings()); },
    setDeleteMode: async (m) => { await api.setDeleteMode(m); setSettings(await api.getSettings()); },
    setIntelligenceMode: async (m) => { await api.setIntelligenceMode(m); const s = await api.getIntelligenceStatus(); setAiStatus(s); },
    setModel: async (n) => { await api.setModel(n); const s = await api.getIntelligenceStatus(); setAiStatus(s); },
    setPrivacySettings: api.setPrivacySettings,
    setPin: api.setPin,
    pruneScan: api.pruneScan,
  };

  return <DataContext.Provider value={value}>{children}</DataContext.Provider>;
}
