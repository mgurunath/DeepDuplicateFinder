import { useState } from 'react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import Button from '../components/Button';
import { CheckCircle2, Clock, HardDrive, Film, Archive, HeartPulse, Bell, Cloud, FolderOpen, Activity } from 'lucide-react';
import { useData } from '../DataContext';
import { formatBytes, formatNumber } from '../api';

/* ── Fallbacks ──────────────────────────────────────────────────── */
const fallbackScanHistory = [
  { date: '2026-03-05, 14:32', files: '672.4K', reclaimed: '8.2GB', status: 'Complete' },
  { date: '2026-03-04, 09:15', files: '658.1K', reclaimed: '12.4GB', status: 'Complete' },
  { date: '2026-03-03, 16:48', files: '642.3K', reclaimed: '6.8GB', status: 'Complete' },
];

const fallbackMissions = [
  { title: 'Scan 1000 files', progress: 67, xp: '+50 XP' },
  { title: 'Reclaim 10GB space', progress: 84, xp: '+100 XP' },
  { title: 'Use AI insights 5 times', progress: 40, xp: '+75 XP' },
];

const fallbackHealthMetrics = [
  { label: 'Storage', value: 88 },
  { label: 'Performance', value: 95 },
  { label: 'Security', value: 100 },
];

const fallbackRecentActions = ['Cleaned duplicates', 'Optimized media', 'Updated index'];

function SectionTitle({ children }) {
  return (
    <h3 className="text-xs font-bold tracking-wider mb-4" style={{ color: 'var(--text-muted)' }}>
      {children}
    </h3>
  );
}

/* ── AI Insights Matrix ─────────────────────────────────────────── */
const insightCards = [
  { label: 'STORAGE', value: '+43 GB', Icon: HardDrive, bg: 'from-[#0D3B2E] to-[#0A2520]', iconBg: 'bg-[rgba(0,229,160,0.2)]', iconColor: 'text-[#00E5A0]', valueColor: 'text-[#00E5A0]' },
  { label: 'MEDIA', value: '+18 GB', Icon: Film, bg: 'from-[#2D1B4E] to-[#1A1030]', iconBg: 'bg-[rgba(123,97,255,0.2)]', iconColor: 'text-[#7B61FF]', valueColor: 'text-[#7B61FF]' },
  { label: 'ARCHIVE', value: '+8.2 GB', Icon: Archive, bg: 'from-[#0D3B2E] to-[#0A2520]', iconBg: 'bg-[rgba(0,212,255,0.2)]', iconColor: 'text-[#00D4FF]', valueColor: 'text-[#00D4FF]' },
  { label: 'HEALTH', value: '0K', Icon: HeartPulse, bg: 'from-[#0D3B2E] to-[#0A2520]', iconBg: 'bg-[rgba(0,229,160,0.2)]', iconColor: 'text-[#00E5A0]', valueColor: 'text-[#00E5A0]' },
];

function AIInsightsMatrix() {
  return (
    <div>
      <SectionTitle>AI INSIGHTS</SectionTitle>
      <div className="grid grid-cols-2 gap-3">
        {insightCards.map((card) => {
          const { Icon } = card;
          return (
            <div
              key={card.label}
              className={`bg-gradient-to-b ${card.bg} rounded-2xl p-4 flex flex-col items-center justify-center text-center border border-[rgba(71,85,105,0.3)]`}
            >
              <div className={`w-10 h-10 rounded-xl ${card.iconBg} flex items-center justify-center mb-2`}>
                <Icon className={`w-5 h-5 ${card.iconColor}`} />
              </div>
              <span className={`text-xl font-bold ${card.valueColor}`}>{card.value}</span>
              <span className="text-[10px] font-bold tracking-widest mt-1" style={{ color: 'var(--text-muted)' }}>{card.label}</span>
            </div>
          );
        })}
      </div>
    </div>
  );
}

