import { useState, useEffect, useMemo, useCallback } from 'react';
import {
  Cpu, Settings, Pause, Play, FileText, Activity, FolderOpen,
  Layers, Copy, Archive, Sliders, ChevronDown, ChevronRight,
  Search, AlertCircle, FileImage, FileVideo, File, FileCode,
  Package, HardDrive, Zap, Clock, BatteryCharging,
} from 'lucide-react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import Button from '../components/Button';
import Toggle from '../components/Toggle';
import { useData } from '../DataContext';
import { formatNumber, formatBytes, getNearDupes, getContainmentDupes, inspectArchive } from '../api';

/* ─── Static / Fallback Data ─── */

const logEntries = [
  { time: '14:32:18', description: 'Scanning Downloads/Videos', files: '1,247', status: 'active' },
  { time: '14:31:42', description: 'Hash comparison completed', files: '8,432', status: 'complete' },
  { time: '14:30:15', description: 'Indexed Documents folder', files: '3,891', status: 'complete' },
  { time: '14:28:33', description: 'Perceptual hash generated', files: '524', status: 'complete' },
];

const fileTypeSegments = [
  { label: 'Photos', percent: 35, color: '#00E5A0', textDark: false },
  { label: 'Videos', percent: 28, color: '#EA4D9B', textDark: false },
  { label: 'Documents', percent: 24, color: '#00D4FF', textDark: false },
  { label: 'Archives', percent: 13, color: '#FFD93D', textDark: true },
];

const particleColors = ['#00E5A0', '#EA4D9B', '#00D4FF', '#FFD93D'];

// Pre-compute particle styles to avoid Math.random during render
const particleStyles = Array.from({ length: 40 }, (_, i) => ({
  left: `${(i * 17 + 3) % 100}%`,
  color: particleColors[i % particleColors.length],
  backgroundColor: particleColors[i % particleColors.length],
  animationDuration: `${3 + ((i * 7) % 20) / 10}s`,
  animationDelay: `${((i * 13) % 30) / 10}s`,
  '--random-x': (((i * 11 + 5) % 20 - 10) / 10).toFixed(2),
}));

/* ─── Tab Definitions ─── */

const TABS = [
  { id: 'scan', label: 'Scan', icon: Cpu },
  { id: 'near-dupes', label: 'Near Duplicates', icon: Layers },
  { id: 'containment', label: 'Containment', icon: Copy },
  { id: 'archives', label: 'Archives', icon: Archive },
];

/* ─── Helpers ─── */

function getFileIcon(fileName) {
  if (!fileName) return File;
  const ext = fileName.split('.').pop()?.toLowerCase() || '';
  const imageExts = ['jpg', 'jpeg', 'png', 'gif', 'bmp', 'webp', 'svg', 'tiff', 'ico', 'heic', 'raw'];
  const videoExts = ['mp4', 'mkv', 'avi', 'mov', 'wmv', 'flv', 'webm', 'mpeg', 'mpg', 'm4v'];
  const codeExts = ['js', 'jsx', 'ts', 'tsx', 'py', 'java', 'c', 'cpp', 'cs', 'go', 'rs', 'rb', 'php'];
  const archiveExts = ['zip', 'rar', '7z', 'tar', 'gz', 'bz2', 'xz', 'iso', 'cab'];
  if (imageExts.includes(ext)) return FileImage;
  if (videoExts.includes(ext)) return FileVideo;
  if (codeExts.includes(ext)) return FileCode;
  if (archiveExts.includes(ext)) return Package;
  return FileText;
}

function getFileName(filePath) {
  if (!filePath) return 'Unknown';
  return filePath.split(/[/\\]/).pop() || filePath;
}

/* ─── Main Component ─── */

