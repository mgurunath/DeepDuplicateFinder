import { useState, useEffect, useMemo } from 'react';
import { Cpu, Settings, Pause, Play, FileText, Activity, FolderOpen } from 'lucide-react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import Button from '../components/Button';
import Toggle from '../components/Toggle';
import { useData } from '../DataContext';
import { formatNumber } from '../api';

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

export default function ScanEngine() {
  const { progress, stats, scanHistory, fileTypes, startScan, stopScan, settings } = useData();

  const isScanning = progress?.isRunning ?? false;

  const [cycleProgress, setCycleProgress] = useState(0);
  const [perceptualHashEnabled, setPerceptualHashEnabled] = useState(true);

  useEffect(() => {
    if (!isScanning) return;
    const interval = setInterval(() => {
      setCycleProgress((prev) => (prev >= 100 ? 0 : prev + 1));
    }, 80);
    return () => clearInterval(interval);
  }, [isScanning]);

  // --- Live KPI values ---
  const kpiLive = [
    { label: 'Files Processed', value: formatNumber(progress?.filesScanned || stats?.totalFiles || 0), icon: FileText, color: '#00D4FF' },
    { label: 'Deduplication Progress', value: `${progress?.percentComplete ?? cycleProgress}%`, icon: Activity, color: '#00E5A0' },
    { label: 'Folders Indexed', value: formatNumber(progress?.directoriesVisited || stats?.totalDirectories || 0), icon: FolderOpen, color: '#7B61FF' },
    { label: 'CPU Impact', value: `${progress?.cpuPercent || 0}%`, icon: Cpu, color: '#FFD93D' },
  ];

  // --- Live Activity Log ---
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

  // --- Live File Type Distribution ---
  const liveFileTypeSegments = useMemo(() => {
    if (fileTypes && fileTypes.length > 0) {
      const categories = { Photos: 0, Videos: 0, Documents: 0, Archives: 0 };
      const imageExts = ['jpg', 'jpeg', 'png', 'gif', 'bmp', 'webp', 'svg', 'tiff', 'ico', 'heic', 'raw'];
      const videoExts = ['mp4', 'mkv', 'avi', 'mov', 'wmv', 'flv', 'webm', 'mpeg', 'mpg', 'm4v'];
      const docExts = ['pdf', 'doc', 'docx', 'xls', 'xlsx', 'ppt', 'pptx', 'txt', 'csv', 'rtf', 'odt', 'md'];
      const archiveExts = ['zip', 'rar', '7z', 'tar', 'gz', 'bz2', 'xz', 'iso', 'cab'];

      let total = 0;
      fileTypes.forEach((ft) => {
        const ext = (ft.extension || ft.ext || '').replace(/^\./, '').toLowerCase();
        const count = ft.count || ft.fileCount || 0;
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

  // --- Live Scan Settings ---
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

  // --- Live progress bar percentage ---
  const progressBarPercent = progress?.filesScanned && progress?.totalExpected
    ? Math.min(Math.round((progress.filesScanned / progress.totalExpected) * 100), 100)
    : cycleProgress;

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

      {/* Live Scan Visualization */}
      <div className="animate-scaleIn mb-6">
        <GlassCard className="p-6">
          <div className="flex items-center justify-between mb-4">
            <div>
              <h2 className="text-lg font-bold text-[#F0F4FF]">Live Scan Visualization</h2>
              <p className="text-[#A8B4D0] text-sm">Color-coded file type processing</p>
            </div>
            <StatusBadge variant="success">
              <span className="flex items-center gap-1.5">
                <span className="w-2 h-2 bg-[#00E5A0] rounded-full animate-pulse" />
                SCANNING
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
          <div className="h-3 bg-[#141B2D] rounded-full overflow-hidden mb-2">
            <div
              className="h-full bg-gradient-to-r from-[#00E5A0] via-[#00D4FF] to-[#7B61FF] rounded-full transition-all duration-200 relative animate-gradient"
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
          </div>
          <div className="flex items-center justify-between">
            <span className="text-[#A8B4D0] text-sm">Overall Progress</span>
            <span className="text-[#F0F4FF] text-sm font-semibold">{progressBarPercent}%</span>
          </div>
        </GlassCard>
      </div>

      {/* KPI Cards */}
      <div className="grid grid-cols-4 gap-4 mb-6 stagger-animation">
        {kpiLive.map((card) => {
          const Icon = card.icon;
          return (
            <GlassCard key={card.label} className="p-4 glass-hover card-shine">
              <div className="flex items-start justify-between mb-3">
                <div
                  className="w-12 h-12 rounded-xl flex items-center justify-center"
                  style={{ backgroundColor: `${card.color}20` }}
                >
                  <Icon className="w-6 h-6" style={{ color: card.color }} />
                </div>
              </div>
              <p className="text-[#A8B4D0] text-sm mb-1">{card.label}</p>
              <p className="text-[#F0F4FF] text-2xl font-bold number-animate">{card.value}</p>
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
      <div className="animate-fadeIn" style={{ animationDelay: '0.6s' }}>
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
    </div>
  );
}