/* ── Alert Feed (compact) ───────────────────────────────────────── */
function AlertFeed() {
  const { alerts, markAlertRead } = useData();
  const unreadAlerts = (alerts || []).filter(a => !a.isRead);
  const displayAlerts = unreadAlerts.length > 0 ? unreadAlerts.slice(0, 5) : (alerts || []).slice(0, 5);

  const severityColors = {
    critical: { bg: 'rgba(244,63,94,0.15)', text: '#F43F5E', badge: 'danger' },
    warning: { bg: 'rgba(245,158,11,0.15)', text: '#F59E0B', badge: 'warning' },
    info: { bg: 'rgba(0,212,255,0.15)', text: '#00D4FF', badge: 'info' },
  };

  if (!alerts || alerts.length === 0) {
    return (
      <div>
        <SectionTitle>ALERTS</SectionTitle>
        <div className="text-center py-6">
          <Bell className="w-8 h-8 mx-auto mb-2" style={{ color: 'var(--text-muted)' }} />
          <p className="text-xs" style={{ color: 'var(--text-muted)' }}>No alerts</p>
        </div>
      </div>
    );
  }

  return (
    <div>
      <SectionTitle>
        ALERTS {unreadAlerts.length > 0 && <span className="ml-1 text-[10px] text-[#F43F5E]">({unreadAlerts.length} new)</span>}
      </SectionTitle>
      <div className="space-y-2">
        {displayAlerts.map((alert, idx) => {
          const sev = severityColors[alert.severity] || severityColors.info;
          return (
            <GlassCard key={alert.id || idx} className="p-3">
              <div className="flex items-start gap-2">
                <div className="w-6 h-6 rounded-md flex items-center justify-center flex-shrink-0 mt-0.5" style={{ background: sev.bg }}>
                  <Bell className="w-3 h-3" style={{ color: sev.text }} />
                </div>
                <div className="flex-1 min-w-0">
                  <p className="text-xs font-medium truncate" style={{ color: 'var(--text-primary)' }}>{alert.title}</p>
                  <p className="text-[10px] mt-0.5 line-clamp-2" style={{ color: 'var(--text-muted)' }}>{alert.message}</p>
                </div>
                {!alert.isRead && (
                  <button
                    onClick={() => markAlertRead(alert.id)}
                    className="text-[10px] px-1.5 py-0.5 rounded flex-shrink-0"
                    style={{ color: 'var(--accent-cyan)' }}
                  >
                    ✓
                  </button>
                )}
              </div>
            </GlassCard>
          );
        })}
      </div>
    </div>
  );
}

/* ── Search Context (history + alerts) ──────────────────────────── */
function SearchContextPanel() {
  const { searchHistory, smartFolders } = useData();

  return (
    <div className="space-y-6">
      {/* Smart Folders summary */}
      {smartFolders && smartFolders.length > 0 && (
        <div>
          <SectionTitle>SMART FOLDERS</SectionTitle>
          <div className="space-y-2">
            {smartFolders.slice(0, 5).map((sf, idx) => (
              <div key={sf.name || idx} className="flex items-center justify-between px-2 py-1.5">
                <div className="flex items-center gap-2">
                  <FolderOpen className="w-3.5 h-3.5" style={{ color: 'var(--accent-cyan)' }} />
                  <span className="text-xs" style={{ color: 'var(--text-secondary)' }}>{sf.name || sf.title}</span>
                </div>
                {sf.count != null && (
                  <span className="text-[10px] font-mono" style={{ color: 'var(--text-muted)' }}>{sf.count}</span>
                )}
              </div>
            ))}
          </div>
        </div>
      )}

      {/* Recent searches */}
      {searchHistory && searchHistory.length > 0 && (
        <div>
          <SectionTitle>RECENT SEARCHES</SectionTitle>
          <div className="space-y-1">
            {searchHistory.slice(0, 5).map((item, idx) => {
              const q = typeof item === 'string' ? item : item.query || item.q || '';
              if (!q) return null;
              return (
                <div key={idx} className="flex items-center gap-2 px-2 py-1.5">
                  <Clock className="w-3 h-3 flex-shrink-0" style={{ color: 'var(--text-muted)' }} />
                  <span className="text-xs truncate" style={{ color: 'var(--text-secondary)' }}>{q}</span>
                </div>
              );
            })}
          </div>
        </div>
      )}

      <AlertFeed />
    </div>
  );
}