export default function ScanEngine() {
  const { progress, stats, scanHistory, fileTypes, startScan, stopScan, settings, indexingConfig, loadIndexingConfig } = useData();

  const isScanning = progress?.isRunning ?? false;

  const [activeTab, setActiveTab] = useState('scan');
  const [cycleProgress, setCycleProgress] = useState(0);
  const [perceptualHashEnabled, setPerceptualHashEnabled] = useState(true);

  // Near-duplicate state
  const [nearDupes, setNearDupes] = useState(null);
  const [nearDupesLoading, setNearDupesLoading] = useState(false);
  const [nearDupesError, setNearDupesError] = useState(null);
  const [expandedGroup, setExpandedGroup] = useState(null);

  // Containment state
  const [containmentDupes, setContainmentDupes] = useState(null);
  const [containmentLoading, setContainmentLoading] = useState(false);
  const [containmentError, setContainmentError] = useState(null);

  // Archive inspector state
  const [archivePath, setArchivePath] = useState('');
  const [archiveResult, setArchiveResult] = useState(null);
  const [archiveLoading, setArchiveLoading] = useState(false);
  const [archiveError, setArchiveError] = useState(null);

  // Indexing config loaded flag
  const [configLoaded, setConfigLoaded] = useState(false);

  /* ─── Indeterminate shimmer position (for when no real progress %) ─── */
  useEffect(() => {
    if (!isScanning) { setCycleProgress(0); return; }
    const interval = setInterval(() => {
      setCycleProgress((prev) => (prev >= 100 ? 0 : prev + 0.5));
    }, 50);
    return () => clearInterval(interval);
  }, [isScanning]);

  /* ─── Lazy data loaders ─── */

  const loadNearDupes = useCallback(async () => {
    if (nearDupes !== null) return; // already loaded
    setNearDupesLoading(true);
    setNearDupesError(null);
    try {
      const data = await getNearDupes();
      setNearDupes(Array.isArray(data) ? data : data?.groups || []);
    } catch (err) {
      setNearDupesError(err.message || 'Failed to load near-duplicate data');
      setNearDupes([]);
    } finally {
      setNearDupesLoading(false);
    }
  }, [nearDupes]);

  const loadContainment = useCallback(async () => {
    if (containmentDupes !== null) return;
    setContainmentLoading(true);
    setContainmentError(null);
    try {
      const data = await getContainmentDupes();
      setContainmentDupes(Array.isArray(data) ? data : data?.items || []);
    } catch (err) {
      setContainmentError(err.message || 'Failed to load containment data');
      setContainmentDupes([]);
    } finally {
      setContainmentLoading(false);
    }
  }, [containmentDupes]);

  const handleInspectArchive = useCallback(async () => {
    if (!archivePath.trim()) return;
    setArchiveLoading(true);
    setArchiveError(null);
    setArchiveResult(null);
    try {
      const data = await inspectArchive(archivePath.trim());
      setArchiveResult(data);
    } catch (err) {
      setArchiveError(err.message || 'Failed to inspect archive');
    } finally {
      setArchiveLoading(false);
    }
  }, [archivePath]);

  /* ─── Tab switch handler (lazy loading) ─── */
  const handleTabClick = useCallback((tabId) => {
    setActiveTab(tabId);
    if (tabId === 'near-dupes') loadNearDupes();
    if (tabId === 'containment') loadContainment();
    if (tabId === 'scan' && !configLoaded) {
      loadIndexingConfig();
      setConfigLoaded(true);
    }
  }, [loadNearDupes, loadContainment, loadIndexingConfig, configLoaded]);

  // Load indexing config when first visiting scan tab (on mount)
  useEffect(() => {
    if (!configLoaded) {
      loadIndexingConfig();
      setConfigLoaded(true);
    }
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  /* ─── Live KPI values ─── */
  const schedulerState = progress?.schedulerState || 'Idle';
  const filesScannedVal = progress?.filesScanned || stats?.totalFiles || 0;
  const filesHashedVal = progress?.filesHashed || 0;
  const foldersVisitedVal = progress?.directoriesVisited || stats?.totalDirectories || 0;
  const cpuVal = Math.round(progress?.cpuPercent || 0);
  // Proportional gauges: hash progress as fraction of scanned
  const hashPct = filesScannedVal > 0 ? Math.min(100, Math.round((filesHashedVal / filesScannedVal) * 100)) : 0;
  const kpiLive = [
    { label: 'Files Scanned', value: formatNumber(filesScannedVal), icon: FileText, color: '#00D4FF', pct: isScanning ? 100 : (filesScannedVal > 0 ? 100 : 0) },
    { label: 'Files Hashed', value: formatNumber(filesHashedVal), icon: Activity, color: '#00E5A0', pct: hashPct },
    { label: 'Folders Visited', value: formatNumber(foldersVisitedVal), icon: FolderOpen, color: '#7B61FF', pct: foldersVisitedVal > 0 ? 100 : 0 },
    { label: 'CPU Usage', value: `${cpuVal}%`, icon: Cpu, color: '#FFD93D', pct: cpuVal },
  ];

  /* ─── Live Activity Log ─── */
  const liveLogEntries = useMemo(() => {
    if (scanHistory && scanHistory.length > 0) {
      return scanHistory.slice(0, 4).map((entry) => {
        const dateStr = entry.completedAt || entry.startedAt;
        const time = dateStr ? new Date(dateStr).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' }) : '--:--:--';
        return {
          time,
          description: `Scan #${entry.id}`,
          files: formatNumber(entry.filesScanned),
          status: entry.completedAt ? 'complete' : 'active',
        };
      });
    }
    return logEntries;
  }, [scanHistory]);

  /* ─── Live File Type Distribution ─── */
  const liveFileTypeSegments = useMemo(() => {
    if (fileTypes && fileTypes.length > 0) {
      const categories = { Photos: 0, Videos: 0, Documents: 0, Archives: 0 };
      const imageExts = ['jpg', 'jpeg', 'png', 'gif', 'bmp', 'webp', 'svg', 'tiff', 'ico', 'heic', 'raw'];
      const videoExts = ['mp4', 'mkv', 'avi', 'mov', 'wmv', 'flv', 'webm', 'mpeg', 'mpg', 'm4v'];
      const docExts = ['pdf', 'doc', 'docx', 'xls', 'xlsx', 'ppt', 'pptx', 'txt', 'csv', 'rtf', 'odt', 'md'];
      const archiveExts = ['zip', 'rar', '7z', 'tar', 'gz', 'bz2', 'xz', 'iso', 'cab'];

      let total = 0;
      fileTypes.forEach((ft) => {
        const ext = (ft.ext || ft.extension || '').replace(/^\./, '').toLowerCase();
        const count = ft.total || ft.count || ft.fileCount || 0;
        total += count;
        if (imageExts.includes(ext)) categories.Photos += count;
        else if (videoExts.includes(ext)) categories.Videos += count;
        else if (docExts.includes(ext)) categories.Documents += count;
        else if (archiveExts.includes(ext)) categories.Archives += count;
      });

      if (total > 0) {
        const colors = { Photos: '#00E5A0', Videos: '#EA4D9B', Documents: '#00D4FF', Archives: '#FFD93D' };
        const darkText = { Photos: false, Videos: false, Documents: false, Archives: true };
        return Object.entries(categories)
          .filter(([, count]) => count > 0)
          .map(([label, count]) => ({
            label,
            percent: Math.round((count / total) * 100) || 1,
            color: colors[label],
            textDark: darkText[label],
          }));
      }
    }
    return fileTypeSegments;
  }, [fileTypes]);

  /* ─── Live Scan Settings ─── */
  const liveScanSettings = useMemo(() => {
    const cpuVal = settings?.cpuMaxPercent;
    const courtesyVal = settings?.courtesyMode;
    const phaseVal = progress?.currentPhase || progress?.phase;

    return [
      { setting: 'Hash Type', value: 'SHA-256 + MD5', badge: 'Active', badgeVariant: 'success' },
      { setting: 'CPU Cap', value: cpuVal != null ? `Max ${cpuVal}%` : '4 concurrent threads', badge: cpuVal != null ? `${cpuVal}%` : '4x', badgeVariant: cpuVal != null ? 'info' : 'purple' },
      { setting: 'Courtesy Mode', value: courtesyVal != null ? String(courtesyVal) : 'For images and videos', badge: courtesyVal != null ? (courtesyVal ? 'On' : 'Off') : 'Off', badgeVariant: courtesyVal ? 'success' : 'info', toggle: true },
      { setting: 'Current Phase', value: phaseVal || 'Idle', badge: phaseVal ? 'Active' : 'Idle', badgeVariant: phaseVal ? 'success' : 'info' },
    ];
  }, [settings, progress]);

  /* ─── Live progress bar percentage ─── */
  // Real progress: use filesHashed / filesScanned as a proxy (hashing is the longest phase)
  // If we have both, that's the real completion signal. Otherwise show indeterminate.
  const hasRealProgress = progress?.filesScanned > 0 && progress?.filesHashed >= 0;
  const realPercent = hasRealProgress
    ? Math.min(Math.round((progress.filesHashed / progress.filesScanned) * 100), 100)
    : null;
  const progressBarPercent = realPercent ?? (isScanning ? 100 : 0);
  const isIndeterminate = isScanning && realPercent === null;

  /* ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━ */
  /* ─── RENDER ─── */
  /* ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━ */

  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* Header */}
      <div className="animate-fadeIn mb-6">
        <div className="flex items-center justify-between">
          <div>
            <div className="flex items-center gap-3 mb-1">
              <div className="w-10 h-10 rounded-xl bg-gradient-to-br from-[#00D4FF] to-[#7B61FF] flex items-center justify-center shadow-[0_0_20px_rgba(0,212,255,0.3)]">
                <Cpu className="w-5 h-5 text-white" />
              </div>
              <h1 className="text-3xl font-bold text-[#F0F4FF]">Scan Engine</h1>
            </div>
            <p className="text-[#A8B4D0]">Real-time file system analysis and deduplication</p>
          </div>
          <div className="flex items-center gap-3">
            <Button variant="secondary" size="md" onClick={() => isScanning ? stopScan() : startScan()}>
              {isScanning ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4" />}
              {isScanning ? 'Pause' : 'Resume'}
            </Button>
            <Button variant="primary" size="md">
              <Settings className="w-4 h-4" />
              Configure
            </Button>
          </div>
        </div>
      </div>

      {/* ─── Tab Navigation ─── */}
      <div className="mb-6">
        <div
          className="flex gap-1 p-1 rounded-xl"
          style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.6))' }}
        >
          {TABS.map((tab) => {
            const Icon = tab.icon;
            const isActive = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                onClick={() => handleTabClick(tab.id)}
                className={`flex items-center gap-2 px-4 py-2.5 rounded-lg text-sm font-medium transition-all duration-300 ${
                  isActive
                    ? 'bg-gradient-to-r from-[#3B82F6]/20 to-[#6366F1]/20 border border-[rgba(59,130,246,0.4)] shadow-[0_0_15px_rgba(59,130,246,0.15)]'
                    : 'hover:bg-[rgba(255,255,255,0.04)]'
                }`}
                style={{
                  color: isActive ? 'var(--accent-cyan, #00D4FF)' : 'var(--text-secondary, #A8B4D0)',
                }}
              >
                <Icon className="w-4 h-4" />
                {tab.label}
              </button>
            );
          })}
        </div>
      </div>

      {/* ━━━ TAB: Scan (default — existing content) ━━━ */}
      {activeTab === 'scan' && (
        <>
          {/* Live Scan Visualization */}
          <div className="animate-scaleIn mb-6">
            <GlassCard className="p-6">
              <div className="flex items-center justify-between mb-4">
                <div>
                  <h2 className="text-lg font-bold text-[#F0F4FF]">Live Scan Visualization</h2>
                  <p className="text-[#A8B4D0] text-sm">Color-coded file type processing</p>
                </div>
                <StatusBadge variant={isScanning ? 'success' : schedulerState === 'Monitoring' ? 'info' : 'warning'}>
                  <span className="flex items-center gap-1.5">
                    {isScanning && <span className="w-2 h-2 bg-[#00E5A0] rounded-full animate-pulse" />}
                    {schedulerState.toUpperCase()}
                  </span>
                </StatusBadge>
              </div>

              {/* Scan Particles */}
              <div className="scan-particles-container mb-4">
                {particleStyles.map((ps, i) => (
                  <div
                    key={i}
                    className="scan-particle"
                    style={ps}
                  />
                ))}
              </div>

              {/* Progress Bar */}
              <div className="h-3 bg-[#141B2D] rounded-full overflow-hidden mb-2 relative">
                {isIndeterminate ? (
                  /* Indeterminate: a sliding highlight that sweeps left-to-right */
                  <div
                    className="absolute h-full rounded-full"
                    style={{
                      width: '30%',
                      left: `${cycleProgress * 0.7}%`,
                      background: 'linear-gradient(90deg, transparent, #00D4FF, #7B61FF, transparent)',
                      transition: 'left 50ms linear',
                    }}
                  />
                ) : (
                  /* Determinate: real percentage bar */
                  <div
                    className="h-full bg-gradient-to-r from-[#00E5A0] via-[#00D4FF] to-[#7B61FF] rounded-full transition-all duration-500 relative"
                    style={{ width: `${progressBarPercent}%` }}
                  >
                    <div
                      className="absolute inset-0 rounded-full"
                      style={{
                        background: 'linear-gradient(90deg, transparent, rgba(255,255,255,0.2), transparent)',
                        backgroundSize: '200% 100%',
                        animation: 'shimmer 2s linear infinite',
                      }}
                    />
                  </div>
                )}
              </div>
              <div className="flex items-center justify-between">
                <span className="text-[#A8B4D0] text-sm">
                  {progress?.phase || progress?.currentPhase || 'Overall Progress'}
                </span>
                <span className="text-[#F0F4FF] text-sm font-semibold">
                  {isIndeterminate
                    ? `${formatNumber(progress?.filesScanned || 0)} files scanned`
                    : `${progressBarPercent}%`
                  }
                </span>
              </div>
            </GlassCard>
          </div>

          {/* KPI Cards with visual gauges */}
          <div className="grid grid-cols-4 gap-4 mb-6 stagger-animation">
            {kpiLive.map((card) => {
              const Icon = card.icon;
              const circumference = 2 * Math.PI * 18; // r=18
              const strokeDash = (card.pct / 100) * circumference;
              return (
                <GlassCard key={card.label} className="p-4 glass-hover card-shine">
                  <div className="flex items-start justify-between mb-3">
                    {/* Mini ring gauge */}
                    <div className="relative w-12 h-12 flex-shrink-0">
                      <svg className="w-12 h-12 -rotate-90" viewBox="0 0 40 40">
                        <circle cx="20" cy="20" r="18" fill="none" stroke="rgba(42,53,85,0.5)" strokeWidth="3" />
                        <circle
                          cx="20" cy="20" r="18" fill="none"
                          stroke={card.color} strokeWidth="3" strokeLinecap="round"
                          strokeDasharray={`${strokeDash} ${circumference}`}
                          style={{ transition: 'stroke-dasharray 0.6s ease' }}
                        />
                      </svg>
                      <div className="absolute inset-0 flex items-center justify-center">
                        <Icon className="w-4 h-4" style={{ color: card.color }} />
                      </div>
                    </div>
                    <span className="text-[10px] font-bold" style={{ color: card.color }}>{card.pct}%</span>
                  </div>
                  <p className="text-[#A8B4D0] text-sm mb-1">{card.label}</p>
                  <p className="text-[#F0F4FF] text-2xl font-bold number-animate">{card.value}</p>
                  {/* Mini progress bar */}
                  <div className="h-1 mt-2 rounded-full overflow-hidden" style={{ background: 'rgba(42,53,85,0.4)' }}>
                    <div
                      className="h-full rounded-full transition-all duration-500"
                      style={{ width: `${card.pct}%`, background: card.color }}
                    />
                  </div>
                </GlassCard>
              );
            })}
          </div>

          {/* Settings & Log Row */}
          <div className="grid grid-cols-2 gap-4 mb-6">
            {/* Current Scan Settings */}
            <div className="animate-slideInLeft" style={{ animationDelay: '0.3s' }}>
              <GlassCard className="p-5">
                <h2 className="text-lg font-bold text-[#F0F4FF] mb-4">Current Scan Settings</h2>
                <div className="space-y-0">
                  {liveScanSettings.map((item, idx) => (
                    <div
                      key={item.setting}
                      className={`flex items-center justify-between py-3 ${
                        idx < liveScanSettings.length - 1 ? 'border-b border-[rgba(42,53,85,0.5)]' : ''
                      }`}
                    >
                      <div>
                        <p className="text-[#F0F4FF] text-sm font-medium">{item.setting}</p>
                        <p className="text-[#A8B4D0] text-xs mt-0.5">{item.value}</p>
                      </div>
                      {item.toggle ? (
                        <Toggle enabled={perceptualHashEnabled} onToggle={() => setPerceptualHashEnabled(!perceptualHashEnabled)} small />
                      ) : (
                        <StatusBadge variant={item.badgeVariant}>{item.badge}</StatusBadge>
                      )}
                    </div>
                  ))}
                </div>
              </GlassCard>
            </div>

            {/* Scan Activity Log */}
            <div className="animate-slideInRight" style={{ animationDelay: '0.4s' }}>
              <GlassCard className="p-5">
                <h2 className="text-lg font-bold text-[#F0F4FF] mb-4">Scan Activity Log</h2>
                <div className="space-y-0">
                  {liveLogEntries.map((entry, idx) => (
                    <div
                      key={`${entry.time}-${idx}`}
                      className={`flex items-center justify-between py-3 ${
                        idx < liveLogEntries.length - 1 ? 'border-b border-[rgba(42,53,85,0.5)]' : ''
                      }`}
                    >
                      <div className="flex items-center gap-3">
                        <span className="text-[#7B61FF] text-xs font-mono">{entry.time}</span>
                        <div>
                          <p className="text-[#F0F4FF] text-sm">{entry.description}</p>
                          <p className="text-[#A8B4D0] text-xs mt-0.5">{entry.files} files</p>
                        </div>
                      </div>
                      <div className="flex items-center gap-2">
                        <div
                          className={`w-2 h-2 rounded-full ${
                            entry.status === 'active'
                              ? 'bg-[#00E5A0] animate-pulse shadow-[0_0_8px_rgba(0,229,160,0.6)]'
                              : 'bg-[#00E5A0]'
                          }`}
                        />
                      </div>
                    </div>
                  ))}
                </div>
              </GlassCard>
            </div>
          </div>

          {/* File Type Distribution */}
          <div className="animate-fadeIn mb-6" style={{ animationDelay: '0.6s' }}>
            <GlassCard className="p-5">
              <h2 className="text-lg font-bold text-[#F0F4FF] mb-4">File Type Distribution</h2>

              {/* Stacked Bar */}
              <div className="flex gap-1 h-12 rounded-lg overflow-hidden mb-4">
                {liveFileTypeSegments.map((seg) => (
                  <div
                    key={seg.label}
                    className="flex items-center justify-center text-xs font-semibold transition-all duration-300 hover:grow hover:flex-[2]"
                    style={{
                      flex: seg.percent,
                      backgroundColor: seg.color,
                      color: seg.textDark ? '#1a1a2e' : '#FFFFFF',
                    }}
                  >
                    {seg.percent}%
                  </div>
                ))}
              </div>

              {/* Legend */}
              <div className="flex items-center gap-6">
                {liveFileTypeSegments.map((seg) => (
                  <div key={seg.label} className="flex items-center gap-2">
                    <div className="w-3 h-3 rounded-full" style={{ backgroundColor: seg.color }} />
                    <span className="text-[#A8B4D0] text-sm">
                      {seg.label} ({seg.percent}%)
                    </span>
                  </div>
                ))}
              </div>
            </GlassCard>
          </div>

          {/* ─── Scan Configuration (indexingConfig) ─── */}
          <div className="animate-fadeIn" style={{ animationDelay: '0.8s' }}>
            <GlassCard className="p-5">
              <div className="flex items-center gap-3 mb-4">
                <div
                  className="w-9 h-9 rounded-lg flex items-center justify-center"
                  style={{ background: 'rgba(99, 102, 241, 0.15)' }}
                >
                  <Sliders className="w-5 h-5" style={{ color: 'var(--accent-cyan, #00D4FF)' }} />
                </div>
                <div>
                  <h2 className="text-lg font-bold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                    Indexing Configuration
                  </h2>
                  <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                    Advanced scan parameters from indexing engine
                  </p>
                </div>
              </div>

              {indexingConfig ? (
                <div className="grid grid-cols-2 gap-4">
                  {/* Max I/O */}
                  <div
                    className="flex items-center gap-3 p-3 rounded-xl"
                    style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.5))' }}
                  >
                    <div
                      className="w-10 h-10 rounded-lg flex items-center justify-center flex-shrink-0"
                      style={{ background: 'rgba(0, 212, 255, 0.12)' }}
                    >
                      <HardDrive className="w-5 h-5" style={{ color: 'var(--accent-cyan, #00D4FF)' }} />
                    </div>
                    <div className="min-w-0">
                      <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>Max I/O</p>
                      <p className="text-sm font-semibold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                        {indexingConfig.maxIoBytesPerSec
                          ? formatBytes(indexingConfig.maxIoBytesPerSec) + '/s'
                          : indexingConfig.maxIo ?? 'Unlimited'}
                      </p>
                    </div>
                  </div>

                  {/* Schedule */}
                  <div
                    className="flex items-center gap-3 p-3 rounded-xl"
                    style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.5))' }}
                  >
                    <div
                      className="w-10 h-10 rounded-lg flex items-center justify-center flex-shrink-0"
                      style={{ background: 'rgba(0, 229, 160, 0.12)' }}
                    >
                      <Clock className="w-5 h-5" style={{ color: '#00E5A0' }} />
                    </div>
                    <div className="min-w-0">
                      <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>Schedule</p>
                      <p className="text-sm font-semibold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                        {indexingConfig.schedule || indexingConfig.scheduleCron || 'On-Demand'}
                      </p>
                    </div>
                  </div>

                  {/* Pause on Battery */}
                  <div
                    className="flex items-center gap-3 p-3 rounded-xl"
                    style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.5))' }}
                  >
                    <div
                      className="w-10 h-10 rounded-lg flex items-center justify-center flex-shrink-0"
                      style={{ background: 'rgba(255, 217, 61, 0.12)' }}
                    >
                      <BatteryCharging className="w-5 h-5" style={{ color: '#FFD93D' }} />
                    </div>
                    <div className="min-w-0">
                      <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>Pause on Battery</p>
                      <p className="text-sm font-semibold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                        {indexingConfig.pauseOnBattery != null
                          ? (indexingConfig.pauseOnBattery ? 'Enabled' : 'Disabled')
                          : 'N/A'}
                      </p>
                    </div>
                    {indexingConfig.pauseOnBattery != null && (
                      <StatusBadge variant={indexingConfig.pauseOnBattery ? 'success' : 'warning'} className="ml-auto">
                        {indexingConfig.pauseOnBattery ? 'On' : 'Off'}
                      </StatusBadge>
                    )}
                  </div>

                  {/* Throttle / Performance */}
                  <div
                    className="flex items-center gap-3 p-3 rounded-xl"
                    style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.5))' }}
                  >
                    <div
                      className="w-10 h-10 rounded-lg flex items-center justify-center flex-shrink-0"
                      style={{ background: 'rgba(234, 77, 155, 0.12)' }}
                    >
                      <Zap className="w-5 h-5" style={{ color: '#EA4D9B' }} />
                    </div>
                    <div className="min-w-0">
                      <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>Parallel Workers</p>
                      <p className="text-sm font-semibold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                        {indexingConfig.parallelWorkers ?? indexingConfig.threads ?? 'Auto'}
                      </p>
                    </div>
                  </div>
                </div>
              ) : (
                <div className="flex flex-col items-center justify-center py-8 gap-2">
                  <Sliders className="w-8 h-8" style={{ color: 'var(--text-muted, #6B7A99)' }} />
                  <p className="text-sm" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                    Loading indexing configuration...
                  </p>
                </div>
              )}
            </GlassCard>
          </div>
        </>
      )}

      {/* ━━━ TAB: Near Duplicates ━━━ */}
      {activeTab === 'near-dupes' && (
        <div className="animate-fadeIn">
          <GlassCard className="p-5">
            <div className="flex items-center justify-between mb-5">
              <div className="flex items-center gap-3">
                <div
                  className="w-9 h-9 rounded-lg flex items-center justify-center"
                  style={{ background: 'rgba(0, 229, 160, 0.15)' }}
                >
                  <Layers className="w-5 h-5" style={{ color: '#00E5A0' }} />
                </div>
                <div>
                  <h2 className="text-lg font-bold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                    Near-Duplicate Browser
                  </h2>
                  <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                    Files that are similar but not identical
                  </p>
                </div>
              </div>
              {nearDupes && nearDupes.length > 0 && (
                <StatusBadge variant="info">
                  {nearDupes.length} group{nearDupes.length !== 1 ? 's' : ''}
                </StatusBadge>
              )}
            </div>

            {/* Loading */}
            {nearDupesLoading && (
              <div className="flex flex-col items-center justify-center py-12 gap-3">
                <div
                  className="w-10 h-10 border-2 rounded-full animate-spin"
                  style={{
                    borderColor: 'var(--border-subtle, rgba(42,53,85,0.5))',
                    borderTopColor: 'var(--accent-cyan, #00D4FF)',
                  }}
                />
                <p className="text-sm" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                  Analyzing near-duplicate groups...
                </p>
              </div>
            )}

            {/* Error */}
            {nearDupesError && (
              <div
                className="flex items-center gap-3 p-4 rounded-xl mb-4"
                style={{ background: 'rgba(244, 63, 94, 0.08)', border: '1px solid rgba(244, 63, 94, 0.2)' }}
              >
                <AlertCircle className="w-5 h-5 flex-shrink-0" style={{ color: '#F43F5E' }} />
                <p className="text-sm" style={{ color: '#F43F5E' }}>{nearDupesError}</p>
                <Button
                  variant="secondary"
                  size="sm"
                  className="ml-auto"
                  onClick={() => { setNearDupes(null); loadNearDupes(); }}
                >
                  Retry
                </Button>
              </div>
            )}

            {/* Empty state */}
            {!nearDupesLoading && !nearDupesError && nearDupes && nearDupes.length === 0 && (
              <div className="flex flex-col items-center justify-center py-16 gap-3">
                <Layers className="w-12 h-12" style={{ color: 'var(--text-muted, #6B7A99)', opacity: 0.5 }} />
                <p className="text-base font-medium" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                  No near-duplicate groups found
                </p>
                <p className="text-sm text-center max-w-md" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                  Run a scan with perceptual hashing enabled to detect files that look alike or share similar content,
                  such as resized images or re-encoded videos.
                </p>
              </div>
            )}

            {/* Group cards */}
            {!nearDupesLoading && nearDupes && nearDupes.length > 0 && (
              <div className="space-y-3">
                {nearDupes.map((group, gIdx) => {
                  const groupId = group.groupId ?? group.id ?? gIdx;
                  const members = group.members ?? group.files ?? [];
                  // Similarity is per-member from the API (0.0–1.0 fraction); compute max across members
                  const rawSim = group.similarity ?? group.similarityPercent ?? group.score
                    ?? (members.length > 0 ? Math.max(...members.map(m => m.similarity ?? m.score ?? 0)) : 0);
                  // Normalize: if value is <= 1.0 it's a fraction, convert to 0–100 percentage
                  const similarity = rawSim > 0 && rawSim <= 1 ? rawSim * 100 : rawSim;
                  const isExpanded = expandedGroup === groupId;

                  return (
                    <div
                      key={groupId}
                      className="rounded-xl transition-all duration-300"
                      style={{
                        background: 'var(--bg-inset, rgba(15, 20, 35, 0.5))',
                        border: `1px solid ${isExpanded ? 'rgba(0, 229, 160, 0.3)' : 'var(--border-subtle, rgba(42,53,85,0.4))'}`,
                      }}
                    >
                      {/* Group Header */}
                      <button
                        className="w-full flex items-center gap-3 p-4 text-left transition-colors duration-200 hover:bg-[rgba(255,255,255,0.02)] rounded-xl"
                        onClick={() => setExpandedGroup(isExpanded ? null : groupId)}
                      >
                        {isExpanded
                          ? <ChevronDown className="w-4 h-4 flex-shrink-0" style={{ color: 'var(--accent-cyan, #00D4FF)' }} />
                          : <ChevronRight className="w-4 h-4 flex-shrink-0" style={{ color: 'var(--text-muted, #6B7A99)' }} />
                        }

                        {/* Similarity gauge */}
                        <div className="flex items-center gap-2 flex-shrink-0">
                          <div
                            className="w-12 h-12 rounded-full flex items-center justify-center font-bold text-sm"
                            style={{
                              background: `conic-gradient(#00E5A0 ${similarity * 3.6}deg, rgba(42,53,85,0.4) 0deg)`,
                              color: 'var(--text-primary, #F0F4FF)',
                            }}
                          >
                            <div
                              className="w-9 h-9 rounded-full flex items-center justify-center"
                              style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.9))' }}
                            >
                              {Math.round(similarity)}%
                            </div>
                          </div>
                        </div>

                        <div className="min-w-0 flex-1">
                          <p className="text-sm font-semibold truncate" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                            Group #{groupId} &mdash; {members.length} file{members.length !== 1 ? 's' : ''}
                          </p>
                          <p className="text-xs truncate" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                            {members.slice(0, 3).map((m) => getFileName(m.path ?? m.filePath ?? m.name)).join(', ')}
                            {members.length > 3 ? ` +${members.length - 3} more` : ''}
                          </p>
                        </div>

                        <StatusBadge variant={similarity >= 90 ? 'critical' : similarity >= 70 ? 'warning' : 'info'}>
                          {similarity >= 90 ? 'Very Similar' : similarity >= 70 ? 'Similar' : 'Partial'}
                        </StatusBadge>
                      </button>

                      {/* Expanded Member List */}
                      {isExpanded && (
                        <div
                          className="px-4 pb-4 pt-1 space-y-2"
                          style={{ borderTop: '1px solid var(--border-subtle, rgba(42,53,85,0.3))' }}
                        >
                          {members.map((member, mIdx) => {
                            const filePath = member.path ?? member.filePath ?? member.name ?? '';
                            const fileName = getFileName(filePath);
                            const MemberFileIcon = getFileIcon(fileName);
                            const rawMemberSim = member.similarity ?? member.score ?? 0;
                            const memberSim = rawMemberSim > 0 && rawMemberSim <= 1 ? rawMemberSim * 100 : rawMemberSim;
                            const size = member.size ?? member.fileSize ?? 0;

                            return (
                              <div
                                key={mIdx}
                                className="flex items-center gap-3 p-3 rounded-lg transition-colors duration-200 hover:bg-[rgba(255,255,255,0.03)]"
                                style={{ background: 'rgba(0,0,0,0.15)' }}
                              >
                                <MemberFileIcon className="w-5 h-5 flex-shrink-0" style={{ color: 'var(--accent-cyan, #00D4FF)' }} />
                                <div className="min-w-0 flex-1">
                                  <p className="text-sm font-medium truncate" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                                    {fileName}
                                  </p>
                                  <p className="text-xs truncate" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                                    {filePath}
                                  </p>
                                </div>
                                {memberSim > 0 && (
                                  <span className="text-xs font-mono flex-shrink-0 px-2 py-0.5 rounded" style={{ color: '#00E5A0', background: 'rgba(0,229,160,0.1)' }}>
                                    {Math.round(memberSim)}%
                                  </span>
                                )}
                                <span className="text-xs font-mono flex-shrink-0" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                                  {size ? formatBytes(size) : ''}
                                </span>
                              </div>
                            );
                          })}
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </GlassCard>
        </div>
      )}

      {/* ━━━ TAB: Containment Duplicates ━━━ */}
      {activeTab === 'containment' && (
        <div className="animate-fadeIn">
          <GlassCard className="p-5">
            <div className="flex items-center justify-between mb-5">
              <div className="flex items-center gap-3">
                <div
                  className="w-9 h-9 rounded-lg flex items-center justify-center"
                  style={{ background: 'rgba(234, 77, 155, 0.15)' }}
                >
                  <Copy className="w-5 h-5" style={{ color: '#EA4D9B' }} />
                </div>
                <div>
                  <h2 className="text-lg font-bold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                    Containment Duplicates
                  </h2>
                  <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                    Files whose content is a subset of another file
                  </p>
                </div>
              </div>
              {containmentDupes && containmentDupes.length > 0 && (
                <StatusBadge variant="warning">
                  {containmentDupes.length} match{containmentDupes.length !== 1 ? 'es' : ''}
                </StatusBadge>
              )}
            </div>

            {/* Loading */}
            {containmentLoading && (
              <div className="flex flex-col items-center justify-center py-12 gap-3">
                <div
                  className="w-10 h-10 border-2 rounded-full animate-spin"
                  style={{
                    borderColor: 'var(--border-subtle, rgba(42,53,85,0.5))',
                    borderTopColor: '#EA4D9B',
                  }}
                />
                <p className="text-sm" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                  Scanning for containment relationships...
                </p>
              </div>
            )}

            {/* Error */}
            {containmentError && (
              <div
                className="flex items-center gap-3 p-4 rounded-xl mb-4"
                style={{ background: 'rgba(244, 63, 94, 0.08)', border: '1px solid rgba(244, 63, 94, 0.2)' }}
              >
                <AlertCircle className="w-5 h-5 flex-shrink-0" style={{ color: '#F43F5E' }} />
                <p className="text-sm" style={{ color: '#F43F5E' }}>{containmentError}</p>
                <Button
                  variant="secondary"
                  size="sm"
                  className="ml-auto"
                  onClick={() => { setContainmentDupes(null); loadContainment(); }}
                >
                  Retry
                </Button>
              </div>
            )}

            {/* Empty state */}
            {!containmentLoading && !containmentError && containmentDupes && containmentDupes.length === 0 && (
              <div className="flex flex-col items-center justify-center py-16 gap-3">
                <Copy className="w-12 h-12" style={{ color: 'var(--text-muted, #6B7A99)', opacity: 0.5 }} />
                <p className="text-base font-medium" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                  No containment duplicates found
                </p>
                <p className="text-sm text-center max-w-md" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                  Containment duplicates are files whose entire content exists inside a larger file. Run a deep scan to
                  identify these relationships across your file system.
                </p>
              </div>
            )}

            {/* Table */}
            {!containmentLoading && containmentDupes && containmentDupes.length > 0 && (
              <div className="overflow-x-auto rounded-xl" style={{ border: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}>
                <table className="w-full text-left">
                  <thead>
                    <tr style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.6))' }}>
                      <th
                        className="px-4 py-3 text-xs font-semibold uppercase tracking-wider"
                        style={{ color: 'var(--text-muted, #6B7A99)', borderBottom: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}
                      >
                        File
                      </th>
                      <th
                        className="px-4 py-3 text-xs font-semibold uppercase tracking-wider"
                        style={{ color: 'var(--text-muted, #6B7A99)', borderBottom: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}
                      >
                        Contained In
                      </th>
                      <th
                        className="px-4 py-3 text-xs font-semibold uppercase tracking-wider text-right"
                        style={{ color: 'var(--text-muted, #6B7A99)', borderBottom: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}
                      >
                        Matched Blocks
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {containmentDupes.map((item, idx) => {
                      // API returns: fileA (subset), fileB (superset), matchBlocks
                      const childPath = item.fileA ?? item.childPath ?? item.file ?? '';
                      const parentPath = item.fileB ?? item.parentPath ?? item.containedIn ?? '';
                      const childName = getFileName(childPath);
                      const parentName = getFileName(parentPath);
                      const ChildIcon = getFileIcon(childName);
                      const blocks = item.matchBlocks ?? item.matchedBlocks ?? 0;

                      return (
                        <tr
                          key={idx}
                          className="transition-colors duration-200 hover:bg-[rgba(255,255,255,0.02)]"
                          style={{ borderBottom: idx < containmentDupes.length - 1 ? '1px solid var(--border-subtle, rgba(42,53,85,0.3))' : 'none' }}
                        >
                          <td className="px-4 py-3">
                            <div className="flex items-center gap-2 min-w-0">
                              <ChildIcon className="w-4 h-4 flex-shrink-0" style={{ color: 'var(--accent-cyan, #00D4FF)' }} />
                              <div className="min-w-0">
                                <p className="text-sm font-medium truncate" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                                  {childName}
                                </p>
                                <p className="text-xs truncate max-w-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                                  {childPath}
                                </p>
                              </div>
                            </div>
                          </td>
                          <td className="px-4 py-3">
                            <div className="min-w-0">
                              <p className="text-sm font-medium truncate" style={{ color: '#EA4D9B' }}>
                                {parentName}
                              </p>
                              <p className="text-xs truncate max-w-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                                {parentPath}
                              </p>
                            </div>
                          </td>
                          <td className="px-4 py-3 text-right">
                            <span className="text-sm font-mono" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                              {blocks > 0 ? `${blocks} blocks` : '--'}
                            </span>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}
          </GlassCard>
        </div>
      )}

      {/* ━━━ TAB: Archive Inspector ━━━ */}
      {activeTab === 'archives' && (
        <div className="animate-fadeIn space-y-6">
          <GlassCard className="p-5">
            <div className="flex items-center gap-3 mb-5">
              <div
                className="w-9 h-9 rounded-lg flex items-center justify-center"
                style={{ background: 'rgba(255, 217, 61, 0.15)' }}
              >
                <Archive className="w-5 h-5" style={{ color: '#FFD93D' }} />
              </div>
              <div>
                <h2 className="text-lg font-bold" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                  Archive Inspector
                </h2>
                <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                  Browse the contents of ZIP, RAR, 7z, and other archive files
                </p>
              </div>
            </div>

            {/* Input */}
            <div className="flex gap-3 mb-5">
              <div className="flex-1 relative">
                <Search
                  className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2"
                  style={{ color: 'var(--text-muted, #6B7A99)' }}
                />
                <input
                  type="text"
                  value={archivePath}
                  onChange={(e) => setArchivePath(e.target.value)}
                  onKeyDown={(e) => e.key === 'Enter' && handleInspectArchive()}
                  placeholder="Enter full path to archive file (e.g. C:\Downloads\backup.zip)"
                  className="w-full pl-10 pr-4 py-2.5 rounded-xl text-sm outline-none transition-all duration-300 focus:ring-2"
                  style={{
                    background: 'var(--bg-inset, rgba(15, 20, 35, 0.6))',
                    border: '1px solid var(--border-subtle, rgba(42,53,85,0.5))',
                    color: 'var(--text-primary, #F0F4FF)',
                    focusRingColor: 'var(--accent-cyan, #00D4FF)',
                  }}
                />
              </div>
              <Button
                variant="primary"
                size="md"
                onClick={handleInspectArchive}
                disabled={archiveLoading || !archivePath.trim()}
              >
                {archiveLoading ? (
                  <div
                    className="w-4 h-4 border-2 rounded-full animate-spin"
                    style={{ borderColor: 'rgba(255,255,255,0.3)', borderTopColor: '#fff' }}
                  />
                ) : (
                  <Search className="w-4 h-4" />
                )}
                Inspect
              </Button>
            </div>

            {/* Error */}
            {archiveError && (
              <div
                className="flex items-center gap-3 p-4 rounded-xl mb-4"
                style={{ background: 'rgba(244, 63, 94, 0.08)', border: '1px solid rgba(244, 63, 94, 0.2)' }}
              >
                <AlertCircle className="w-5 h-5 flex-shrink-0" style={{ color: '#F43F5E' }} />
                <p className="text-sm" style={{ color: '#F43F5E' }}>{archiveError}</p>
              </div>
            )}

            {/* Empty / Initial state */}
            {!archiveLoading && !archiveError && !archiveResult && (
              <div className="flex flex-col items-center justify-center py-16 gap-3">
                <Archive className="w-12 h-12" style={{ color: 'var(--text-muted, #6B7A99)', opacity: 0.5 }} />
                <p className="text-base font-medium" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                  Enter an archive path above to inspect its contents
                </p>
                <p className="text-sm text-center max-w-md" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                  Supported formats include ZIP, RAR, 7z, TAR, GZ, BZ2, and more. The inspector will list every
                  file inside the archive along with its size and compressed ratio.
                </p>
              </div>
            )}

            {/* Results */}
            {archiveResult && (
              <div>
                {/* Archive summary */}
                <div
                  className="flex items-center gap-4 p-4 rounded-xl mb-4"
                  style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.5))', border: '1px solid var(--border-subtle, rgba(42,53,85,0.3))' }}
                >
                  <Package className="w-8 h-8 flex-shrink-0" style={{ color: '#FFD93D' }} />
                  <div className="min-w-0 flex-1">
                    <p className="text-sm font-semibold truncate" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                      {getFileName(archiveResult.archivePath ?? archivePath)}
                    </p>
                    <p className="text-xs" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                      {archiveResult.archivePath ?? archivePath}
                    </p>
                  </div>
                  <div className="flex items-center gap-3 flex-shrink-0">
                    {archiveResult.totalSize != null && (
                      <StatusBadge variant="info">
                        {formatBytes(archiveResult.totalSize)}
                      </StatusBadge>
                    )}
                    <StatusBadge variant="purple">
                      {(archiveResult.entries ?? archiveResult.files ?? []).length} file{(archiveResult.entries ?? archiveResult.files ?? []).length !== 1 ? 's' : ''}
                    </StatusBadge>
                  </div>
                </div>

                {/* File list */}
                {(archiveResult.entries ?? archiveResult.files ?? []).length > 0 ? (
                  <div className="overflow-x-auto rounded-xl" style={{ border: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}>
                    <table className="w-full text-left">
                      <thead>
                        <tr style={{ background: 'var(--bg-inset, rgba(15, 20, 35, 0.6))' }}>
                          <th
                            className="px-4 py-3 text-xs font-semibold uppercase tracking-wider"
                            style={{ color: 'var(--text-muted, #6B7A99)', borderBottom: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}
                          >
                            Entry
                          </th>
                          <th
                            className="px-4 py-3 text-xs font-semibold uppercase tracking-wider text-right"
                            style={{ color: 'var(--text-muted, #6B7A99)', borderBottom: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}
                          >
                            Size
                          </th>
                          <th
                            className="px-4 py-3 text-xs font-semibold uppercase tracking-wider text-right"
                            style={{ color: 'var(--text-muted, #6B7A99)', borderBottom: '1px solid var(--border-subtle, rgba(42,53,85,0.4))' }}
                          >
                            Compressed
                          </th>
                        </tr>
                      </thead>
                      <tbody>
                        {(archiveResult.entries ?? archiveResult.files ?? []).map((entry, idx, arr) => {
                          const entryName = entry.name ?? entry.path ?? entry.fileName ?? '';
                          const EntryIcon = getFileIcon(entryName);
                          const size = entry.size ?? entry.originalSize ?? 0;
                          const compressed = entry.compressedSize ?? entry.packedSize ?? null;

                          return (
                            <tr
                              key={idx}
                              className="transition-colors duration-200 hover:bg-[rgba(255,255,255,0.02)]"
                              style={{ borderBottom: idx < arr.length - 1 ? '1px solid var(--border-subtle, rgba(42,53,85,0.3))' : 'none' }}
                            >
                              <td className="px-4 py-3">
                                <div className="flex items-center gap-2 min-w-0">
                                  <EntryIcon className="w-4 h-4 flex-shrink-0" style={{ color: '#FFD93D' }} />
                                  <p className="text-sm truncate" style={{ color: 'var(--text-primary, #F0F4FF)' }}>
                                    {entryName}
                                  </p>
                                </div>
                              </td>
                              <td className="px-4 py-3 text-right">
                                <span className="text-sm font-mono" style={{ color: 'var(--text-secondary, #A8B4D0)' }}>
                                  {size ? formatBytes(size) : '--'}
                                </span>
                              </td>
                              <td className="px-4 py-3 text-right">
                                <span className="text-sm font-mono" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                                  {compressed != null ? formatBytes(compressed) : '--'}
                                </span>
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                ) : (
                  <div className="flex flex-col items-center justify-center py-8 gap-2">
                    <Archive className="w-8 h-8" style={{ color: 'var(--text-muted, #6B7A99)' }} />
                    <p className="text-sm" style={{ color: 'var(--text-muted, #6B7A99)' }}>
                      This archive appears to be empty
                    </p>
                  </div>
                )}
              </div>
            )}
          </GlassCard>
        </div>
      )}
    </div>
  );
}
