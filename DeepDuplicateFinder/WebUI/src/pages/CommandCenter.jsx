import { useState } from 'react';
import {
  Sparkles, HardDrive, FileText, Activity, Play, Pause,
  AlertTriangle, Info, Bell, FolderOpen, Clock, Cpu,
  ChevronRight, Eye, Loader2, CheckCircle2, Timer, XCircle,
} from 'lucide-react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import ParallaxSection from '../components/ParallaxSection';
import { useData } from '../DataContext';
import { formatBytes, formatNumber, timeAgo, startScan, stopScan } from '../api';

/* ── Scheduler state display config ────────────────────────────────── */
const schedulerStateConfig = {
  Idle:              { label: 'Idle',               color: '#5E6B8A', bg: 'rgba(94,107,138,0.12)',  icon: Timer },
  Running:           { label: 'Running',            color: '#00E5A0', bg: 'rgba(0,229,160,0.12)',   icon: Play },
  LowImpact:         { label: 'Low Impact',         color: '#00D4FF', bg: 'rgba(0,212,255,0.12)',   icon: Activity },
  CourtesyPaused:    { label: 'Courtesy Paused',    color: '#F59E0B', bg: 'rgba(245,158,11,0.12)',  icon: Pause },
  BatteryProtected:  { label: 'Battery Protected',  color: '#F59E0B', bg: 'rgba(245,158,11,0.12)',  icon: Pause },
  Paused:            { label: 'Paused',             color: '#A8B4D0', bg: 'rgba(168,180,208,0.12)', icon: Pause },
  Deferred:          { label: 'Deferred',           color: '#7B61FF', bg: 'rgba(123,97,255,0.12)',  icon: Timer },
  Monitoring:        { label: 'Monitoring',         color: '#00E5A0', bg: 'rgba(0,229,160,0.12)',   icon: Eye },
  Error:             { label: 'Error',              color: '#F43F5E', bg: 'rgba(244,63,94,0.12)',   icon: XCircle },
};

/* ── Folder status display config ──────────────────────────────────── */
const folderStatusConfig = {
  monitored:  { label: 'Monitored',   color: '#00E5A0', icon: CheckCircle2 },
  cataloging: { label: 'Cataloging',  color: '#00D4FF', icon: Loader2 },
  hashing:    { label: 'Hashing',     color: '#00D4FF', icon: Loader2 },
  pending:    { label: 'Pending',     color: '#5E6B8A', icon: Timer },
  deferred:   { label: 'Deferred',    color: '#F59E0B', icon: Timer },
  excluded:   { label: 'Excluded',    color: '#A8B4D0', icon: XCircle },
  error:      { label: 'Error',       color: '#F43F5E', icon: AlertTriangle },
};

/* ── Alert severity config ─────────────────────────────────────────── */
const severityConfig = {
  critical: { bg: 'rgba(244,63,94,0.15)', text: '#F43F5E', badge: '#F43F5E', badgeText: '#fff' },
  warning:  { bg: 'rgba(245,158,11,0.15)', text: '#F59E0B', badge: '#F59E0B', badgeText: '#020617' },
  info:     { bg: 'rgba(0,212,255,0.15)',   text: '#00D4FF', badge: '#00D4FF', badgeText: '#020617' },
};

