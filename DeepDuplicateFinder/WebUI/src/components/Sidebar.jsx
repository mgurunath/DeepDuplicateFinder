import { Search, Terminal, Cpu, Settings, Zap, FolderOpen, TrendingUp, Sun, Moon, Sparkles, HardDrive, Activity } from 'lucide-react';
import GlassCard from './GlassCard';
import StatusBadge from './StatusBadge';
import DeepSearchLogo from './DeepSearchLogo';
import { useData } from '../DataContext';
import { useTheme } from '../ThemeContext';

const navSections = [
  {
    section: 'SEARCH',
    items: [
      { id: 'search-home', icon: Search, label: 'Search', exitsDashboard: true },
    ],
  },
  {
    section: 'DASHBOARD',
    items: [
      { id: 'command-center', icon: Terminal, label: 'Coverage & Status' },
      { id: 'scan-engine', icon: Cpu, label: 'Duplicate Intelligence' },
      { id: 'cleanup', icon: Sparkles, label: 'Smart Cleanup' },
      { id: 'storage', icon: HardDrive, label: 'Storage & Drives' },
    ],
  },
  {
    section: 'SYSTEM',
    items: [
      { id: 'monitor', icon: Activity, label: 'File Monitor' },
      { id: 'settings', icon: Settings, label: 'Settings' },
    ],
  },
];

