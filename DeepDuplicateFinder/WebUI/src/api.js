const BASE = '/api';

async function request(path, options = {}) {
  const res = await fetch(`${BASE}${path}`, {
    headers: { 'Content-Type': 'application/json' },
    ...options,
  });
  if (!res.ok) {
    const text = await res.text().catch(() => '');
    throw new Error(`API ${res.status}: ${text}`);
  }
  return res.json();
}

const get = (path) => request(path);
const post = (path, body) => request(path, { method: 'POST', body: body ? JSON.stringify(body) : undefined });

// Health
export const getHealth = () => get('/health');

// Progress & Stats
export const getProgress = () => get('/progress');
export const getStats = () => get('/stats');
export const getFileTypes = () => get('/stats/types');

// Scan Control
export const startScan = (opts) => post('/scan/start', opts);
export const stopScan = () => post('/scan/stop');
export const pruneScan = () => post('/scan/prune');
export const getScanHistory = (limit = 20) => get(`/scan/history?limit=${limit}`);

// Folders
export const getFolders = () => get('/folders');
export const addFolder = (path) => post('/folders/add', { path });
export const removeFolder = (path) => post('/folders/remove', { path });

// Duplicates
export const getExactDupes = (minCount = 2) => get(`/dupes/exact?minCount=${minCount}`);
export const getNearDupes = () => get('/dupes/near');
export const getFolderDupes = () => get('/dupes/folders');
export const getVideoOverlaps = () => get('/dupes/video-overlaps');
export const deleteSelected = (body) => post('/dupes/delete-selected', body);

// Search
export const search = (q) => get(`/search?q=${encodeURIComponent(q)}`);

// Settings
export const getSettings = () => get('/settings');
export const setCpu = (maxPercent) => post('/settings/cpu', { maxPercent });
export const setDeleteMode = (mode) => post('/settings/delete-mode', { mode });
export const setCourtesy = (opts) => post('/settings/courtesy', opts);
export const getCourtesy = () => get('/settings/courtesy');
export const setHiddenFiles = (include) => post('/settings/hidden-files', { include });

// Intelligence / AI
export const getIntelligenceStatus = () => get('/intelligence/status');
export const setIntelligenceMode = (mode) => post('/intelligence/mode', { mode });
export const getModels = () => get('/intelligence/models');
export const setModel = (name) => post('/intelligence/model', { name });
export const getRecommendations = () => get('/intelligence/recommendations');
export const getDeepInsights = () => get('/intelligence/deep-insights');
export const explainDuplicates = (sha256) => post('/intelligence/explain-duplicates', { sha256 });
export const queryAI = (query) => post('/intelligence/query', { query });

// Gamification
export const getGamificationProfile = () => get('/gamification/profile');
export const getAchievements = () => get('/gamification/achievements');
export const getMissions = () => get('/gamification/missions');
export const getXpFeed = () => get('/gamification/feed');
export const postGamificationEvent = (body) => post('/gamification/event', body);

// Privacy
export const getPrivacyStatus = () => get('/privacy/status');
export const lockApp = () => post('/privacy/lock');
export const unlockApp = (pin) => post('/privacy/unlock', { pin });
export const setPin = (pin) => post('/privacy/set-pin', { pin });
export const setPrivacySettings = (opts) => post('/privacy/settings', opts);

// Diagnostics
export const getDiagnostics = () => get('/diagnostics');
export const getDiagnosticsEstimate = () => get('/diagnostics/estimate');

// Search History
export const getSearchHistory = (limit = 20) => get(`/search/history?limit=${limit}`);

// Containment / Subset Duplicates
export const getContainmentDupes = (minBlocks = 1) => get(`/dupes/contains?minBlocks=${minBlocks}`);

// Content Categories
export const getContentCategories = () => get('/content/categories');
export const getFilesByCategory = (category) => get(`/content/by-category?category=${encodeURIComponent(category)}`);

// Cloud
export const getCloudStatus = () => get('/cloud/status');

// Storage & Drives
export const getStorageStatus = () => get('/storage/status');

// Tags
export const getFileTags = (fileId) => get(`/tags?fileId=${fileId}`);

// Smart Folders
export const getSmartFolders = () => get('/smart-folders');

// Alerts
export const getAlerts = () => get('/alerts');
export const markAlertRead = (id) => post(`/alerts/read`, { id });

// Export
export const exportDuplicates = (format = 'csv') => get(`/export/duplicates?format=${format}`);

// Indexing Config
export const getIndexingConfig = () => get('/indexing/config');

// Archive Inspection
export const inspectArchive = (path) => get(`/archive/inspect?path=${encodeURIComponent(path)}`);

// File Preview (secured — only serves files within watched roots)
export const getFilePreview = (path) => get(`/file/preview?path=${encodeURIComponent(path)}`);

// Real-time Watcher Status
export const getWatcherStatus = () => get('/watcher/status');

// Adaptive Intelligence
export const getAdaptiveInsights = () => get('/adaptive/insights');
export const getAdaptiveSummary = () => get('/adaptive/summary');
export const getAutoTuneState = () => get('/adaptive/tune-state');

// File actions
export const deleteFile = (path) => post('/files/delete', { path });

// Folder Coverage
export const getCoverage = () => get('/coverage');
export const getCoverageSummary = () => get('/coverage/summary');
export const deferFolder = (path) => post('/coverage/defer', { path });
export const excludeFolder = (path) => post('/coverage/exclude', { path });
export const includeFolder = (path) => post('/coverage/include', { path });

// Startup
export const getStartupSetting = () => get('/settings/startup');
export const setStartupSetting = (enabled) => post('/settings/startup', { enabled });

// Profiles
export const getProfiles = () => get('/profiles');
export const switchProfile = (profileId) => post('/profiles/switch', { profileId });

// Utility
export function formatBytes(bytes) {
  if (!bytes || bytes === 0) return '0 B';
  const k = 1024;
  const sizes = ['B', 'KB', 'MB', 'GB', 'TB'];
  const i = Math.floor(Math.log(bytes) / Math.log(k));
  return parseFloat((bytes / Math.pow(k, i)).toFixed(1)) + ' ' + sizes[i];
}

export function formatNumber(n) {
  if (n == null) return '0';
  if (n >= 1000000) return (n / 1000000).toFixed(1) + 'M';
  if (n >= 1000) return (n / 1000).toFixed(1) + 'K';
  return n.toLocaleString();
}

export function timeAgo(dateStr) {
  if (!dateStr) return '';
  const d = new Date(dateStr);
  const now = new Date();
  const diffMs = now - d;
  const mins = Math.floor(diffMs / 60000);
  if (mins < 1) return 'just now';
  if (mins < 60) return `${mins}m ago`;
  const hrs = Math.floor(mins / 60);
  if (hrs < 24) return `${hrs}h ago`;
  const days = Math.floor(hrs / 24);
  return `${days}d ago`;
}

// Diagnostics (Fortune-10 QA)
export const getIndexIntegrity = () => get('/diagnostics/integrity');
export const getDbHealth = () => get('/diagnostics/db-health');
export const getDiskSpace = () => get('/diagnostics/disk-space');
export const getTimestampHealth = () => get('/diagnostics/timestamp-health');
export const verifyHashes = (sample = 100) => get(`/diagnostics/verify-hashes?sample=${sample}`);
export const cleanOrphans = () => post('/diagnostics/clean-orphans', {});
export const searchRanked = (query, limit = 200) => get(`/search/ranked?q=${encodeURIComponent(query)}&limit=${limit}`);
export const getApiVersion = () => get('/version');