export default function CommandCenter() {
  const {
    stats, progress, connected,
    alerts, markAlertRead,
    folderCoverage, coverageSummary,
  } = useData();

  const [scanStarting, setScanStarting] = useState(false);

  const cov = coverageSummary || {};
  const folders = folderCoverage || [];

  // Scheduler state
  const schedState = progress?.schedulerState || 'Idle';
  const schedCfg = schedulerStateConfig[schedState] || schedulerStateConfig.Idle;
  const SchedIcon = schedCfg.icon;
  const isRunning = ['Running', 'LowImpact'].includes(schedState);
  const isPaused = ['Paused', 'CourtesyPaused', 'BatteryProtected', 'Deferred'].includes(schedState);

  // Coverage summary
  const totalFolders = cov.totalFolders || 0;
  const monitoredCount = cov.monitoredCount || 0;
  const inProgressCount = cov.inProgressCount || 0;
  const pendingCount = cov.pendingCount || 0;
  const deferredCount = cov.deferredCount || 0;
  const totalFiles = cov.totalFiles || 0;
  const indexedFiles = cov.indexedFiles || 0;
  const hashedFiles = cov.hashedFiles || 0;

  // Coverage bar segments
  const covMonPct = totalFolders > 0 ? (monitoredCount / totalFolders) * 100 : 0;
  const covProgPct = totalFolders > 0 ? (inProgressCount / totalFolders) * 100 : 0;
  const covPendPct = totalFolders > 0 ? (pendingCount / totalFolders) * 100 : 0;
  const covDefPct = totalFolders > 0 ? (deferredCount / totalFolders) * 100 : 0;

  // Group folders by status
  const monitoredFolders = folders.filter(f => f.status === 'monitored');
  const activeFolders = folders.filter(f => ['cataloging', 'hashing'].includes(f.status));
  const pendingFolders = folders.filter(f => ['pending', 'deferred'].includes(f.status));
  const errorFolders = folders.filter(f => f.status === 'error');

  // Alerts
  const unreadAlerts = (alerts || []).filter(a => !a.isRead);
  const allAlerts = alerts || [];

  // Start/Pause scan
  const handleScanToggle = async () => {
    setScanStarting(true);
    try {
      if (isRunning) {
        await stopScan();
      } else {
        await startScan({});
      }
    } catch { /* silently handle */ }
    setScanStarting(false);
  };

  return (
    <div className="parallax-container p-6 relative overflow-y-auto h-full">
      {/* Ambient orbs */}
      <div className="ambient-orb ambient-orb-1" />
      <div className="ambient-orb ambient-orb-2" />

      {/* ─── 1. Service Status Hero ───────────────────────────────── */}
      <ParallaxSection speed={0.06} delay={0}>
        <GlassCard className="p-4 mb-4" glass="strong">
          <div className="flex items-center justify-between">
            <div className="flex items-center gap-4">
              {/* State badge */}
              <div
                className="w-10 h-10 rounded-xl flex items-center justify-center"
                style={{ background: schedCfg.bg }}
              >
                <SchedIcon className="w-5 h-5" style={{ color: schedCfg.color }} />
              </div>
              <div>
                <div className="flex items-center gap-2">
                  <span className="font-semibold text-sm" style={{ color: 'var(--text-primary)' }}>
                    DeepSearch Service
                  </span>
                  <span
                    className="text-[10px] font-bold px-2 py-0.5 rounded-full"
                    style={{ background: schedCfg.bg, color: schedCfg.color }}
                  >
                    {schedCfg.label}
                  </span>
                  {connected && (
                    <span className="text-[10px] font-bold px-2 py-0.5 rounded-full" style={{ background: 'rgba(0,229,160,0.12)', color: '#00E5A0' }}>
                      Connected
                    </span>
                  )}
                </div>
                <p className="text-xs mt-0.5" style={{ color: 'var(--text-muted)' }}>
                  {isRunning
                    ? `Running in background, monitoring ${monitoredCount} folders`
                    : schedState === 'Monitoring'
                      ? `Monitoring ${monitoredCount} folders for changes`
                      : schedState === 'Idle'
                        ? 'Ready to index'
                        : schedCfg.label
                  }
                  {progress?.cpuPercent > 0 && ` \u2022 CPU: ${progress.cpuPercent}%`}
                </p>
              </div>
            </div>

            {/* Start/Pause button */}
            <button
              onClick={handleScanToggle}
              disabled={scanStarting}
              className="flex items-center gap-2 px-4 py-2 rounded-lg text-xs font-semibold transition-all"
              style={{
                background: isRunning ? 'rgba(168,180,208,0.12)' : 'rgba(0,229,160,0.15)',
                color: isRunning ? 'var(--text-secondary)' : '#00E5A0',
                border: `1px solid ${isRunning ? 'var(--border-subtle)' : 'rgba(0,229,160,0.3)'}`,
              }}
            >
              {scanStarting ? (
                <Loader2 className="w-3.5 h-3.5 animate-spin" />
              ) : isRunning ? (
                <Pause className="w-3.5 h-3.5" />
              ) : (
                <Play className="w-3.5 h-3.5" />
              )}
              {isRunning ? 'Pause' : 'Start Scan'}
            </button>
          </div>
        </GlassCard>
      </ParallaxSection>

      {/* ─── 2. Coverage Summary Bar ──────────────────────────────── */}
      <ParallaxSection speed={0.08} delay={50}>
        <GlassCard className="p-4 mb-4">
          <div className="flex items-center justify-between mb-3">
            <span className="text-[10px] font-bold tracking-widest" style={{ color: 'var(--text-muted)' }}>
              INDEXING COVERAGE
            </span>
            <span className="text-xs font-semibold" style={{ color: 'var(--text-primary)' }}>
              {monitoredCount} of {totalFolders} folders fully indexed
            </span>
          </div>

          {/* Segmented progress bar */}
          <div className="flex h-3 rounded-full overflow-hidden mb-3" style={{ background: 'var(--bg-inset)' }}>
            {covMonPct > 0 && (
              <div style={{ width: `${covMonPct}%`, background: '#00E5A0' }} title={`${monitoredCount} monitored`} />
            )}
            {covProgPct > 0 && (
              <div style={{ width: `${covProgPct}%`, background: '#00D4FF' }} title={`${inProgressCount} in progress`} />
            )}
            {covPendPct > 0 && (
              <div style={{ width: `${covPendPct}%`, background: '#5E6B8A' }} title={`${pendingCount} pending`} />
            )}
            {covDefPct > 0 && (
              <div style={{ width: `${covDefPct}%`, background: '#F59E0B' }} title={`${deferredCount} deferred`} />
            )}
          </div>

          {/* Legend */}
          <div className="flex items-center gap-4 flex-wrap">
            {[
              { label: 'Monitored', count: monitoredCount, color: '#00E5A0' },
              { label: 'In Progress', count: inProgressCount, color: '#00D4FF' },
              { label: 'Pending', count: pendingCount, color: '#5E6B8A' },
              { label: 'Deferred', count: deferredCount, color: '#F59E0B' },
            ].filter(s => s.count > 0).map(s => (
              <div key={s.label} className="flex items-center gap-1.5">
                <div className="w-2 h-2 rounded-full" style={{ background: s.color }} />
                <span className="text-[10px]" style={{ color: 'var(--text-secondary)' }}>{s.label}</span>
                <span className="text-[10px] font-semibold" style={{ color: 'var(--text-primary)' }}>{s.count}</span>
              </div>
            ))}
          </div>
        </GlassCard>
      </ParallaxSection>

      {/* ─── 3. Folder Coverage List ─────────────────────────────── */}
      <ParallaxSection speed={0.1} delay={100}>
        <div className="mb-4">
          <span className="text-[10px] font-bold tracking-widest block mb-3" style={{ color: 'var(--text-muted)' }}>
            FOLDER STATUS
          </span>

          {folders.length === 0 ? (
            <GlassCard className="p-6 text-center">
              <FolderOpen className="w-8 h-8 mx-auto mb-2" style={{ color: 'var(--text-muted)', opacity: 0.4 }} />
              <p className="text-sm font-medium" style={{ color: 'var(--text-secondary)' }}>
                No folders configured
              </p>
              <p className="text-xs mt-1" style={{ color: 'var(--text-muted)' }}>
                Add folders in Settings or wait for auto-discovery to detect your library folders.
              </p>
            </GlassCard>
          ) : (
            <div className="space-y-1.5">
              {/* Active first, then monitored, then pending/deferred, then errors */}
              {[...activeFolders, ...monitoredFolders, ...pendingFolders, ...errorFolders].map((folder) => (
                <FolderRow key={folder.path || folder.id} folder={folder} />
              ))}
            </div>
          )}
        </div>
      </ParallaxSection>

      {/* ─── 4. KPIs ─────────────────────────────────────────────── */}
      <ParallaxSection speed={0.12} delay={150}>
        <div className="grid grid-cols-4 gap-3 mb-4">
          <KpiCard
            label="Files Indexed"
            value={formatNumber(indexedFiles || stats?.totalFiles || 0)}
            icon={FileText}
            color="#00D4FF"
            pct={totalFiles > 0 ? Math.round((indexedFiles / totalFiles) * 100) : 0}
          />
          <KpiCard
            label="Files Hashed"
            value={formatNumber(hashedFiles || 0)}
            icon={HardDrive}
            color="#00E5A0"
            pct={totalFiles > 0 ? Math.round((hashedFiles / totalFiles) * 100) : 0}
          />
          <KpiCard
            label="Duplicates"
            value={formatNumber(stats?.exactDuplicateGroups || 0)}
            icon={AlertTriangle}
            color="#EA4D9B"
            pct={stats?.totalFiles > 0 ? Math.min(100, Math.round((stats.exactDuplicateGroups / stats.totalFiles) * 100)) : 0}
          />
          <KpiCard
            label="Recoverable"
            value={formatBytes(stats?.totalSizeBytes || 0)}
            icon={Sparkles}
            color="#7B61FF"
          />
        </div>
      </ParallaxSection>

      {/* ─── 5. Alert Feed ───────────────────────────────────────── */}
      <ParallaxSection speed={0.14} delay={200}>
        <div className="mb-4">
          <div className="flex items-center gap-2 mb-3">
            <Bell className="w-3.5 h-3.5" style={{ color: 'var(--text-muted)' }} />
            <span className="text-[10px] font-bold tracking-widest" style={{ color: 'var(--text-muted)' }}>
              ALERTS
            </span>
            {unreadAlerts.length > 0 && (
              <span className="text-[9px] font-bold px-1.5 py-0.5 rounded-full" style={{ background: '#F43F5E', color: '#fff' }}>
                {unreadAlerts.length}
              </span>
            )}
          </div>

          {allAlerts.length === 0 ? (
            <GlassCard className="p-5 text-center">
              <Bell className="w-6 h-6 mx-auto mb-2" style={{ color: 'var(--text-muted)', opacity: 0.4 }} />
              <p className="text-xs" style={{ color: 'var(--text-muted)' }}>No alerts. Everything looks good.</p>
            </GlassCard>
          ) : (
            <GlassCard className="p-0 overflow-hidden">
              <div className="max-h-52 overflow-y-auto" style={{ scrollbarWidth: 'thin' }}>
                {allAlerts.slice(0, 10).map((alert) => {
                  const sev = severityConfig[alert.severity] || severityConfig.info;
                  return (
                    <div
                      key={alert.id}
                      className="flex items-start gap-3 px-4 py-2.5 transition-colors"
                      style={{
                        borderBottom: '1px solid var(--border-subtle)',
                        opacity: alert.isRead ? 0.55 : 1,
                      }}
                    >
                      <div
                        className="w-6 h-6 rounded-md flex items-center justify-center flex-shrink-0 mt-0.5"
                        style={{ background: sev.bg }}
                      >
                        {alert.severity === 'critical' ? (
                          <AlertTriangle className="w-3 h-3" style={{ color: sev.text }} />
                        ) : alert.severity === 'warning' ? (
                          <Info className="w-3 h-3" style={{ color: sev.text }} />
                        ) : (
                          <Bell className="w-3 h-3" style={{ color: sev.text }} />
                        )}
                      </div>
                      <div className="flex-1 min-w-0">
                        <span className="text-xs font-medium truncate block" style={{ color: 'var(--text-primary)' }}>
                          {alert.title}
                        </span>
                        <span className="text-[10px]" style={{ color: 'var(--text-muted)' }}>
                          {timeAgo(alert.time || alert.createdAt || alert.timestamp)}
                        </span>
                      </div>
                      {!alert.isRead && (
                        <button
                          onClick={() => markAlertRead(alert.id)}
                          className="text-[10px] font-medium flex-shrink-0"
                          style={{ color: 'var(--accent-cyan)' }}
                        >
                          Read
                        </button>
                      )}
                    </div>
                  );
                })}
              </div>
            </GlassCard>
          )}
        </div>
      </ParallaxSection>

      {/* ─── 6. Quick Actions ────────────────────────────────────── */}
      <ParallaxSection speed={0.16} delay={250}>
        <span className="text-[10px] font-bold tracking-widest block mb-3" style={{ color: 'var(--text-muted)' }}>
          QUICK ACTIONS
        </span>
        <div className="grid grid-cols-3 gap-3">
          <QuickActionCard
            icon={Cpu}
            label="Duplicate Intelligence"
            description="Find and manage exact & near-duplicate files"
            color="#00D4FF"
          />
          <QuickActionCard
            icon={Sparkles}
            label="Smart Cleanup"
            description="AI-powered cleanup recommendations"
            color="#7B61FF"
          />
          <QuickActionCard
            icon={HardDrive}
            label="Storage & Drives"
            description="Visualize storage usage across drives"
            color="#00E5A0"
          />
        </div>
      </ParallaxSection>
    </div>
  );
}

