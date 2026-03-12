import { useState, useEffect, useRef, useCallback } from 'react';
import { Search, ArrowRight, HardDrive, Image, FileText, Trash2, Film } from 'lucide-react';
import DeepSearchLogo from '../components/DeepSearchLogo';
import * as api from '../api';

/**
 * SearchHome — Clean, Google-like search homepage.
 * NO sidebars, NO DataContext polling tree.
 * Fetches only progress + coverage summary via direct api calls.
 */
export default function SearchHome({ onSearch, onOpenDashboard }) {
  const [query, setQuery] = useState('');
  const [status, setStatus] = useState(null);
  const inputRef = useRef(null);
  const intervalRef = useRef(null);
  const visibleRef = useRef(true);

  // Fetch minimal status — only progress + coverage summary
  const fetchStatus = useCallback(async () => {
    if (!visibleRef.current) return;
    try {
      const [prog, cov] = await Promise.all([
        api.getProgress().catch(() => null),
        api.getCoverageSummary().catch(() => null),
      ]);
      setStatus({ progress: prog, coverage: cov, connected: true });
    } catch {
      setStatus(prev => prev ? { ...prev, connected: false } : { connected: false });
    }
  }, []);

  // Lightweight polling — 30s, pauses when hidden
  useEffect(() => {
    fetchStatus();
    intervalRef.current = setInterval(fetchStatus, 30000);

    const handleVisibility = () => {
      visibleRef.current = !document.hidden;
      if (!document.hidden) fetchStatus();
    };
    document.addEventListener('visibilitychange', handleVisibility);

    return () => {
      clearInterval(intervalRef.current);
      document.removeEventListener('visibilitychange', handleVisibility);
    };
  }, [fetchStatus]);

  // Auto-focus search input
  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  // Ctrl+K global shortcut
  useEffect(() => {
    const handler = (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key === 'k') {
        e.preventDefault();
        inputRef.current?.focus();
      }
    };
    window.addEventListener('keydown', handler);
    return () => window.removeEventListener('keydown', handler);
  }, []);

  const handleSubmit = (e) => {
    e.preventDefault();
    if (query.trim()) onSearch(query.trim());
  };

  const handleChipClick = (chip) => {
    if (chip.type === 'search') {
      onSearch(chip.query);
    } else if (chip.type === 'dashboard') {
      onOpenDashboard();
    }
  };

  // Smart chips — precisely defined per plan
  const chips = [
    { label: 'Recent Documents', icon: FileText, type: 'search', query: 'ext:pdf,docx,xlsx,txt' },
    { label: 'Large Duplicates', icon: Trash2, type: 'dashboard' },
    { label: 'Similar Images', icon: Image, type: 'dashboard' },
    { label: 'Wasted Space', icon: HardDrive, type: 'search', query: 'size:>100MB' },
    { label: 'Duplicate Videos', icon: Film, type: 'dashboard' },
  ];

  // Build status line
  const buildStatusLine = () => {
    if (!status?.connected) return 'Connecting to DeepSearch service...';
    const cov = status.coverage;
    const prog = status.progress;

    if (cov && cov.totalFiles > 0) {
      const indexed = api.formatNumber(cov.indexedFiles || cov.totalFiles);
      const folders = cov.totalFolders || 0;
      const monitoring = cov.monitoredCount || 0;
      if (prog?.isRunning) {
        return `Indexing in progress \u2022 ${indexed} files across ${folders} folders`;
      }
      return `${indexed} files indexed across ${monitoring} monitored folders`;
    }

    if (prog?.isRunning) {
      const files = api.formatNumber(prog.filesScanned || 0);
      return `Indexing in progress \u2022 ${files} files scanned`;
    }

    if (cov && cov.totalFiles === 0) {
      return 'DeepSearch is getting started. Your files are being indexed in the background.';
    }

    return 'Ready to search';
  };

  return (
    <div className="h-full flex flex-col items-center justify-center px-4" style={{ background: 'var(--bg-shell)' }}>
      {/* Logo + Wordmark */}
      <div className="flex items-center gap-3 mb-2">
        <DeepSearchLogo size={48} />
        <h1 className="text-3xl font-light tracking-tight" style={{ color: 'var(--text-primary)' }}>
          Deep<span className="font-semibold">Search</span>
        </h1>
      </div>

      {/* Tagline */}
      <p className="text-sm mb-8" style={{ color: 'var(--text-muted)' }}>
        Search everything on your machine
      </p>

      {/* Search Input */}
      <form onSubmit={handleSubmit} className="w-full max-w-xl mb-6">
        <div
          className="flex items-center gap-3 px-5 py-3.5 rounded-full border transition-all duration-200 focus-within:shadow-lg focus-within:border-[var(--accent-cyan)]"
          style={{
            background: 'var(--bg-surface)',
            borderColor: 'var(--border-subtle)',
          }}
        >
          <Search size={20} style={{ color: 'var(--text-muted)', flexShrink: 0 }} />
          <input
            ref={inputRef}
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search files, folders, content..."
            className="flex-1 bg-transparent outline-none text-base"
            style={{ color: 'var(--text-primary)' }}
          />
          {query && (
            <button
              type="submit"
              className="flex items-center gap-1 px-3 py-1 rounded-full text-xs font-medium transition-colors"
              style={{ background: 'var(--accent-cyan)', color: '#000' }}
            >
              Search
              <ArrowRight size={14} />
            </button>
          )}
        </div>
      </form>

      {/* Smart Chips */}
      <div className="flex flex-wrap gap-2 mb-10 justify-center max-w-xl">
        {chips.map((chip) => (
          <button
            key={chip.label}
            onClick={() => handleChipClick(chip)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded-full text-xs font-medium transition-all duration-150 hover:scale-105"
            style={{
              background: 'var(--bg-elevated)',
              color: 'var(--text-secondary)',
              border: '1px solid var(--border-subtle)',
            }}
          >
            <chip.icon size={14} />
            {chip.label}
          </button>
        ))}
      </div>

      {/* Indexing Status */}
      <p className="text-xs mb-6" style={{ color: 'var(--text-muted)' }}>
        {buildStatusLine()}
      </p>

      {/* Footer */}
      <div className="flex items-center gap-6">
        <button
          onClick={onOpenDashboard}
          className="text-xs font-medium flex items-center gap-1 transition-colors hover:underline"
          style={{ color: 'var(--accent-cyan)' }}
        >
          Open Dashboard
          <ArrowRight size={12} />
        </button>
        <span className="text-xs" style={{ color: 'var(--text-muted)' }}>
          Ctrl+K to focus search
        </span>
      </div>
    </div>
  );
}
