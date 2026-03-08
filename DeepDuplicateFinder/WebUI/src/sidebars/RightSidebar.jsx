import { useState } from 'react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import Button from '../components/Button';
import { CheckCircle2, Clock, HardDrive, Film, Archive, HeartPulse } from 'lucide-react';
import { useData } from '../DataContext';
import { formatBytes, formatNumber } from '../api';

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
    <h3 className="text-[#5E6B8A] text-xs font-bold tracking-wider mb-4">
      {children}
    </h3>
  );
}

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
              <span className="text-[#5E6B8A] text-[10px] font-bold tracking-widest mt-1">{card.label}</span>
            </div>
          );
        })}
      </div>
    </div>
  );
}

function ScanHistoryPerformance() {
  const { scanHistory: liveScanHistory, stats } = useData();
  const [activeTab, setActiveTab] = useState('History');
  const tabs = ['History', 'Performance', 'Logs'];

  // Build display entries from live data or fall back to hardcoded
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

  // Total reclaimed: prefer stats, then sum from live history, then static
  let totalReclaimed = '27.4 GB';
  if (stats?.totalReclaimed != null) {
    totalReclaimed = formatBytes(stats.totalReclaimed);
  } else if (stats?.bytesReclaimed != null) {
    totalReclaimed = formatBytes(stats.bytesReclaimed);
  } else if (hasLiveHistory) {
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
            className={`px-3 py-1.5 rounded-lg text-xs font-semibold ${
              activeTab === tab
                ? 'bg-gradient-to-r from-[rgba(0,212,255,0.15)] to-[rgba(0,229,160,0.15)] text-[#00D4FF] border border-[rgba(0,212,255,0.3)]'
                : 'bg-[rgba(20,27,45,0.5)] text-[#A8B4D0]'
            }`}
          >
            {tab}
          </button>
        ))}
      </div>

      <div className="space-y-3">
        {displayHistory.map((entry, idx) => (
          <GlassCard key={entry.date + idx} className="p-3">
            <div className="flex justify-between items-start mb-1">
              <div className="text-xs text-[#A8B4D0]">{entry.date}</div>
              <StatusBadge variant="success">{entry.status}</StatusBadge>
            </div>
            <div className="flex justify-between text-sm">
              <span className="text-[#F0F4FF]">{entry.files} files</span>
              <span className="text-[#00E5A0] font-semibold">{entry.reclaimed}</span>
            </div>
          </GlassCard>
        ))}
      </div>

      <div className="bg-[rgba(0,229,160,0.1)] p-4 rounded-xl border border-[rgba(0,229,160,0.3)] mt-4">
        <div className="text-xs text-[#A8B4D0]">Total Reclaimed</div>
        <div className="text-2xl font-bold text-[#00E5A0]">{totalReclaimed}</div>
      </div>
    </div>
  );
}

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
        <div className="text-xs text-[#A8B4D0] mb-1">Active Model</div>
        <div className="text-lg font-bold text-[#F0F4FF] mb-3">{activeModel}</div>

        <div className="space-y-2 mb-4">
          <div className="flex items-center gap-2">
            <span className="w-2 h-2 rounded-full" style={{ backgroundColor: statusColor }} />
            <span className="text-sm" style={{ color: statusColor }}>{statusLabel}</span>
          </div>
          <div className="flex justify-between text-sm">
            <span className="text-[#A8B4D0]">Latency</span>
            <span className="text-[#F0F4FF]">{latency}</span>
          </div>
          <div className="flex justify-between text-sm">
            <span className="text-[#A8B4D0]">Accuracy</span>
            <span className="text-[#F0F4FF]">{accuracy}</span>
          </div>
          {aiStatus?.mode && (
            <div className="flex justify-between text-sm">
              <span className="text-[#A8B4D0]">Mode</span>
              <span className="text-[#F0F4FF] capitalize">{aiStatus.mode}</span>
            </div>
          )}
          {aiStatus?.backend && (
            <div className="flex justify-between text-sm">
              <span className="text-[#A8B4D0]">Backend</span>
              <span className="text-[#F0F4FF]">{aiStatus.backend}</span>
            </div>
          )}
        </div>

        <div>
          <div className="text-xs text-[#A8B4D0] mb-2">AI Verbosity</div>
          <input
            type="range"
            min={0}
            max={2}
            value={verbosity}
            onChange={(e) => setVerbosity(Number(e.target.value))}
            className="slider w-full"
          />
          <div className="flex justify-between mt-1">
            <span className="text-xs text-[#5E6B8A]">Minimalist</span>
            <span className="text-xs text-[#5E6B8A]">Standard</span>
            <span className="text-xs text-[#5E6B8A]">Deep Insights</span>
          </div>
        </div>
      </GlassCard>
    </div>
  );
}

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
              <div className="text-sm font-semibold text-[#F0F4FF]">{mission.title}</div>
              <StatusBadge variant="success">{mission.xp}</StatusBadge>
            </div>
            <div className="h-2 bg-[#141B2D] rounded-full overflow-hidden mb-1">
              <div
                className="h-full bg-gradient-to-r from-[#00E5A0] to-[#00D4FF] rounded-full transition-all duration-500"
                style={{ width: `${mission.progress}%` }}
              />
            </div>
            <div className="text-xs text-[#A8B4D0] mb-2">{mission.progress}%</div>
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