/* ── Folder Row ────────────────────────────────────────────────────── */
function FolderRow({ folder }) {
  const status = folder.status || 'pending';
  const cfg = folderStatusConfig[status] || folderStatusConfig.pending;
  const StatusIcon = cfg.icon;
  const isActive = ['cataloging', 'hashing'].includes(status);
  const folderName = (folder.displayName || folder.path || '').split(/[/\\]/).filter(Boolean).pop() || folder.path;
  const filePct = folder.filesTotal > 0
    ? Math.round((folder.filesIndexed / folder.filesTotal) * 100)
    : 0;

  return (
    <GlassCard className="px-4 py-2.5">
      <div className="flex items-center gap-3">
        {/* Status icon */}
        <div className="flex-shrink-0">
          <StatusIcon
            className={`w-4 h-4 ${isActive ? 'animate-spin' : ''}`}
            style={{ color: cfg.color }}
          />
        </div>

        {/* Folder info */}
        <div className="flex-1 min-w-0">
          <div className="flex items-center gap-2">
            <span className="text-sm font-medium truncate" style={{ color: 'var(--text-primary)' }}>
              {folderName}
            </span>
            <span
              className="text-[9px] font-semibold px-1.5 py-0.5 rounded-full flex-shrink-0"
              style={{ background: `${cfg.color}15`, color: cfg.color, border: `1px solid ${cfg.color}30` }}
            >
              {cfg.label}
            </span>
            {folder.source === 'auto' && (
              <span className="text-[9px] px-1.5 py-0.5 rounded-full" style={{ color: 'var(--text-muted)', background: 'var(--bg-inset)' }}>
                Auto
              </span>
            )}
          </div>

          {/* Progress bar for active folders */}
          {isActive && folder.filesTotal > 0 && (
            <div className="flex items-center gap-2 mt-1.5">
              <div className="flex-1 h-1.5 rounded-full" style={{ background: 'var(--bg-inset)' }}>
                <div
                  className="h-full rounded-full transition-all duration-300"
                  style={{ width: `${filePct}%`, background: cfg.color }}
                />
              </div>
              <span className="text-[10px] font-mono flex-shrink-0" style={{ color: 'var(--text-muted)' }}>
                {filePct}%
              </span>
            </div>
          )}

          {/* Error message */}
          {status === 'error' && folder.lastError && (
            <p className="text-[10px] mt-1 truncate" style={{ color: '#F43F5E' }}>
              {folder.lastError}
            </p>
          )}
        </div>

        {/* File counts */}
        <div className="text-right flex-shrink-0">
          {folder.filesTotal > 0 && (
            <span className="text-xs font-mono" style={{ color: 'var(--text-secondary)' }}>
              {formatNumber(folder.filesIndexed || 0)}/{formatNumber(folder.filesTotal)} files
            </span>
          )}
          {folder.lastScanUtc && status === 'monitored' && (
            <p className="text-[10px] flex items-center gap-1 justify-end" style={{ color: 'var(--text-muted)' }}>
              <Clock className="w-3 h-3" />
              {timeAgo(folder.lastScanUtc)}
            </p>
          )}
        </div>
      </div>
    </GlassCard>
  );
}

