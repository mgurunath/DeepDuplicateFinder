import { useState } from 'react';
import GlassCard from '../components/GlassCard';
import Button from '../components/Button';
import Toggle from '../components/Toggle';
import StatusBadge from '../components/StatusBadge';
import { Settings, Cpu, Brain, Lock, Trophy } from 'lucide-react';
import { useData } from '../DataContext';

const tabs = [
  { id: 'general', label: 'General', icon: Settings },
  { id: 'scan-engine', label: 'Scan Engine', icon: Cpu },
  { id: 'ai-models', label: 'AI & Models', icon: Brain },
  { id: 'privacy', label: 'Privacy', icon: Lock },
  { id: 'gamification', label: 'Gamification', icon: Trophy },
];

const models = [
  { name: 'Mistral 7B', description: 'Fast general-purpose model', accuracy: '94.2%', latency: '42ms', status: 'ACTIVE' },
  { name: 'Llama 3 8B', description: 'High-accuracy model', accuracy: '96.8%', latency: '68ms', status: 'AVAILABLE' },
  { name: 'DeepSearch v2', description: 'Specialized perceptual similarity', accuracy: '98.4%', latency: '124ms', status: 'AVAILABLE' },
];

export default function SettingsPage() {
  const { settings, aiStatus, setCpu, setCourtesy, setHiddenFiles, setModel } = useData();

  const [activeTab, setActiveTab] = useState('scan-engine');
  const [autoResume, setAutoResume] = useState(true);
  const [deepScan, setDeepScan] = useState(false);
  const [stealthMode, setStealthMode] = useState(false);
  const [anonymousAnalytics, setAnonymousAnalytics] = useState(true);
  const [autoLockTimeout, setAutoLockTimeout] = useState('never');

  const cpuCap = settings?.cpuMaxPercent || 32;
  const courtesyMode = settings?.courtesyMode ?? true;

  const renderScanEngine = () => (
    <GlassCard className="p-6">
      <div className="flex items-center justify-between mb-6">
        <div>
          <h3 className="text-lg font-semibold text-[#F0F4FF]">CPU Usage Cap</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Limit system resources for background scanning</p>
        </div>
        <StatusBadge variant="success">+15.2GB Gain</StatusBadge>
      </div>

      <div className="mb-2">
        <div className="flex items-center justify-between mb-2">
          <span className="text-sm text-[#F0F4FF] font-semibold">{cpuCap}%</span>
        </div>
        <input
          type="range"
          min="0"
          max="100"
          value={cpuCap}
          onChange={(e) => setCpu(Number(e.target.value))}
          className="slider w-full h-2 bg-[#141B2D] rounded-lg appearance-none cursor-pointer"
        />
        <div className="flex items-center justify-between mt-2">
          <span className="text-xs text-[#5E6B8A]">Minimal</span>
          <span className="text-xs text-[#5E6B8A]">Balanced</span>
          <span className="text-xs text-[#5E6B8A]">Maximum</span>
        </div>
      </div>

      <div className="mt-6 space-y-3">
        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
          <div>
            <h4 className="text-sm font-semibold text-[#F0F4FF]">Courtesy Mode</h4>
            <p className="text-xs text-[#A8B4D0] mt-1">Reduce resource usage when other apps are active</p>
          </div>
          <Toggle enabled={courtesyMode} onToggle={() => setCourtesy({ enabled: !courtesyMode })} />
        </div>

        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
          <div>
            <h4 className="text-sm font-semibold text-[#F0F4FF]">Auto-Resume Scans</h4>
            <p className="text-xs text-[#A8B4D0] mt-1">Automatically resume interrupted scans on startup</p>
          </div>
          <Toggle enabled={autoResume} onToggle={() => setAutoResume(!autoResume)} />
        </div>

        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
          <div>
            <h4 className="text-sm font-semibold text-[#F0F4FF]">Deep Scan Mode</h4>
            <p className="text-xs text-[#A8B4D0] mt-1">Enable byte-level comparison for maximum accuracy</p>
          </div>
          <Toggle enabled={deepScan} onToggle={() => setDeepScan(!deepScan)} />
        </div>
      </div>
    </GlassCard>
  );

  const renderAIModels = () => {
    const liveModels = aiStatus?.models;
    const displayModels = liveModels && liveModels.length > 0
      ? liveModels.map((m) => ({
          name: m.name,
          description: `${m.source} - ${m.quantization || 'default'}`,
          isActive: m.name === aiStatus.activeModel,
        }))
      : models.map((m) => ({
          name: m.name,
          description: m.description,
          accuracy: m.accuracy,
          latency: m.latency,
          isActive: m.status === 'ACTIVE',
        }));

    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <h3 className="text-lg font-semibold text-[#F0F4FF]">Model Management</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Select and configure AI models</p>
          {aiStatus?.mode && (
            <p className="text-xs text-[#00D4FF] mt-2">Current mode: {aiStatus.mode}</p>
          )}
        </div>

        <div className="space-y-3">
          {displayModels.map((model) => (
            <div
              key={model.name}
              className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)]"
            >
              <div className="flex items-center justify-between mb-3">
                <div>
                  <h4 className="text-sm font-semibold text-[#F0F4FF]">{model.name}</h4>
                  <p className="text-xs text-[#A8B4D0] mt-1">{model.description}</p>
                </div>
                <StatusBadge variant={model.isActive ? 'success' : 'info'}>
                  {model.isActive ? 'ACTIVE' : 'AVAILABLE'}
                </StatusBadge>
              </div>
              {(model.accuracy || model.latency) && (
                <div className="flex items-center gap-6 mb-3">
                  {model.accuracy && (
                    <div>
                      <span className="text-xs text-[#5E6B8A]">Accuracy</span>
                      <p className="text-sm font-semibold text-[#F0F4FF]">{model.accuracy}</p>
                    </div>
                  )}
                  {model.latency && (
                    <div>
                      <span className="text-xs text-[#5E6B8A]">Latency</span>
                      <p className="text-sm font-semibold text-[#F0F4FF]">{model.latency}</p>
                    </div>
                  )}
                </div>
              )}
              <div className="flex items-center gap-2">
                {model.isActive ? (
                  <Button variant="success" size="sm">Active</Button>
                ) : (
                  <Button variant="secondary" size="sm" onClick={() => setModel(model.name)}>Activate</Button>
                )}
                <Button variant="secondary" size="sm">Configure</Button>
              </div>
            </div>
          ))}
        </div>
      </GlassCard>
    );
  };

  const renderPrivacy = () => (
    <GlassCard className="p-6">
      <div className="mb-6">
        <h3 className="text-lg font-semibold text-[#F0F4FF]">Privacy & Security</h3>
        <p className="text-sm text-[#A8B4D0] mt-1">Control data collection and security preferences</p>
      </div>

      <div className="space-y-3">
        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
          <div>
            <h4 className="text-sm font-semibold text-[#F0F4FF]">Stealth Mode</h4>
            <p className="text-xs text-[#A8B4D0] mt-1">Hide scanning activity from system tray and taskbar</p>
          </div>
          <Toggle enabled={stealthMode} onToggle={() => setStealthMode(!stealthMode)} />
        </div>

        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
          <div>
            <h4 className="text-sm font-semibold text-[#F0F4FF]">Anonymous Analytics</h4>
            <p className="text-xs text-[#A8B4D0] mt-1">Share anonymous usage data to improve the product</p>
          </div>
          <Toggle enabled={anonymousAnalytics} onToggle={() => setAnonymousAnalytics(!anonymousAnalytics)} />
        </div>

        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)]">
          <div className="flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Auto-Lock Timeout</h4>
              <p className="text-xs text-[#A8B4D0] mt-1">Automatically lock the application after inactivity</p>
            </div>
            <select
              value={autoLockTimeout}
              onChange={(e) => setAutoLockTimeout(e.target.value)}
              className="bg-[#141B2D] text-[#A8B4D0] text-sm rounded-lg px-3 py-2 border border-[rgba(42,53,85,0.8)] outline-none"
            >
              <option value="never">Never</option>
              <option value="5">5 min</option>
              <option value="15">15 min</option>
              <option value="30">30 min</option>
              <option value="60">1 hour</option>
            </select>
          </div>
        </div>

        <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] border-l-4 border-l-[rgba(244,63,94,0.3)] mt-6">
          <div className="flex items-center gap-2 mb-1">
            <Lock size={16} className="text-[#F43F5E]" />
            <h4 className="text-sm font-semibold text-[#F0F4FF]">Data Management</h4>
          </div>
          <p className="text-xs text-[#A8B4D0] mb-3">Clear all scan data, cached results, and analysis history</p>
          <Button variant="danger" size="sm">Clear All Data</Button>
        </div>
      </div>
    </GlassCard>
  );

  const renderGeneral = () => {
    if (!settings) {
      return renderPlaceholder('general');
    }
    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <h3 className="text-lg font-semibold text-[#F0F4FF]">General Settings</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Core application preferences</p>
        </div>

        <div className="space-y-3">
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Delete Mode</h4>
              <p className="text-xs text-[#A8B4D0] mt-1">How duplicate files are removed</p>
            </div>
            <StatusBadge variant="info">{settings.deleteMode || 'N/A'}</StatusBadge>
          </div>

          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Hidden Files</h4>
              <p className="text-xs text-[#A8B4D0] mt-1">Include hidden files and folders in scans</p>
            </div>
            <Toggle
              enabled={settings.includeHiddenFiles ?? false}
              onToggle={() => setHiddenFiles(!settings.includeHiddenFiles)}
            />
          </div>
        </div>
      </GlassCard>
    );
  };

  const renderPlaceholder = (tabId) => {
    const tab = tabs.find((t) => t.id === tabId);
    const Icon = tab?.icon || Settings;
    return (
      <GlassCard className="p-6">
        <div className="flex flex-col items-center justify-center py-16">
          <Icon size={48} className="text-[#5E6B8A] mb-4" />
          <p className="text-[#5E6B8A] text-sm">{tab?.label} settings coming soon...</p>
        </div>
      </GlassCard>
    );
  };

  const renderTabContent = () => {
    switch (activeTab) {
      case 'scan-engine':
        return renderScanEngine();
      case 'ai-models':
        return renderAIModels();
      case 'privacy':
        return renderPrivacy();
      case 'general':
        return renderGeneral();
      case 'gamification':
        return renderPlaceholder('gamification');
      default:
        return null;
    }
  };

  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* Header */}
      <div className="mb-6">
        <div className="flex items-center gap-3 mb-2">
          <Settings className="text-[#00D4FF]" size={28} />
          <h1 className="text-3xl font-bold text-[#F0F4FF]">System Settings</h1>
        </div>
        <p className="text-[#A8B4D0]">Configure scan engine, AI models, and system behavior</p>
      </div>

      {/* Tab bar */}
      <div className="flex border-b border-[rgba(42,53,85,0.6)] mb-6">
        {tabs.map((tab) => {
          const Icon = tab.icon;
          const isActive = activeTab === tab.id;
          return (
            <div
              key={tab.id}
              onClick={() => setActiveTab(tab.id)}
              className={`flex items-center gap-2 px-6 py-4 text-sm font-semibold transition-all cursor-pointer ${
                isActive
                  ? 'text-[#00D4FF] border-b-2 border-[#00D4FF]'
                  : 'text-[#A8B4D0] hover:text-[#F0F4FF]'
              }`}
            >
              <Icon size={16} />
              {tab.label}
            </div>
          );
        })}
      </div>

      {/* Tab content */}
      {renderTabContent()}
    </div>
  );
}