/* ── Scan History & Performance ─────────────────────────────────── */
function ScanHistoryPerformance() {
  const { scanHistory: liveScanHistory, stats } = useData();
  const [activeTab, setActiveTab] = useState('History');
  const tabs = ['History', 'Performance', 'Logs'];

  const hasLiveHistory = Array.isArray(liveScanHistory) && liveScanHistory.length > 0;
  const displayHistory = hasLiveHistory
    ? liveScanHistory.slice(0, 3).map((entry) => ({
        date: entry.completedAt
          ? new Date(entry.completedAt).toLocaleString()
          : entry.startedAt
          ? new Date(entry.startedAt).toLocaleString()
          : 'Unknown',
        files: formatNumber(entry.filesScanned),
        reclaimed: entry.bytesReclaimed ? formatBytes(entry.bytesReclaimed) : entry.reclaimed || '--',
        status: entry.completedAt ? 'Complete' : entry.status || 'In Progress',
      }))
    : fallbackScanHistory;

  let totalReclaimed = '27.4 GB';
  if (stats?.totalReclaimed != null) totalReclaimed = formatBytes(stats.totalReclaimed);
  else if (stats?.bytesReclaimed != null) totalReclaimed = formatBytes(stats.bytesReclaimed);
  else if (hasLiveHistory) {
    const sum = liveScanHistory.reduce((acc, e) => acc + (e.bytesReclaimed || 0), 0);
    if (sum > 0) totalReclaimed = formatBytes(sum);
  }

  return (
    <div>
      <SectionTitle>SCAN HISTORY & PERFORMANCE</SectionTitle>
      <div className="flex gap-2 mb-4">
        {tabs.map((tab) => (
          <button
            key={tab}
            onClick={() => setActiveTab(tab)}
            className={`px-3 py-1.5 rounded-lg text-xs font-semibold transition-colors ${
              activeTab === tab
                ? 'bg-gradient-to-r from-[rgba(0,212,255,0.15)] to-[rgba(0,229,160,0.15)] text-[#00D4FF] border border-[rgba(0,212,255,0.3)]'
                : 'text-[#A8B4D0]'
            }`}
            style={activeTab !== tab ? { background: 'var(--bg-inset)' } : undefined}
          >
            {tab}
          </button>
        ))}
      </div>

      <div className="space-y-3">
        {displayHistory.map((entry, idx) => (
          <GlassCard key={entry.date + idx} className="p-3">
            <div className="flex justify-between items-start mb-1">
              <div className="text-xs" style={{ color: 'var(--text-muted)' }}>{entry.date}</div>
              <StatusBadge variant="success">{entry.status}</StatusBadge>
            </div>
            <div className="flex justify-between text-sm">
              <span style={{ color: 'var(--text-primary)' }}>{entry.files} files</span>
              <span className="text-[#00E5A0] font-semibold">{entry.reclaimed}</span>
            </div>
          </GlassCard>
        ))}
      </div>

      <div className="p-4 rounded-xl border mt-4" style={{ background: 'rgba(0,229,160,0.1)', borderColor: 'rgba(0,229,160,0.3)' }}>
        <div className="text-xs" style={{ color: 'var(--text-muted)' }}>Total Reclaimed</div>
        <div className="text-2xl font-bold text-[#00E5A0]">{totalReclaimed}</div>
      </div>
    </div>
  );
}