/* ── KPI Card with visual gauge ────────────────────────────────────── */
function KpiCard({ label, value, icon: Icon, color, pct }) {
  const circumference = 2 * Math.PI * 16; // r=16
  const hasPct = typeof pct === 'number' && pct >= 0;
  const strokeDash = hasPct ? (Math.min(pct, 100) / 100) * circumference : 0;
  return (
    <GlassCard className="p-4 text-center">
      {/* Mini ring gauge */}
      <div className="relative w-10 h-10 mx-auto mb-2">
        <svg className="w-10 h-10 -rotate-90" viewBox="0 0 36 36">
          <circle cx="18" cy="18" r="16" fill="none" stroke="rgba(42,53,85,0.4)" strokeWidth="2.5" />
          {hasPct && (
            <circle
              cx="18" cy="18" r="16" fill="none"
              stroke={color} strokeWidth="2.5" strokeLinecap="round"
              strokeDasharray={`${strokeDash} ${circumference}`}
              style={{ transition: 'stroke-dasharray 0.6s ease' }}
            />
          )}
        </svg>
        <div className="absolute inset-0 flex items-center justify-center">
          <Icon className="w-4 h-4" style={{ color }} />
        </div>
      </div>
      <p className="text-lg font-bold" style={{ color: 'var(--text-primary)' }}>{value}</p>
      <p className="text-[10px] font-bold tracking-wider mt-1" style={{ color: 'var(--text-muted)' }}>{label}</p>
      {/* Mini bar */}
      {hasPct && (
        <div className="h-1 mt-2 rounded-full overflow-hidden mx-auto" style={{ background: 'rgba(42,53,85,0.3)', maxWidth: '80%' }}>
          <div className="h-full rounded-full transition-all duration-500" style={{ width: `${Math.min(pct, 100)}%`, background: color }} />
        </div>
      )}
    </GlassCard>
  );
}

/* ── Quick Action Card ─────────────────────────────────────────────── */
function QuickActionCard({ icon: Icon, label, description, color }) {
  return (
    <GlassCard className="p-4 cursor-pointer transition-all hover:scale-[1.02]" hover>
      <div className="flex items-start gap-3">
        <div
          className="w-8 h-8 rounded-lg flex items-center justify-center flex-shrink-0"
          style={{ background: `${color}15` }}
        >
          <Icon className="w-4 h-4" style={{ color }} />
        </div>
        <div>
          <p className="text-sm font-semibold" style={{ color: 'var(--text-primary)' }}>{label}</p>
          <p className="text-[11px] mt-0.5" style={{ color: 'var(--text-muted)' }}>{description}</p>
        </div>
      </div>
      <div className="flex items-center justify-end mt-2">
        <ChevronRight className="w-3.5 h-3.5" style={{ color: 'var(--text-muted)' }} />
      </div>
    </GlassCard>
  );
}
