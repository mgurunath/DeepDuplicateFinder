import { useState, useEffect, useCallback } from 'react';
import GlassCard from '../components/GlassCard';
import Button from '../components/Button';
import Toggle from '../components/Toggle';
import StatusBadge from '../components/StatusBadge';
import { Settings, Cpu, Brain, Lock, Trophy, Users, Database, FolderOpen, HardDrive, Power, Keyboard, CheckCircle2, Clock, AlertTriangle, XCircle, Timer, Loader2 as Loader } from 'lucide-react';
import { useData } from '../DataContext';
import { getProfiles, switchProfile, formatNumber, formatBytes, timeAgo, deferFolder, excludeFolder, includeFolder, getStartupSetting, setStartupSetting } from '../api';

const tabs = [
  { id: 'startup', label: 'Startup & Indexing', icon: Power },
  { id: 'general', label: 'General', icon: Settings },
  { id: 'scan-engine', label: 'Scan Engine', icon: Cpu },
  { id: 'ai-models', label: 'AI & Models', icon: Brain },
  { id: 'privacy', label: 'Privacy', icon: Lock },
  { id: 'profiles', label: 'Profiles', icon: Users },
  { id: 'indexing', label: 'Indexing Config', icon: Database },
  { id: 'smart-folders', label: 'Smart Folders', icon: FolderOpen },
  { id: 'storage', label: 'Storage', icon: HardDrive },
];

const models = [
  { name: 'Mistral 7B', description: 'Fast general-purpose model', accuracy: '94.2%', latency: '42ms', status: 'ACTIVE' },
  { name: 'Llama 3 8B', description: 'High-accuracy model', accuracy: '96.8%', latency: '68ms', status: 'AVAILABLE' },
  { name: 'DeepSearch v2', description: 'Specialized perceptual similarity', accuracy: '98.4%', latency: '124ms', status: 'AVAILABLE' },
];