/* ── Storage Health (compact) ───────────────────────────────────── */
function StorageHealthPanel() {
  const { storageStatus, cloudStatus } = useData();

  return (
    <div className="space-y-6">
      {/* Cloud status */}
      {cloudStatus && (
        <div>
          <SectionTitle>CLOUD STATUS</SectionTitle>
          <GlassCard className="p-3">
            <div className="flex items-center gap-2 mb-2">
              <Cloud className="w-4 h-4" style={{ color: 'var(--accent-cyan)' }} />
              <span className="text-xs font-medium" style={{ color: 'var(--text-primary)' }}>
                {cloudStatus.routingMode || 'Local Only'}
              </span>
            </div>
            {cloudStatus.budget && (
              <p className="text-[10px]" style={{ color: 'var(--text-muted)' }}>
                Budget: {cloudStatus.budget}
              </p>
            )}
          </GlassCard>
        </div>
      )}

      {/* Storage drives */}
      {storageStatus && (
        <div>
          <SectionTitle>STORAGE HEALTH</SectionTitle>
          <div className="space-y-3">
            {(storageStatus.drives || [storageStatus]).slice(0, 4).map((drive, idx) => {
              const total = drive.totalBytes || drive.total || 0;
              const used = drive.usedBytes || drive.used || 0;
              const pct = total > 0 ? Math.round((used / total) * 100) : 0;
              const isHealthy = pct < 80;
              return (
                <GlassCard key={drive.root || drive.path || idx} className="p-3">
                  <div className="flex items-center justify-between mb-2">
                    <span className="text-xs font-medium" style={{ color: 'var(--text-primary)' }}>
                      {drive.root || drive.path || `Drive ${idx + 1}`}
                    </span>
                    <span className="text-[10px] font-mono" style={{ color: isHealthy ? '#00E5A0' : '#F59E0B' }}>
                      {pct}%
                    </span>
                  </div>
                  <div className="h-1.5 rounded-full overflow-hidden" style={{ background: 'var(--bg-inset)' }}>
                    <div
                      className="h-full rounded-full transition-all"
                      style={{
                        width: `${pct}%`,
                        background: isHealthy ? 'linear-gradient(90deg, #00E5A0, #00D4FF)' : 'linear-gradient(90deg, #F59E0B, #F43F5E)',
                      }}
                    />
                  </div>
                  <div className="flex justify-between mt-1">
                    <span className="text-[10px]" style={{ color: 'var(--text-muted)' }}>{formatBytes(used)} used</span>
                    <span className="text-[10px]" style={{ color: 'var(--text-muted)' }}>{formatBytes(total)} total</span>
                  </div>
                </GlassCard>
              );
            })}
            {storageStatus.undoCount > 0 && (
              <div className="px-3 py-2 rounded-lg text-[10px]" style={{ background: 'rgba(0,212,255,0.1)', color: 'var(--accent-cyan)', border: '1px solid rgba(0,212,255,0.2)' }}>
                {storageStatus.undoCount} files in undo buffer (7-day retention)
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}

/* ── Model Information ──────────────────────────────────────────── */
function ModelInformation() {
  const { aiStatus } = useData();
  const [verbosity, setVerbosity] = useState(1);

  const activeModel = aiStatus?.activeModel || 'No model';
  const isOnline = !!aiStatus?.localAvailable;
  const statusLabel = isOnline ? 'Online' : 'Offline';
  const statusColor = isOnline ? '#00E5A0' : '#FF4757';
  const latency = aiStatus?.latencyMs != null ? `${aiStatus.latencyMs}ms` : aiStatus?.latency || '42ms';
  const accuracy = aiStatus?.accuracy != null ? `${aiStatus.accuracy}%` : '94.2%';

  return (
    <div>
      <SectionTitle>MODEL INFORMATION</SectionTitle>
      <GlassCard className="p-4">
        <div className="text-xs mb-1" style={{ color: 'var(--text-muted)' }}>Active Model</div>
        <div className="text-lg font-bold mb-3" style={{ color: 'var(--text-primary)' }}>{activeModel}</div>

        <div className="space-y-2 mb-4">
          <div className="flex items-center gap-2">
            <span className="w-2 h-2 rounded-full" style={{ backgroundColor: statusColor }} />
            <span className="text-sm" style={{ color: statusColor }}>{statusLabel}</span>
          </div>
          <div className="flex justify-between text-sm">
            <span style={{ color: 'var(--text-muted)' }}>Latency</span>
            <span style={{ color: 'var(--text-primary)' }}>{latency}</span>
          </div>
          <div className="flex justify-between text-sm">
            <span style={{ color: 'var(--text-muted)' }}>Accuracy</span>
            <span style={{ color: 'var(--text-primary)' }}>{accuracy}</span>
          </div>
          {aiStatus?.mode && (
            <div className="flex justify-between text-sm">
              <span style={{ color: 'var(--text-muted)' }}>Mode</span>
              <span className="capitalize" style={{ color: 'var(--text-primary)' }}>{aiStatus.mode}</span>
            </div>
          )}
        </div>

        <div>
          <div className="text-xs mb-2" style={{ color: 'var(--text-muted)' }}>AI Verbosity</div>
          <input
            type="range"
            min={0}
            max={2}
            value={verbosity}
            onChange={(e) => setVerbosity(Number(e.target.value))}
            className="slider w-full"
          />
          <div className="flex justify-between mt-1">
            <span className="text-xs" style={{ color: 'var(--text-muted)' }}>Minimalist</span>
            <span className="text-xs" style={{ color: 'var(--text-muted)' }}>Standard</span>
            <span className="text-xs" style={{ color: 'var(--text-muted)' }}>Deep Insights</span>
          </div>
        </div>
      </GlassCard>
    </div>
  );
}

/* ── Diagnostics (compact) ──────────────────────────────────────── */
function DiagnosticsPanel() {
  const { diagnostics, stats } = useData();

  return (
    <div>
      <SectionTitle>DIAGNOSTICS</SectionTitle>
      <GlassCard className="p-4">
        <div className="space-y-3">
          <div className="flex justify-between text-sm">
            <span style={{ color: 'var(--text-muted)' }}>Total Files</span>
            <span className="font-medium" style={{ color: 'var(--text-primary)' }}>{formatNumber(stats?.totalFiles || 0)}</span>
          </div>
          <div className="flex justify-between text-sm">
            <span style={{ color: 'var(--text-muted)' }}>Index Size</span>
            <span className="font-medium" style={{ color: 'var(--text-primary)' }}>{formatBytes(stats?.indexSizeBytes || 0)}</span>
          </div>
          {diagnostics?.uptime && (
            <div className="flex justify-between text-sm">
              <span style={{ color: 'var(--text-muted)' }}>Uptime</span>
              <span className="font-medium" style={{ color: 'var(--text-primary)' }}>{diagnostics.uptime}</span>
            </div>
          )}
          {diagnostics?.version && (
            <div className="flex justify-between text-sm">
              <span style={{ color: 'var(--text-muted)' }}>Version</span>
              <span className="font-medium" style={{ color: 'var(--text-primary)' }}>{diagnostics.version}</span>
            </div>
          )}
        </div>
      </GlassCard>
    </div>
  );
}

/* ── Daily Missions ─────────────────────────────────────────────── */
function DailyMissions() {
  const { missions: liveMissions } = useData();

  const hasLiveMissions = Array.isArray(liveMissions) && liveMissions.length > 0;
  const displayMissions = hasLiveMissions
    ? liveMissions.map((m) => ({
        title: m.name || m.title || 'Mission',
        progress: m.progressPct != null ? m.progressPct : m.progress || 0,
        xp: m.xpReward != null ? `+${m.xpReward} XP` : m.xp || '+0 XP',
        completed: m.completed || (m.progressPct != null ? m.progressPct >= 100 : false),
      }))
    : fallbackMissions.map((m) => ({ ...m, completed: m.progress >= 100 }));

  return (
    <div>
      <SectionTitle>DAILY MISSIONS</SectionTitle>
      <div className="space-y-3">
        {displayMissions.map((mission, idx) => (
          <GlassCard key={mission.title + idx} className="p-4">
            <div className="flex justify-between items-center mb-2">
              <div className="text-sm font-semibold" style={{ color: 'var(--text-primary)' }}>{mission.title}</div>
              <StatusBadge variant="success">{mission.xp}</StatusBadge>
            </div>
            <div className="h-2 rounded-full overflow-hidden mb-1" style={{ background: 'var(--bg-inset)' }}>
              <div
                className="h-full bg-gradient-to-r from-[#00E5A0] to-[#00D4FF] rounded-full transition-all duration-500"
                style={{ width: `${mission.progress}%` }}
              />
            </div>
            <div className="text-xs mb-2" style={{ color: 'var(--text-muted)' }}>{mission.progress}%</div>
            {mission.completed ? (
              <Button variant="success" size="sm">Claim Reward</Button>
            ) : (
              <Button variant="secondary" size="sm">In Progress</Button>
            )}
          </GlassCard>
        ))}
      </div>
    </div>
  );
}

/* ── System Health ──────────────────────────────────────────────── */
function SystemHealth() {
  const { deepInsights, diagnostics } = useData();

  let healthScore = 81;
  if (deepInsights?.healthScore != null) healthScore = deepInsights.healthScore;
  else if (deepInsights?.health != null) healthScore = deepInsights.health;
  else if (diagnostics?.healthScore != null) healthScore = diagnostics.healthScore;

  let displayMetrics;
  if (diagnostics) {
    const liveMetrics = [];
    if (diagnostics.cpuPercent != null || diagnostics.cpu != null) {
      const cpuVal = diagnostics.cpuPercent ?? diagnostics.cpu ?? 0;
      liveMetrics.push({ label: 'CPU', value: Math.round(100 - cpuVal) });
    }
    if (diagnostics.memoryPercent != null || diagnostics.memory != null) {
      const memVal = diagnostics.memoryPercent ?? diagnostics.memory ?? 0;
      liveMetrics.push({ label: 'Memory', value: Math.round(100 - memVal) });
    }
    if (diagnostics.diskPercent != null || diagnostics.disk != null) {
      const diskVal = diagnostics.diskPercent ?? diagnostics.disk ?? 0;
      liveMetrics.push({ label: 'Storage', value: Math.round(100 - diskVal) });
    }
    if (liveMetrics.length > 0) displayMetrics = liveMetrics;
  }
  if (!displayMetrics) displayMetrics = fallbackHealthMetrics;

  const displayActions =
    diagnostics?.recentActions && diagnostics.recentActions.length > 0
      ? diagnostics.recentActions.slice(0, 5)
      : fallbackRecentActions;

  const circumference = 2 * Math.PI * 56;
  const offset = circumference - (healthScore / 100) * circumference;

  return (
    <div>
      <SectionTitle>SYSTEM HEALTH</SectionTitle>
      <div className="flex justify-center mb-4">
        <svg width={128} height={128} className="w-32 h-32">
          <defs>
            <linearGradient id="sideGradient" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#00E5A0" />
              <stop offset="100%" stopColor="#00D4FF" />
            </linearGradient>
          </defs>
          <circle cx={64} cy={64} r={56} stroke="#141B2D" strokeWidth={8} fill="none" />
          <circle
            cx={64} cy={64} r={56}
            stroke="url(#sideGradient)" strokeWidth={8} fill="none"
            strokeDasharray={circumference.toFixed(2)}
            strokeDashoffset={offset.toFixed(2)}
            strokeLinecap="round"
            transform="rotate(-90 64 64)"
          />
          <text x={64} y={58} textAnchor="middle" className="text-3xl font-bold" fill="#00E5A0">{healthScore}%</text>
          <text x={64} y={76} textAnchor="middle" className="text-xs" fill="#A8B4D0">Health</text>
        </svg>
      </div>

      <div className="space-y-3 mb-4">
        {displayMetrics.map((metric) => (
          <div key={metric.label}>
            <div className="flex justify-between text-sm mb-1">
              <span style={{ color: 'var(--text-muted)' }}>{metric.label}</span>
              <span style={{ color: 'var(--text-primary)' }}>{metric.value}%</span>
            </div>
            <div className="h-2 rounded-full overflow-hidden" style={{ background: 'var(--bg-inset)' }}>
              <div
                className="h-full bg-gradient-to-r from-[#00E5A0] to-[#00D4FF] rounded-full transition-all duration-500"
                style={{ width: `${metric.value}%` }}
              />
            </div>
          </div>
        ))}
      </div>

      <div>
        <div className="text-xs font-bold tracking-wider mb-2" style={{ color: 'var(--text-muted)' }}>Recent Actions</div>
        <div className="space-y-2">
          {displayActions.map((action, idx) => (
            <div key={typeof action === 'string' ? action : action + idx} className="flex items-center gap-2">
              <Clock size={12} style={{ color: 'var(--text-muted)' }} />
              <span className="text-xs" style={{ color: 'var(--text-muted)' }}>{typeof action === 'string' ? action : action.label || action.description || ''}</span>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}

/* ── Default Panel ──────────────────────────────────────────────── */
function DefaultPanel() {
  return (
    <div>
      <SectionTitle>INFORMATION</SectionTitle>
      <p className="text-sm" style={{ color: 'var(--text-muted)' }}>
        Select a view to see contextual information here.
      </p>
    </div>
  );
}

/* ── Main Right Sidebar ─────────────────────────────────────────── */
export default function RightSidebar({ currentPage }) {
  const { alerts } = useData();
  const unreadCount = (alerts || []).filter(a => !a.isRead).length;

  const renderContent = () => {
    switch (currentPage) {
      case 'search':
        return <SearchContextPanel />;
      case 'command-center':
        return (
          <div className="space-y-6">
            <AIInsightsMatrix />
            <StorageHealthPanel />
          </div>
        );
      case 'scan':
      case 'scan-engine':
        return (
          <div className="space-y-6">
            <ScanHistoryPerformance />
            <AlertFeed />
          </div>
        );
      case 'settings':
        return (
          <div className="space-y-6">
            <ModelInformation />
            <DiagnosticsPanel />
          </div>
        );
      case 'achievements':
        return <DailyMissions />;
      case 'insights':
        return <SystemHealth />;
      case 'storage':
        return <StorageHealthPanel />;
      case 'monitor':
        return (
          <div className="space-y-6">
            <AlertFeed />
            <ScanHistoryPerformance />
          </div>
        );
      case 'cleanup':
        return (
          <div className="space-y-6">
            <StorageHealthPanel />
            <AlertFeed />
          </div>
        );
      default:
        return <DefaultPanel />;
    }
  };

  return (
    <div
      className="w-[320px] h-screen border-l p-4 overflow-y-auto flex-shrink-0 transition-colors duration-300"
      style={{ background: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
    >
      {/* Alert badge in header */}
      {unreadCount > 0 && (
        <div className="flex items-center gap-2 mb-4 px-2 py-1.5 rounded-lg" style={{ background: 'rgba(244,63,94,0.1)', border: '1px solid rgba(244,63,94,0.2)' }}>
          <Bell className="w-3.5 h-3.5 text-[#F43F5E]" />
          <span className="text-xs font-medium text-[#F43F5E]">{unreadCount} unread alert{unreadCount > 1 ? 's' : ''}</span>
        </div>
      )}
      {renderContent()}
    </div>
  );
}