function SystemHealth() {
  const { deepInsights, diagnostics } = useData();

  // Derive health score from deepInsights or diagnostics, fall back to 81
  let healthScore = 81;
  if (deepInsights?.healthScore != null) {
    healthScore = deepInsights.healthScore;
  } else if (deepInsights?.health != null) {
    healthScore = deepInsights.health;
  } else if (diagnostics?.healthScore != null) {
    healthScore = diagnostics.healthScore;
  }

  // Derive health metrics from diagnostics or fall back
  let displayMetrics;
  if (diagnostics) {
    const liveMetrics = [];
    if (diagnostics.cpuPercent != null || diagnostics.cpu != null) {
      const cpuVal = diagnostics.cpuPercent ?? diagnostics.cpu ?? 0;
      // Display as "free" percentage for health context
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
    // If diagnostics gave us at least one metric, use them (pad with fallbacks)
    if (liveMetrics.length > 0) {
      displayMetrics = liveMetrics;
    }
  }
  if (!displayMetrics) {
    displayMetrics = fallbackHealthMetrics;
  }

  // Derive recent actions from diagnostics or fall back
  const displayActions =
    diagnostics?.recentActions && diagnostics.recentActions.length > 0
      ? diagnostics.recentActions.slice(0, 5)
      : fallbackRecentActions;

  const circumference = 2 * Math.PI * 56; // ~351.86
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
          <circle
            cx={64}
            cy={64}
            r={56}
            stroke="#141B2D"
            strokeWidth={8}
            fill="none"
          />
          <circle
            cx={64}
            cy={64}
            r={56}
            stroke="url(#sideGradient)"
            strokeWidth={8}
            fill="none"
            strokeDasharray={circumference.toFixed(2)}
            strokeDashoffset={offset.toFixed(2)}
            strokeLinecap="round"
            transform="rotate(-90 64 64)"
          />
          <text
            x={64}
            y={58}
            textAnchor="middle"
            className="text-3xl font-bold"
            fill="#00E5A0"
          >
            {healthScore}%
          </text>
          <text
            x={64}
            y={76}
            textAnchor="middle"
            className="text-xs"
            fill="#A8B4D0"
          >
            Health
          </text>
        </svg>
      </div>

      <div className="space-y-3 mb-4">
        {displayMetrics.map((metric) => (
          <div key={metric.label}>
            <div className="flex justify-between text-sm mb-1">
              <span className="text-[#A8B4D0]">{metric.label}</span>
              <span className="text-[#F0F4FF]">{metric.value}%</span>
            </div>
            <div className="h-2 bg-[#141B2D] rounded-full overflow-hidden">
              <div
                className="h-full bg-gradient-to-r from-[#00E5A0] to-[#00D4FF] rounded-full transition-all duration-500"
                style={{ width: `${metric.value}%` }}
              />
            </div>
          </div>
        ))}
      </div>

      <div>
        <div className="text-xs text-[#5E6B8A] font-bold tracking-wider mb-2">Recent Actions</div>
        <div className="space-y-2">
          {displayActions.map((action, idx) => (
            <div key={typeof action === 'string' ? action : action + idx} className="flex items-center gap-2">
              <Clock size={12} className="text-[#A8B4D0]" />
              <span className="text-xs text-[#A8B4D0]">{typeof action === 'string' ? action : action.label || action.description || ''}</span>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}

function DefaultPanel() {
  return (
    <div>
      <SectionTitle>INFORMATION</SectionTitle>
      <p className="text-sm text-[#A8B4D0]">
        Select a view to see contextual information here.
      </p>
    </div>
  );
}

export default function RightSidebar({ currentPage }) {
  const renderContent = () => {
    switch (currentPage) {
      case 'command-center':
        return <AIInsightsMatrix />;
      case 'scan-engine':
        return <ScanHistoryPerformance />;
      case 'settings':
        return <ModelInformation />;
      case 'achievements':
        return <DailyMissions />;
      case 'insights':
        return <SystemHealth />;
      default:
        return <DefaultPanel />;
    }
  };

  return (
    <div className="w-[320px] h-screen bg-[#0C1018] border-l border-[rgba(42,53,85,0.6)] p-4 overflow-y-auto flex-shrink-0">
      {renderContent()}
    </div>
  );
}
