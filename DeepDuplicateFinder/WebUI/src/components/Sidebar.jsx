import { Terminal, Search, ScanLine, Trophy, BarChart3, Cpu, Settings, Zap, FolderOpen, TrendingUp } from 'lucide-react';
import GlassCard from './GlassCard';
import StatusBadge from './StatusBadge';
import DeepSearchLogo from './DeepSearchLogo';
import { useData } from '../DataContext';

const navSections = [
  {
    section: 'CORE',
    items: [
      { id: 'command-center', icon: Terminal, label: 'Command Center' },
      { id: 'search', icon: Search, label: 'Search' },
      { id: 'scan', icon: ScanLine, label: 'Scan Files' },
    ],
  },
  {
    section: 'AI',
    items: [
      { id: 'achievements', icon: Trophy, label: 'Achievements' },
      { id: 'insights', icon: BarChart3, label: 'Data Insights' },
    ],
  },
  {
    section: 'SYSTEM',
    items: [
      { id: 'scan-engine', icon: Cpu, label: 'Scan Engine' },
      { id: 'settings', icon: Settings, label: 'System Settings' },
    ],
  },
];

export default function Sidebar({ currentPage, onNavigate }) {
  const { profile, aiStatus, folders, setModel, connected } = useData();

  const displayName = profile?.title || 'DeepSearch User';
  const subtitle = `Level ${profile?.level || 1} \u2022 ${profile?.title || 'Explorer'}`;
  const xpText = `${profile?.totalXp || 0}/${profile?.nextLevelXp || 100}`;
  const progressPct = `${profile?.levelProgressPct || 0}%`;
  const streakText = `${profile?.currentStreak || 0} Day Streak`;
  const xpBadgeText = `+${profile?.totalXp || 0} XP`;

  const aiDotColor = connected && aiStatus?.activeModel ? 'bg-[#00E5A0]' : (connected ? 'bg-gray-500' : 'bg-red-500');
  const aiDotPulse = connected && aiStatus?.activeModel ? 'animate-pulse' : '';

  return (
    <aside className="w-[220px] h-screen bg-[#0C1018] border-r border-[rgba(42,53,85,0.6)] p-4 flex flex-col overflow-y-auto flex-shrink-0">
      {/* User Profile Card */}
      <GlassCard className="p-4 mb-6" hover>
        <div className="flex items-center gap-3 mb-3">
          <DeepSearchLogo size={44} />
          <div>
            <div className="text-[#F0F4FF] font-semibold text-sm">{displayName}</div>
            <div className="text-[#5E6B8A] text-xs">{subtitle}</div>
          </div>
        </div>

        {/* XP Progress */}
        <div className="flex items-center justify-between mb-1">
          <span className="text-[#5E6B8A] text-xs">XP Progress</span>
          <span className="text-[#5E6B8A] text-xs">{xpText}</span>
        </div>
        <div className="h-2 bg-[#141B2D] rounded-full mb-3">
          <div
            className="h-full bg-gradient-to-r from-[#00E5A0] to-[#00D4FF] rounded-full"
            style={{ width: progressPct }}
          />
        </div>

        {/* Streak Badges */}
        <div className="flex items-center gap-2">
          <StatusBadge variant="gold">
            <Zap className="w-3 h-3" />
            {streakText}
          </StatusBadge>
          <StatusBadge variant="success">{xpBadgeText}</StatusBadge>
        </div>
      </GlassCard>

      {/* Navigation Sections */}
      <nav className="flex-1 space-y-4">
        {navSections.map((section) => (
          <div key={section.section}>
            <div className="text-[#5E6B8A] text-xs font-bold mb-2 px-2">
              {section.section}
            </div>
            <div className="space-y-1">
              {section.items.map((item) => {
                const Icon = item.icon;
                const isActive = currentPage === item.id;
                return (
                  <button
                    key={item.id}
                    onClick={() => onNavigate(item.id)}
                    className={`w-full flex items-center gap-3 px-3 py-2.5 rounded-lg transition-all duration-200 ${
                      isActive
                        ? 'bg-gradient-to-r from-[rgba(0,212,255,0.15)] to-[rgba(0,229,160,0.15)] text-[#00D4FF] border border-[rgba(0,212,255,0.3)]'
                        : 'text-[#A8B4D0] hover:bg-[rgba(20,27,45,0.5)] hover:text-[#F0F4FF] border border-transparent'
                    }`}
                  >
                    <Icon className="w-4 h-4" />
                    <span className="text-sm">{item.label}</span>
                  </button>
                );
              })}
            </div>
          </div>
        ))}
      </nav>

      {/* AI Engine Card */}
      <GlassCard className="p-3 mb-4">
        <div className="flex items-center gap-2 mb-2">
          <div className={`w-2 h-2 ${aiDotColor} rounded-full ${aiDotPulse}`} />
          <span className="text-[#F0F4FF] text-xs font-semibold">AI Engine</span>
        </div>
        {!connected || !aiStatus?.models?.length ? (
          <div className="text-[#5E6B8A] text-xs">{!connected ? 'Offline' : 'No LLM'}</div>
        ) : (
          <select
            className="w-full bg-[#141B2D] text-[#A8B4D0] text-xs rounded-lg px-2 py-1.5 border border-[rgba(42,53,85,0.8)] outline-none"
            value={aiStatus?.activeModel || ''}
            onChange={(e) => setModel(e.target.value)}
          >
            {aiStatus.models.map((model) => (
              <option key={model.name} value={model.name}>{model.name}</option>
            ))}
          </select>
        )}
      </GlassCard>

      {/* Watched Folders Card */}
      <GlassCard className="p-3">
        <div className="flex items-center gap-2 mb-3">
          <FolderOpen className="w-4 h-4 text-[#00D4FF]" />
          <span className="text-[#F0F4FF] text-xs font-semibold">Watched Folders</span>
        </div>
        <div className="space-y-2">
          {(folders || []).map((folder, idx) => {
            const folderPath = typeof folder === 'string' ? folder : folder?.path || '';
            const folderName = folderPath.split(/[/\\]/).filter(Boolean).pop() || folderPath;
            const fileCount = typeof folder === 'object' ? folder?.fileCount : null;
            return (
              <div key={folderPath || idx} className="flex items-center justify-between">
                <span className="text-[#A8B4D0] text-xs">{folderName}</span>
                <div className="text-right">
                  {fileCount != null && <div className="text-[#F0F4FF] text-xs">{fileCount.toLocaleString()} files</div>}
                </div>
              </div>
            );
          })}
        </div>
        <button className="w-full flex items-center justify-center gap-1 mt-3 text-[#00D4FF] text-xs hover:text-[#00E5A0] transition-colors duration-200">
          <TrendingUp className="w-3 h-3" />
          View All
        </button>
      </GlassCard>
    </aside>
  );
}