export default function SettingsPage() {
  const {
    settings, aiStatus, setCpu, setCourtesy, setHiddenFiles, setModel,
    smartFolders, storageStatus, indexingConfig, loadIndexingConfig, profile,
    folderCoverage, coverageSummary,
  } = useData();

  const [activeTab, setActiveTab] = useState('startup');
  const [autoResume, setAutoResume] = useState(true);
  const [deepScan, setDeepScan] = useState(false);
  const [stealthMode, setStealthMode] = useState(false);
  const [anonymousAnalytics, setAnonymousAnalytics] = useState(true);
  const [autoLockTimeout, setAutoLockTimeout] = useState('never');

  // Startup toggle state
  const [startOnLogin, setStartOnLogin] = useState(true);
  const [startupLoaded, setStartupLoaded] = useState(false);

  // Profiles state — loaded lazily on tab select
  const [profiles, setProfiles] = useState(null);
  const [profilesLoading, setProfilesLoading] = useState(false);
  const [profilesError, setProfilesError] = useState(null);
  const [switchingProfileId, setSwitchingProfileId] = useState(null);

  // Indexing config loaded flag
  const [indexingLoaded, setIndexingLoaded] = useState(false);

  const cpuCap = settings?.cpuMaxPercent || 32;
  const courtesyMode = settings?.courtesyMode ?? true;

  // Load startup setting on mount
  useEffect(() => {
    getStartupSetting()
      .then(data => { setStartOnLogin(data?.enabled ?? true); setStartupLoaded(true); })
      .catch(() => setStartupLoaded(true));
  }, []);

  const handleStartupToggle = useCallback(async () => {
    const newValue = !startOnLogin;
    setStartOnLogin(newValue);
    try { await setStartupSetting(newValue); }
    catch { setStartOnLogin(!newValue); /* revert on failure */ }
  }, [startOnLogin]);

  // Lazy loading for profiles
  const loadProfiles = useCallback(async () => {
    setProfilesLoading(true);
    setProfilesError(null);
    try {
      const data = await getProfiles();
      setProfiles(data || []);
    } catch (err) {
      setProfilesError(err.message || 'Failed to load profiles');
      setProfiles([]);
    } finally {
      setProfilesLoading(false);
    }
  }, []);

  // Handle tab change with lazy loading
  const handleTabChange = useCallback((tabId) => {
    setActiveTab(tabId);
    if (tabId === 'profiles' && profiles === null) {
      loadProfiles();
    }
    if (tabId === 'indexing' && !indexingLoaded) {
      loadIndexingConfig();
      setIndexingLoaded(true);
    }
  }, [profiles, indexingLoaded, loadProfiles, loadIndexingConfig]);

  const handleSwitchProfile = useCallback(async (profileId) => {
    setSwitchingProfileId(profileId);
    try {
      await switchProfile(profileId);
      await loadProfiles();
    } catch {
      // Reload to reflect any partial state
      await loadProfiles();
    } finally {
      setSwitchingProfileId(null);
    }
  }, [loadProfiles]);

  /* ───────── Scan Engine ───────── */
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

  /* ───────── AI & Models ───────── */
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

  /* ───────── Privacy ───────── */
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

  /* ───────── General ───────── */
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

  /* ───────── Profiles (NEW) ───────── */
  const renderProfiles = () => {
    if (profilesLoading) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <div className="w-8 h-8 border-2 border-[#00D4FF] border-t-transparent rounded-full animate-spin mb-4" />
            <p className="text-sm text-[#A8B4D0]">Loading profiles...</p>
          </div>
        </GlassCard>
      );
    }

    if (profilesError) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <Users size={48} className="text-[#5E6B8A] mb-4" />
            <p className="text-sm text-[#F43F5E] mb-3">{profilesError}</p>
            <Button variant="secondary" size="sm" onClick={loadProfiles}>Retry</Button>
          </div>
        </GlassCard>
      );
    }

    if (!profiles || profiles.length === 0) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <Users size={48} className="text-[#5E6B8A] mb-4" />
            <p className="text-[#5E6B8A] text-sm mb-1">No profiles found</p>
            <p className="text-xs text-[#5E6B8A]">Profiles allow you to maintain separate scan configurations</p>
          </div>
        </GlassCard>
      );
    }

    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <h3 className="text-lg font-semibold text-[#F0F4FF]">User Profiles</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Switch between scan profiles and configurations</p>
        </div>

        <div className="space-y-3">
          {profiles.map((p) => {
            const isActive = p.isActive || p.active;
            const isSwitching = switchingProfileId === (p.id || p.profileId);
            return (
              <div
                key={p.id || p.profileId || p.name}
                className={`bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border ${
                  isActive
                    ? 'border-[rgba(16,185,129,0.4)] border-l-4 border-l-[#10B981]'
                    : 'border-[rgba(42,53,85,0.6)]'
                } flex items-center justify-between`}
              >
                <div className="flex items-center gap-3">
                  <div className={`w-10 h-10 rounded-full flex items-center justify-center text-sm font-bold ${
                    isActive
                      ? 'bg-[rgba(16,185,129,0.15)] text-[#10B981]'
                      : 'bg-[rgba(59,130,246,0.15)] text-[#3B82F6]'
                  }`}>
                    {(p.name || 'P').charAt(0).toUpperCase()}
                  </div>
                  <div>
                    <h4 className="text-sm font-semibold text-[#F0F4FF]">{p.name || `Profile ${p.id || p.profileId}`}</h4>
                    {p.description && (
                      <p className="text-xs text-[#A8B4D0] mt-0.5">{p.description}</p>
                    )}
                  </div>
                </div>
                <div className="flex items-center gap-2">
                  {isActive ? (
                    <StatusBadge variant="success">Active</StatusBadge>
                  ) : (
                    <Button
                      variant="secondary"
                      size="sm"
                      disabled={isSwitching}
                      onClick={() => handleSwitchProfile(p.id || p.profileId)}
                    >
                      {isSwitching ? 'Switching...' : 'Switch'}
                    </Button>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      </GlassCard>
    );
  };

  /* ───────── Indexing (NEW) ───────── */
  const renderIndexing = () => {
    if (!indexingConfig) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <Database size={48} className="text-[#5E6B8A] mb-4" />
            <p className="text-[#5E6B8A] text-sm">No indexing configuration available</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Indexing settings will appear once configured</p>
          </div>
        </GlassCard>
      );
    }

    const maxBandwidth = indexingConfig.maxIoBandwidth ?? indexingConfig.maxIOBandwidth ?? indexingConfig.maxBandwidth;
    const schedule = indexingConfig.scanSchedule ?? indexingConfig.schedule;
    const pauseOnBattery = indexingConfig.pauseOnBattery ?? indexingConfig.pauseWhenOnBattery;

    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <h3 className="text-lg font-semibold text-[#F0F4FF]">Indexing Configuration</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Current indexing engine parameters (read-only)</p>
        </div>

        <div className="space-y-3">
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Max I/O Bandwidth</h4>
              <p className="text-xs text-[#A8B4D0] mt-1">Upper limit for disk read/write throughput during indexing</p>
            </div>
            <StatusBadge variant="info">
              {maxBandwidth != null ? `${maxBandwidth} MB/s` : 'Unlimited'}
            </StatusBadge>
          </div>

          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Scan Schedule</h4>
              <p className="text-xs text-[#A8B4D0] mt-1">When automatic indexing runs are scheduled</p>
            </div>
            <StatusBadge variant="purple">
              {schedule || 'Not Scheduled'}
            </StatusBadge>
          </div>

          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Pause on Battery</h4>
              <p className="text-xs text-[#A8B4D0] mt-1">Pause indexing when the device is running on battery power</p>
            </div>
            <StatusBadge variant={pauseOnBattery ? 'success' : 'warning'}>
              {pauseOnBattery ? 'Enabled' : 'Disabled'}
            </StatusBadge>
          </div>

          {/* Show any additional config fields dynamically */}
          {indexingConfig.threads != null && (
            <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
              <div>
                <h4 className="text-sm font-semibold text-[#F0F4FF]">Worker Threads</h4>
                <p className="text-xs text-[#A8B4D0] mt-1">Number of parallel indexing threads</p>
              </div>
              <StatusBadge variant="info">{indexingConfig.threads}</StatusBadge>
            </div>
          )}

          {indexingConfig.priority != null && (
            <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] flex items-center justify-between">
              <div>
                <h4 className="text-sm font-semibold text-[#F0F4FF]">Process Priority</h4>
                <p className="text-xs text-[#A8B4D0] mt-1">OS scheduling priority for the indexing process</p>
              </div>
              <StatusBadge variant="info">{indexingConfig.priority}</StatusBadge>
            </div>
          )}
        </div>
      </GlassCard>
    );
  };

  /* ───────── Smart Folders (NEW) ───────── */
  const renderSmartFolders = () => {
    if (!smartFolders || smartFolders.length === 0) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <FolderOpen size={48} className="text-[#5E6B8A] mb-4" />
            <p className="text-[#5E6B8A] text-sm">No smart folders configured</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Smart folders automatically group files matching specific queries</p>
          </div>
        </GlassCard>
      );
    }

    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <div className="flex items-center justify-between">
            <div>
              <h3 className="text-lg font-semibold text-[#F0F4FF]">Smart Folders</h3>
              <p className="text-sm text-[#A8B4D0] mt-1">Dynamic folders based on saved queries and filters</p>
            </div>
            <StatusBadge variant="info">{smartFolders.length} folder{smartFolders.length !== 1 ? 's' : ''}</StatusBadge>
          </div>
        </div>

        <div className="space-y-3">
          {smartFolders.map((folder, idx) => (
            <div
              key={folder.id || folder.name || idx}
              className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)]"
            >
              <div className="flex items-center justify-between mb-2">
                <div className="flex items-center gap-3">
                  <div className="w-9 h-9 rounded-lg bg-[rgba(99,102,241,0.15)] flex items-center justify-center">
                    <FolderOpen size={18} className="text-[#6366F1]" />
                  </div>
                  <div>
                    <h4 className="text-sm font-semibold text-[#F0F4FF]">{folder.name || `Smart Folder ${idx + 1}`}</h4>
                    {folder.query && (
                      <p className="text-xs text-[#A8B4D0] mt-0.5 font-mono">
                        {folder.query}
                      </p>
                    )}
                  </div>
                </div>
                {folder.fileCount != null && (
                  <StatusBadge variant="info">
                    {folder.fileCount.toLocaleString()} file{folder.fileCount !== 1 ? 's' : ''}
                  </StatusBadge>
                )}
              </div>
              {folder.description && (
                <p className="text-xs text-[#5E6B8A] mt-2 ml-12">{folder.description}</p>
              )}
              {folder.path && (
                <p className="text-xs text-[#5E6B8A] mt-1 ml-12 font-mono truncate">{folder.path}</p>
              )}
            </div>
          ))}
        </div>
      </GlassCard>
    );
  };

  /* ───────── Storage (NEW) ───────── */
  const renderStorage = () => {
    const drives = storageStatus?.drives || storageStatus?.volumes || (Array.isArray(storageStatus) ? storageStatus : null);

    if (!storageStatus && !drives) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <HardDrive size={48} className="text-[#5E6B8A] mb-4" />
            <p className="text-[#5E6B8A] text-sm">No storage information available</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Drive statistics will appear once scanning begins</p>
          </div>
        </GlassCard>
      );
    }

    // If storageStatus is an object without drives array, show as single entry
    const driveList = drives || [storageStatus];

    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <h3 className="text-lg font-semibold text-[#F0F4FF]">Storage Drives</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Disk usage and capacity for monitored drives</p>
        </div>

        <div className="space-y-4">
          {driveList.map((drive, idx) => {
            const total = drive.totalBytes ?? drive.total ?? drive.totalSpace ?? 0;
            const used = drive.usedBytes ?? drive.used ?? drive.usedSpace ?? 0;
            const free = drive.freeBytes ?? drive.free ?? drive.freeSpace ?? (total - used);
            const minFree = drive.minFreeSpace ?? drive.minFreeBytes ?? drive.minFreeFloor ?? null;
            const pct = total > 0 ? Math.round((used / total) * 100) : 0;

            const formatSize = (bytes) => {
              if (!bytes || bytes === 0) return '0 B';
              const k = 1024;
              const sizes = ['B', 'KB', 'MB', 'GB', 'TB'];
              const i = Math.floor(Math.log(bytes) / Math.log(k));
              return parseFloat((bytes / Math.pow(k, i)).toFixed(1)) + ' ' + sizes[i];
            };

            // Color based on usage
            let barColor = '#10B981'; // green
            if (pct > 80) barColor = '#F43F5E'; // red
            else if (pct > 60) barColor = '#F59E0B'; // amber

            return (
              <div
                key={drive.id || drive.path || drive.letter || drive.mountPoint || idx}
                className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)]"
              >
                <div className="flex items-center justify-between mb-3">
                  <div className="flex items-center gap-3">
                    <div className="w-9 h-9 rounded-lg bg-[rgba(59,130,246,0.15)] flex items-center justify-center">
                      <HardDrive size={18} className="text-[#3B82F6]" />
                    </div>
                    <div>
                      <h4 className="text-sm font-semibold text-[#F0F4FF]">
                        {drive.name || drive.label || drive.letter || drive.mountPoint || drive.path || `Drive ${idx + 1}`}
                      </h4>
                      {(drive.path || drive.mountPoint) && drive.name && (
                        <p className="text-xs text-[#A8B4D0] font-mono">{drive.path || drive.mountPoint}</p>
                      )}
                    </div>
                  </div>
                  <StatusBadge variant={pct > 80 ? 'critical' : pct > 60 ? 'warning' : 'success'}>
                    {pct}% Used
                  </StatusBadge>
                </div>

                {/* Progress bar */}
                <div className="mb-3">
                  <div className="w-full h-2.5 bg-[#141B2D] rounded-full overflow-hidden">
                    <div
                      className="h-full rounded-full transition-all duration-500"
                      style={{
                        width: `${pct}%`,
                        backgroundColor: barColor,
                      }}
                    />
                  </div>
                </div>

                {/* Stats row */}
                <div className="flex items-center gap-6">
                  <div>
                    <span className="text-xs text-[#5E6B8A]">Total</span>
                    <p className="text-sm font-semibold text-[#F0F4FF]">{formatSize(total)}</p>
                  </div>
                  <div>
                    <span className="text-xs text-[#5E6B8A]">Used</span>
                    <p className="text-sm font-semibold text-[#F0F4FF]">{formatSize(used)}</p>
                  </div>
                  <div>
                    <span className="text-xs text-[#5E6B8A]">Free</span>
                    <p className="text-sm font-semibold text-[#F0F4FF]">{formatSize(free)}</p>
                  </div>
                  {minFree != null && (
                    <div>
                      <span className="text-xs text-[#5E6B8A]">Min Free Floor</span>
                      <p className="text-sm font-semibold text-[#F59E0B]">{formatSize(minFree)}</p>
                    </div>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      </GlassCard>
    );
  };

  /* ───────── Gamification (ENHANCED) ───────── */
  const renderGamification = () => {
    if (!profile) {
      return (
        <GlassCard className="p-6">
          <div className="flex flex-col items-center justify-center py-16">
            <Trophy size={48} className="text-[#5E6B8A] mb-4" />
            <p className="text-[#5E6B8A] text-sm">No gamification data available</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Complete scans to start earning XP and achievements</p>
          </div>
        </GlassCard>
      );
    }

    const level = profile.level ?? 1;
    const xp = profile.xp ?? profile.totalXp ?? 0;
    const xpNext = profile.xpToNextLevel ?? profile.nextLevelXp ?? 1000;
    const streak = profile.streak ?? profile.currentStreak ?? 0;
    const totalScans = profile.totalScans ?? profile.scansCompleted ?? 0;
    const xpPct = xpNext > 0 ? Math.min(Math.round((xp / xpNext) * 100), 100) : 0;

    return (
      <GlassCard className="p-6">
        <div className="mb-6">
          <h3 className="text-lg font-semibold text-[#F0F4FF]">Gamification Profile</h3>
          <p className="text-sm text-[#A8B4D0] mt-1">Your scanning achievements and progress</p>
        </div>

        {/* Level and XP hero section */}
        <div className="bg-[rgba(20,27,45,0.5)] p-5 rounded-xl border border-[rgba(42,53,85,0.6)] mb-4">
          <div className="flex items-center justify-between mb-4">
            <div className="flex items-center gap-4">
              <div className="w-14 h-14 rounded-full bg-gradient-to-br from-[#F59E0B] to-[#D97706] flex items-center justify-center shadow-[0_0_20px_rgba(245,158,11,0.3)]">
                <span className="text-xl font-bold text-white">{level}</span>
              </div>
              <div>
                <h4 className="text-lg font-bold text-[#F0F4FF]">Level {level}</h4>
                <p className="text-xs text-[#A8B4D0]">{xp.toLocaleString()} / {xpNext.toLocaleString()} XP</p>
              </div>
            </div>
            <StatusBadge variant="gold">
              <Trophy size={12} />
              Level {level}
            </StatusBadge>
          </div>

          {/* XP progress bar */}
          <div className="w-full h-3 bg-[#141B2D] rounded-full overflow-hidden">
            <div
              className="h-full rounded-full transition-all duration-700 bg-gradient-to-r from-[#F59E0B] to-[#D97706]"
              style={{ width: `${xpPct}%` }}
            />
          </div>
          <p className="text-xs text-[#5E6B8A] mt-2 text-right">{xpPct}% to Level {level + 1}</p>
        </div>

        {/* Stats grid */}
        <div className="grid grid-cols-2 gap-3">
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] text-center">
            <p className="text-2xl font-bold text-[#00D4FF]">{xp.toLocaleString()}</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Total XP</p>
          </div>

          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] text-center">
            <p className="text-2xl font-bold text-[#10B981]">{totalScans.toLocaleString()}</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Total Scans</p>
          </div>

          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] text-center">
            <div className="flex items-center justify-center gap-1">
              <p className="text-2xl font-bold text-[#F59E0B]">{streak}</p>
            </div>
            <p className="text-xs text-[#5E6B8A] mt-1">Day Streak</p>
          </div>

          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] text-center">
            <p className="text-2xl font-bold text-[#6366F1]">{level}</p>
            <p className="text-xs text-[#5E6B8A] mt-1">Current Level</p>
          </div>
        </div>

        {/* Additional profile fields if available */}
        {(profile.rank || profile.title || profile.badge) && (
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl border border-[rgba(42,53,85,0.6)] mt-4 flex items-center justify-between">
            <div>
              <h4 className="text-sm font-semibold text-[#F0F4FF]">Rank</h4>
              <p className="text-xs text-[#A8B4D0] mt-0.5">Your current standing</p>
            </div>
            <StatusBadge variant="purple">{profile.rank || profile.title || profile.badge}</StatusBadge>
          </div>
        )}
      </GlassCard>
    );
  };

  /* ───────── Startup & Indexing (NEW — coverage-first) ───────── */
  const renderStartup = () => {
    const folders = folderCoverage || [];
    const cov = coverageSummary || {};
    const autoDiscovered = folders.filter(f => f.source === 'auto');
    const manualFolders = folders.filter(f => f.source === 'manual' || f.source === undefined);

    const statusConfig = {
      monitored:  { label: 'Monitored',  color: '#00E5A0', Icon: CheckCircle2 },
      cataloging: { label: 'Cataloging', color: '#00D4FF', Icon: Loader },
      hashing:    { label: 'Hashing',    color: '#00D4FF', Icon: Loader },
      pending:    { label: 'Pending',    color: '#5E6B8A', Icon: Timer },
      deferred:   { label: 'Deferred',   color: '#F59E0B', Icon: Timer },
      excluded:   { label: 'Excluded',   color: '#A8B4D0', Icon: XCircle },
      error:      { label: 'Error',      color: '#F43F5E', Icon: AlertTriangle },
    };

    const handleDefer = async (path) => {
      try { await deferFolder(path); } catch { /* silently handle */ }
    };
    const handleExclude = async (path) => {
      try { await excludeFolder(path); } catch { /* silently handle */ }
    };
    const handleInclude = async (path) => {
      try { await includeFolder(path); } catch { /* silently handle */ }
    };

    return (
      <div className="space-y-6">
        {/* Auto-discovered folders info */}
        {autoDiscovered.length > 0 && (
          <GlassCard className="p-5">
            <h3 className="text-sm font-semibold mb-2" style={{ color: 'var(--text-primary)' }}>
              Auto-Discovered Folders
            </h3>
            <p className="text-xs mb-3" style={{ color: 'var(--text-muted)' }}>
              DeepSearch automatically discovered these user profile folders for indexing.
            </p>
            <div className="flex flex-wrap gap-2">
              {autoDiscovered.map(f => {
                const name = (f.displayName || f.path || '').split(/[/\\]/).filter(Boolean).pop();
                return (
                  <span
                    key={f.path}
                    className="text-xs px-2.5 py-1 rounded-full"
                    style={{ background: 'rgba(0,212,255,0.1)', color: '#00D4FF', border: '1px solid rgba(0,212,255,0.2)' }}
                  >
                    {name}
                  </span>
                );
              })}
            </div>
          </GlassCard>
        )}

        {/* System settings */}
        <GlassCard className="p-5">
          <h3 className="text-sm font-semibold mb-4" style={{ color: 'var(--text-primary)' }}>System</h3>
          <div className="space-y-3">
            <div className="flex items-center justify-between p-3 rounded-lg" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>
              <div className="flex items-center gap-3">
                <Power className="w-4 h-4" style={{ color: 'var(--accent-cyan)' }} />
                <div>
                  <span className="text-sm font-medium" style={{ color: 'var(--text-primary)' }}>Start DeepSearch on login</span>
                  <p className="text-[10px]" style={{ color: 'var(--text-muted)' }}>Launch in background when you sign in to Windows</p>
                </div>
              </div>
              <Toggle enabled={startOnLogin} onToggle={handleStartupToggle} />
            </div>

            <div className="flex items-center justify-between p-3 rounded-lg" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>
              <div className="flex items-center gap-3">
                <Keyboard className="w-4 h-4" style={{ color: 'var(--accent-cyan)' }} />
                <div>
                  <span className="text-sm font-medium" style={{ color: 'var(--text-primary)' }}>Global Hotkey</span>
                  <p className="text-[10px]" style={{ color: 'var(--text-muted)' }}>Press to open search overlay</p>
                </div>
              </div>
              <span className="text-xs font-mono px-2 py-1 rounded" style={{ background: 'var(--bg-elevated)', color: 'var(--text-secondary)', border: '1px solid var(--border-subtle)' }}>
                Ctrl+Shift+Space
              </span>
            </div>
          </div>
        </GlassCard>

        {/* Folder Coverage Table */}
        <GlassCard className="p-5">
          <div className="flex items-center justify-between mb-4">
            <h3 className="text-sm font-semibold" style={{ color: 'var(--text-primary)' }}>
              Folder Coverage
            </h3>
            {cov.totalFolders > 0 && (
              <span className="text-xs" style={{ color: 'var(--text-muted)' }}>
                {cov.monitoredCount || 0}/{cov.totalFolders} fully indexed
              </span>
            )}
          </div>

          {folders.length === 0 ? (
            <div className="text-center py-8">
              <FolderOpen className="w-8 h-8 mx-auto mb-2" style={{ color: 'var(--text-muted)', opacity: 0.4 }} />
              <p className="text-xs" style={{ color: 'var(--text-muted)' }}>
                No folders configured yet. They will appear once auto-discovery runs.
              </p>
            </div>
          ) : (
            <div className="space-y-2">
              {folders.map(folder => {
                const sc = statusConfig[folder.status] || statusConfig.pending;
                const StatusIcon = sc.Icon;
                const name = (folder.displayName || folder.path || '').split(/[/\\]/).filter(Boolean).pop() || folder.path;
                const isActive = ['cataloging', 'hashing'].includes(folder.status);
                const pct = folder.filesTotal > 0 ? Math.round((folder.filesIndexed / folder.filesTotal) * 100) : 0;

                return (
                  <div
                    key={folder.path || folder.id}
                    className="flex items-center gap-3 p-3 rounded-lg"
                    style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}
                  >
                    <StatusIcon
                      className={`w-4 h-4 flex-shrink-0 ${isActive ? 'animate-spin' : ''}`}
                      style={{ color: sc.color }}
                    />
                    <div className="flex-1 min-w-0">
                      <div className="flex items-center gap-2">
                        <span className="text-sm font-medium truncate" style={{ color: 'var(--text-primary)' }}>{name}</span>
                        <span className="text-[9px] px-1.5 py-0.5 rounded-full flex-shrink-0" style={{ background: `${sc.color}15`, color: sc.color }}>
                          {sc.label}
                        </span>
                        {folder.source && (
                          <span className="text-[9px] px-1.5 py-0.5 rounded-full flex-shrink-0" style={{ background: 'var(--bg-elevated)', color: 'var(--text-muted)' }}>
                            {folder.source}
                          </span>
                        )}
                      </div>
                      {isActive && folder.filesTotal > 0 && (
                        <div className="flex items-center gap-2 mt-1">
                          <div className="flex-1 h-1 rounded-full" style={{ background: 'var(--bg-elevated)' }}>
                            <div className="h-full rounded-full" style={{ width: `${pct}%`, background: sc.color }} />
                          </div>
                          <span className="text-[10px] font-mono" style={{ color: 'var(--text-muted)' }}>{pct}%</span>
                        </div>
                      )}
                      <p className="text-[10px] truncate mt-0.5" style={{ color: 'var(--text-muted)' }}>
                        {folder.path}
                      </p>
                    </div>
                    <div className="flex items-center gap-1.5 flex-shrink-0">
                      {folder.filesTotal > 0 && (
                        <span className="text-[10px] font-mono" style={{ color: 'var(--text-secondary)' }}>
                          {formatNumber(folder.filesIndexed || 0)} files
                        </span>
                      )}
                      {/* Actions */}
                      {folder.status !== 'excluded' && folder.status !== 'deferred' && folder.status !== 'monitored' && (
                        <button
                          onClick={() => handleDefer(folder.path)}
                          className="text-[10px] px-2 py-0.5 rounded transition-colors"
                          style={{ color: '#F59E0B', background: 'rgba(245,158,11,0.1)' }}
                          title="Defer indexing"
                        >
                          Defer
                        </button>
                      )}
                      {folder.status === 'deferred' && (
                        <button
                          onClick={() => handleInclude(folder.path)}
                          className="text-[10px] px-2 py-0.5 rounded transition-colors"
                          style={{ color: '#00E5A0', background: 'rgba(0,229,160,0.1)' }}
                          title="Re-include in indexing"
                        >
                          Include
                        </button>
                      )}
                      {folder.status !== 'excluded' && (
                        <button
                          onClick={() => handleExclude(folder.path)}
                          className="text-[10px] px-2 py-0.5 rounded transition-colors"
                          style={{ color: '#F43F5E', background: 'rgba(244,63,94,0.1)' }}
                          title="Exclude from indexing"
                        >
                          Exclude
                        </button>
                      )}
                      {folder.status === 'excluded' && (
                        <button
                          onClick={() => handleInclude(folder.path)}
                          className="text-[10px] px-2 py-0.5 rounded transition-colors"
                          style={{ color: '#00E5A0', background: 'rgba(0,229,160,0.1)' }}
                          title="Re-include in indexing"
                        >
                          Include
                        </button>
                      )}
                    </div>
                  </div>
                );
              })}
            </div>
          )}
        </GlassCard>
      </div>
    );
  };

  /* ───────── Placeholder (kept for any future tabs) ───────── */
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

  /* ───────── Tab Router ───────── */
  const renderTabContent = () => {
    switch (activeTab) {
      case 'startup':
        return renderStartup();
      case 'scan-engine':
        return renderScanEngine();
      case 'ai-models':
        return renderAIModels();
      case 'privacy':
        return renderPrivacy();
      case 'general':
        return renderGeneral();
      case 'profiles':
        return renderProfiles();
      case 'indexing':
        return renderIndexing();
      case 'smart-folders':
        return renderSmartFolders();
      case 'storage':
        return renderStorage();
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
      <div className="flex overflow-x-auto border-b border-[rgba(42,53,85,0.6)] mb-6">
        {tabs.map((tab) => {
          const Icon = tab.icon;
          const isActive = activeTab === tab.id;
          return (
            <div
              key={tab.id}
              onClick={() => handleTabChange(tab.id)}
              className={`flex items-center gap-2 px-6 py-4 text-sm font-semibold transition-all cursor-pointer whitespace-nowrap ${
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