export default function Sidebar({ currentPage, onNavigate }) {
  const { aiStatus, folders, setModel, connected, alerts, coverageSummary } = useData();
  const { isDark, toggleTheme } = useTheme();

  const unreadAlerts = (alerts || []).filter(a => !a.isRead).length;

  // Coverage summary for sidebar card
  const cov = coverageSummary || {};
  const totalFolders = cov.totalFolders || 0;
  const monitoredCount = cov.monitoredCount || 0;
  const inProgressCount = cov.inProgressCount || 0;
  const covPct = totalFolders > 0 ? Math.round((monitoredCount / totalFolders) * 100) : 0;

  const aiDotColor = connected && aiStatus?.activeModel ? 'bg-[#00E5A0]' : (connected ? 'bg-gray-500' : 'bg-red-500');
  const aiDotPulse = connected && aiStatus?.activeModel ? 'animate-pulse' : '';

  return (
    <aside
      className="w-[220px] h-screen border-r p-4 flex flex-col overflow-y-auto flex-shrink-0 transition-colors duration-300"
      style={{
        background: 'var(--bg-surface)',
        borderColor: 'var(--border-subtle)',
      }}
    >
      {/* DeepSearch Identity + Coverage */}
      <div className="mb-6">
        <div className="flex items-center gap-2.5 mb-4 px-1">
          <DeepSearchLogo size={32} />
          <div>
            <div className="text-sm font-semibold" style={{ color: 'var(--text-primary)' }}>
              Deep<span className="font-light">Search</span>
            </div>
            <div className="text-[10px]" style={{ color: 'var(--text-muted)' }}>Dashboard</div>
          </div>
        </div>

        {/* Coverage mini-summary */}
        {totalFolders > 0 && (
          <GlassCard className="p-3">
            <div className="flex items-center justify-between mb-1.5">
              <span className="text-[10px] font-bold tracking-wider" style={{ color: 'var(--text-muted)' }}>COVERAGE</span>
              <span className="text-[10px] font-semibold" style={{ color: covPct === 100 ? '#00E5A0' : 'var(--accent-cyan)' }}>
                {covPct}%
              </span>
            </div>
            <div className="h-1.5 rounded-full mb-2" style={{ background: 'var(--bg-inset)' }}>
              <div
                className="h-full rounded-full transition-all duration-500"
                style={{
                  width: `${covPct}%`,
                  background: covPct === 100
                    ? '#00E5A0'
                    : 'linear-gradient(90deg, var(--accent-cyan), #00E5A0)',
                }}
              />
            </div>
            <div className="flex items-center justify-between">
              <span className="text-[10px]" style={{ color: 'var(--text-secondary)' }}>
                {monitoredCount}/{totalFolders} folders
              </span>
              {inProgressCount > 0 && (
                <StatusBadge variant="info">
                  <span className="text-[9px]">{inProgressCount} indexing</span>
                </StatusBadge>
              )}
            </div>
          </GlassCard>
        )}
      </div>

      {/* Navigation Sections */}
      <nav className="flex-1 space-y-4">
        {navSections.map((section) => (
          <div key={section.section}>
            <div className="text-xs font-bold mb-2 px-2" style={{ color: 'var(--text-muted)' }}>
              {section.section}
            </div>
            <div className="space-y-1">
              {section.items.map((item) => {
                const Icon = item.icon;
                const isActive = currentPage === item.id;
                // Show alert badge on File Monitor nav item
                const showBadge = item.id === 'monitor' && unreadAlerts > 0;
                return (
                  <button
                    key={item.id}
                    onClick={() => onNavigate(item.id)}
                    className={`w-full flex items-center gap-3 px-3 py-2.5 rounded-lg transition-all duration-200 border ${
                      isActive
                        ? 'bg-gradient-to-r from-[rgba(0,212,255,0.15)] to-[rgba(0,229,160,0.15)] text-[#00D4FF] border-[rgba(0,212,255,0.3)]'
                        : 'border-transparent hover:bg-[var(--bg-card-inner)]'
                    }`}
                    style={!isActive ? { color: 'var(--text-secondary)' } : undefined}
                  >
                    <Icon className="w-4 h-4" />
                    <span className="text-sm flex-1 text-left">{item.label}</span>
                    {showBadge && (
                      <span className="w-5 h-5 rounded-full bg-[#F43F5E] text-white text-[10px] font-bold flex items-center justify-center">
                        {unreadAlerts > 9 ? '9+' : unreadAlerts}
                      </span>
                    )}
                  </button>
                );
              })}
            </div>
          </div>
        ))}
      </nav>

      {/* Theme Toggle */}
      <button
        onClick={toggleTheme}
        className="theme-toggle w-full flex items-center justify-center gap-2 mb-4"
        title={isDark ? 'Switch to light mode' : 'Switch to dark mode'}
      >
        {isDark ? <Sun className="w-4 h-4" /> : <Moon className="w-4 h-4" />}
        <span className="text-xs font-medium">{isDark ? 'Light Mode' : 'Dark Mode'}</span>
      </button>

      {/* AI Engine Card */}
      <GlassCard className="p-3 mb-4">
        <div className="flex items-center gap-2 mb-2">
          <div className={`w-2 h-2 ${aiDotColor} rounded-full ${aiDotPulse}`} />
          <span className="text-xs font-semibold" style={{ color: 'var(--text-primary)' }}>AI Engine</span>
        </div>
        {!connected || !aiStatus?.models?.length ? (
          <div className="text-xs" style={{ color: 'var(--text-muted)' }}>{!connected ? 'Offline' : 'No LLM'}</div>
        ) : (
          <select
            className="w-full text-xs rounded-lg px-2 py-1.5 outline-none"
            style={{
              background: 'var(--bg-inset)',
              color: 'var(--text-secondary)',
              border: '1px solid var(--border-subtle)',
            }}
            value={aiStatus?.activeModel || ''}
            onChange={(e) => setModel(e.target.value)}
          >
            {aiStatus.models.map((model) => (
              <option key={model.name} value={model.name}>{model.name}</option>
            ))}
          </select>
        )}
      </GlassCard>

      {/* Monitored Folders */}
      <GlassCard className="p-3">
        <div className="flex items-center gap-2 mb-2">
          <FolderOpen className="w-3.5 h-3.5" style={{ color: 'var(--accent-cyan)' }} />
          <span className="text-[10px] font-bold tracking-wider" style={{ color: 'var(--text-muted)' }}>MONITORED</span>
        </div>
        <div className="space-y-1.5">
          {(folders || []).slice(0, 6).map((folder, idx) => {
            const folderPath = typeof folder === 'string' ? folder : folder?.path || '';
            const folderName = folderPath.split(/[/\\]/).filter(Boolean).pop() || folderPath;
            return (
              <div key={folderPath || idx} className="flex items-center gap-2">
                <div className="w-1.5 h-1.5 rounded-full flex-shrink-0" style={{ background: '#00E5A0' }} />
                <span className="text-[11px] truncate" style={{ color: 'var(--text-secondary)' }}>{folderName}</span>
              </div>
            );
          })}
          {(folders || []).length > 6 && (
            <span className="text-[10px] pl-3.5" style={{ color: 'var(--text-muted)' }}>
              +{(folders || []).length - 6} more
            </span>
          )}
        </div>
      </GlassCard>
    </aside>
  );
}
