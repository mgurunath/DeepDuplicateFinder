import { useState, useEffect, useCallback, useRef } from 'react';
import { Activity, Eye, EyeOff, FolderPlus, FolderMinus, FileText, RefreshCw, Plus } from 'lucide-react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import Button from '../components/Button';
import { useData } from '../DataContext';
import { getWatcherStatus, formatNumber, timeAgo } from '../api';

const eventColors = {
  Created: '#00E5A0',
  Changed: '#3B82F6',
  Renamed: '#7B61FF',
  Deleted: '#F43F5E',
};

const eventBadgeVariant = {
  Created: 'success',
  Changed: 'info',
  Renamed: 'purple',
  Deleted: 'critical',
};

export default function FileMonitor() {
  const { folders, addFolder, removeFolder } = useData();

  const [watcherData, setWatcherData] = useState(null);
  const [watcherError, setWatcherError] = useState(false);
  const [loading, setLoading] = useState(true);
  const [newFolderPath, setNewFolderPath] = useState('');
  const [addingFolder, setAddingFolder] = useState(false);

  const pollRef = useRef(null);
  const mountedRef = useRef(true);

  const fetchWatcher = useCallback(async () => {
    try {
      const data = await getWatcherStatus();
      if (mountedRef.current) {
        setWatcherData(data);
        setWatcherError(false);
        setLoading(false);
      }
    } catch {
      if (mountedRef.current) {
        setWatcherError(true);
        setLoading(false);
      }
    }
  }, []);

  /* ── Polling on mount, clear on unmount ── */
  useEffect(() => {
    mountedRef.current = true;
    fetchWatcher();
    pollRef.current = setInterval(fetchWatcher, 5000);
    return () => {
      mountedRef.current = false;
      clearInterval(pollRef.current);
    };
  }, [fetchWatcher]);

  /* ── Derived watcher state ── */
  const isWatching = watcherData?.isWatching ?? watcherData?.active ?? false;
  const watchedRoots = watcherData?.watchedRoots ?? watcherData?.roots ?? [];
  const queueDepth = watcherData?.queueDepth ?? watcherData?.queue ?? null;
  const recentEvents = watcherData?.recentEvents ?? watcherData?.events ?? [];
  const eventCounts = watcherData?.eventCounts ?? watcherData?.counts ?? null;

  /* ── Add folder handler ── */
  const handleAddFolder = async () => {
    const trimmed = newFolderPath.trim();
    if (!trimmed) return;
    setAddingFolder(true);
    try {
      await addFolder(trimmed);
      setNewFolderPath('');
    } catch {
      // silently handle
    } finally {
      setAddingFolder(false);
    }
  };

  const handleKeyDown = (e) => {
    if (e.key === 'Enter') handleAddFolder();
  };

  /* ── Event statistics for bar chart ── */
  const eventTypes = ['Created', 'Changed', 'Renamed', 'Deleted'];
  const chartCounts = eventTypes.map(t => ({
    type: t,
    count: eventCounts?.[t] ?? eventCounts?.[t.toLowerCase()] ?? 0,
    color: eventColors[t],
  }));
  const maxCount = Math.max(...chartCounts.map(c => c.count), 1);

  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* ─── Header ────────────────────────────────────────────── */}
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-[#F0F4FF] flex items-center gap-3">
          <Activity className="w-8 h-8" />
          File Monitor
        </h1>
        <p className="text-[#A8B4D0] mt-1">
          Real-time file system watcher and event dashboard
        </p>
      </div>

      {/* ─── Backend Unavailable Banner ─────────────────────────── */}
      {watcherError && !loading && (
        <GlassCard className="p-5 mb-6" glass="strong">
          <div className="flex items-center gap-4">
            <div
              className="w-12 h-12 rounded-xl flex items-center justify-center flex-shrink-0"
              style={{ background: 'rgba(245,158,11,0.12)' }}
            >
              <EyeOff className="w-6 h-6 text-[#F59E0B]" />
            </div>
            <div className="flex-1">
              <h3 className="text-[#F0F4FF] font-bold text-base">
                Backend watcher endpoint not yet available
              </h3>
              <p className="text-[#A8B4D0] text-sm mt-1">
                The real-time file watcher API has not been implemented on the server yet.
                When available, this page will show live file system events including creations,
                modifications, renames, and deletions across all watched folders, with event
                statistics and queue depth monitoring.
              </p>
              <p className="text-[#5E6B8A] text-xs mt-2">
                Polling every 5 seconds — will connect automatically when the endpoint becomes available.
              </p>
            </div>
            <button
              onClick={fetchWatcher}
              className="flex items-center gap-1.5 px-3 py-2 rounded-lg text-xs font-semibold transition-all cursor-pointer"
              style={{
                background: 'rgba(0,212,255,0.1)',
                color: '#00D4FF',
                border: '1px solid rgba(0,212,255,0.2)',
              }}
            >
              <RefreshCw className="w-3.5 h-3.5" />
              Retry
            </button>
          </div>
        </GlassCard>
      )}

      {/* ─── Watcher Status ────────────────────────────────────── */}
      {!watcherError && (
        <GlassCard className="p-5 mb-6">
          <div className="flex items-center justify-between">
            <div className="flex items-center gap-4">
              {/* Status dot */}
              <div className="relative">
                <div
                  className="w-4 h-4 rounded-full"
                  style={{
                    backgroundColor: isWatching ? '#00E5A0' : '#F43F5E',
                    boxShadow: isWatching
                      ? '0 0 12px rgba(0,229,160,0.5)'
                      : '0 0 12px rgba(244,63,94,0.5)',
                  }}
                />
                {isWatching && (
                  <div
                    className="absolute inset-0 w-4 h-4 rounded-full animate-ping"
                    style={{ backgroundColor: '#00E5A0', opacity: 0.3 }}
                  />
                )}
              </div>

              <div>
                <div className="flex items-center gap-2">
                  <span className="text-[#F0F4FF] font-bold text-lg">
                    {isWatching ? 'Watching' : 'Inactive'}
                  </span>
                  <StatusBadge variant={isWatching ? 'success' : 'critical'}>
                    {isWatching ? 'Active' : 'Stopped'}
                  </StatusBadge>
                </div>
                <p className="text-[#5E6B8A] text-xs mt-0.5">
                  {watchedRoots.length > 0
                    ? `${watchedRoots.length} watched root${watchedRoots.length !== 1 ? 's' : ''}`
                    : 'No roots being watched'}
                </p>
              </div>
            </div>

            {/* Queue depth gauge */}
            {queueDepth != null && (
              <div className="text-right">
                <div className="text-xs text-[#5E6B8A] font-bold tracking-widest mb-1">
                  QUEUE DEPTH
                </div>
                <div className="flex items-center gap-2">
                  <div className="w-24 h-2 bg-[#141B2D] rounded-full overflow-hidden">
                    <div
                      className="h-full rounded-full transition-all duration-500"
                      style={{
                        width: `${Math.min(100, queueDepth)}%`,
                        backgroundColor: queueDepth > 80 ? '#F43F5E' : queueDepth > 50 ? '#F59E0B' : '#00E5A0',
                      }}
                    />
                  </div>
                  <span className="text-[#F0F4FF] text-sm font-bold">{formatNumber(queueDepth)}</span>
                </div>
              </div>
            )}
          </div>
        </GlassCard>
      )}

      {/* ─── Two-column layout: Events + Stats ─────────────────── */}
      <div className="grid grid-cols-2 gap-4 mb-6">
        {/* ── Live Event Feed ── */}
        <GlassCard className="p-5">
          <div className="flex items-center gap-2 mb-4">
            <Eye className="w-5 h-5 text-[#00D4FF]" />
            <h2 className="text-[#F0F4FF] font-bold text-lg">Live Event Feed</h2>
          </div>

          {recentEvents.length > 0 ? (
            <div
              className="space-y-1 max-h-80 overflow-y-auto pr-1"
              style={{ scrollbarWidth: 'thin', scrollbarColor: '#1E293B transparent' }}
            >
              {recentEvents.map((evt, i) => {
                const type = evt.type || evt.eventType || 'Changed';
                const color = eventColors[type] || '#A8B4D0';
                const badge = eventBadgeVariant[type] || 'info';
                const filePath = evt.path || evt.filePath || evt.name || '';
                const time = evt.timestamp || evt.time || evt.at || '';

                return (
                  <div
                    key={`${filePath}-${time}-${i}`}
                    className="flex items-center gap-3 px-3 py-2 rounded-lg transition-all"
                    style={{ borderLeft: `3px solid ${color}`, background: 'rgba(20,27,45,0.3)' }}
                  >
                    <StatusBadge variant={badge}>{type}</StatusBadge>
                    <div className="flex-1 min-w-0">
                      <p className="text-[#F0F4FF] text-xs font-medium truncate" title={filePath}>
                        {filePath}
                      </p>
                    </div>
                    {time && (
                      <span className="text-[#5E6B8A] text-[10px] flex-shrink-0">
                        {timeAgo(time)}
                      </span>
                    )}
                  </div>
                );
              })}
            </div>
          ) : (
            <div className="text-center py-10">
              <FileText className="w-10 h-10 mx-auto mb-3" style={{ color: '#5E6B8A', opacity: 0.4 }} />
              <p className="text-sm text-[#A8B4D0]">No events yet</p>
              <p className="text-xs text-[#5E6B8A] mt-1">
                File changes will appear here in real-time
              </p>
            </div>
          )}
        </GlassCard>

        {/* ── Event Statistics ── */}
        <GlassCard className="p-5">
          <div className="flex items-center gap-2 mb-4">
            <Activity className="w-5 h-5 text-[#7B61FF]" />
            <h2 className="text-[#F0F4FF] font-bold text-lg">Event Statistics</h2>
          </div>

          {eventCounts && chartCounts.some(c => c.count > 0) ? (
            <div className="space-y-3 mt-4">
              {chartCounts.map(({ type, count, color }) => (
                <div key={type} className="flex items-center gap-3">
                  <span className="text-xs text-[#A8B4D0] w-16 text-right">{type}</span>
                  <div className="flex-1 h-6 bg-[#141B2D] rounded-lg overflow-hidden">
                    <div
                      className="h-full rounded-lg transition-all duration-500 flex items-center justify-end pr-2"
                      style={{
                        width: `${Math.max(2, (count / maxCount) * 100)}%`,
                        backgroundColor: color,
                      }}
                    >
                      {count > 0 && (
                        <span className="text-[10px] font-bold text-white drop-shadow">
                          {formatNumber(count)}
                        </span>
                      )}
                    </div>
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="text-center py-10">
              <Activity className="w-10 h-10 mx-auto mb-3" style={{ color: '#5E6B8A', opacity: 0.4 }} />
              <p className="text-sm text-[#A8B4D0]">No event statistics available</p>
              <p className="text-xs text-[#5E6B8A] mt-1">
                Statistics will populate as file events are recorded
              </p>
            </div>
          )}
        </GlassCard>
      </div>

      {/* ─── Watched Folders ───────────────────────────────────── */}
      <GlassCard className="p-5">
        <div className="flex items-center justify-between mb-4">
          <div className="flex items-center gap-2">
            <FolderPlus className="w-5 h-5 text-[#FFD93D]" />
            <h2 className="text-[#F0F4FF] font-bold text-lg">Watched Folders</h2>
          </div>
          <span className="text-[#5E6B8A] text-xs">
            {(folders || []).length} folder{(folders || []).length !== 1 ? 's' : ''}
          </span>
        </div>

        {/* Add folder input */}
        <div className="flex gap-2 mb-4">
          <input
            type="text"
            value={newFolderPath}
            onChange={(e) => setNewFolderPath(e.target.value)}
            onKeyDown={handleKeyDown}
            placeholder="Enter folder path to watch..."
            className="flex-1 px-4 py-2 rounded-lg text-sm bg-[rgba(20,27,45,0.6)] text-[#F0F4FF] placeholder-[#5E6B8A] border border-[rgba(42,53,85,0.5)] focus:border-[#00D4FF] focus:outline-none transition-colors"
          />
          <Button
            variant="primary"
            size="md"
            onClick={handleAddFolder}
            disabled={addingFolder || !newFolderPath.trim()}
          >
            <Plus className="w-4 h-4" />
            Add
          </Button>
        </div>

        {/* Folder list */}
        {(folders || []).length > 0 ? (
          <div
            className="space-y-1 max-h-64 overflow-y-auto pr-1"
            style={{ scrollbarWidth: 'thin', scrollbarColor: '#1E293B transparent' }}
          >
            {folders.map((folder, i) => {
              const path = typeof folder === 'string' ? folder : folder.path || folder.name || '';
              return (
                <div
                  key={path || i}
                  className="flex items-center gap-3 px-4 py-3 rounded-lg transition-all hover:bg-[rgba(20,27,45,0.5)]"
                  style={{ background: 'rgba(20,27,45,0.25)' }}
                >
                  <FolderPlus className="w-4 h-4 text-[#FFD93D] flex-shrink-0" />
                  <span className="flex-1 text-[#F0F4FF] text-sm font-medium truncate" title={path}>
                    {path}
                  </span>
                  <button
                    onClick={() => removeFolder(path)}
                    className="flex items-center gap-1 px-2 py-1 rounded text-[10px] font-semibold transition-all cursor-pointer"
                    style={{
                      background: 'rgba(244,63,94,0.1)',
                      color: '#F43F5E',
                      border: '1px solid rgba(244,63,94,0.2)',
                    }}
                    title="Remove folder"
                  >
                    <FolderMinus className="w-3 h-3" />
                    Remove
                  </button>
                </div>
              );
            })}
          </div>
        ) : (
          <div className="text-center py-6">
            <FolderPlus className="w-10 h-10 mx-auto mb-3" style={{ color: '#5E6B8A', opacity: 0.4 }} />
            <p className="text-sm text-[#A8B4D0]">No folders being watched</p>
            <p className="text-xs text-[#5E6B8A] mt-1">
              Add a folder path above to start monitoring file changes
            </p>
          </div>
        )}
      </GlassCard>
    </div>
  );
}
