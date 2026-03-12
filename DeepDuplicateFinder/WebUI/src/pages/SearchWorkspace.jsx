import { useState, useCallback, useEffect, useRef } from 'react';
import { Search, HardDrive, Image, FileText, Trash2, Sparkles, ArrowRight, Download, Clock, Tag, FolderOpen, Layers, ChevronDown, X } from 'lucide-react';
import GlassCard from '../components/GlassCard';
import ParallaxSection from '../components/ParallaxSection';
import CommandCenter from './CommandCenter';
import ScanEngine from './ScanEngine';
import DataInsights from './DataInsights';
import { useData } from '../DataContext';
import { search as searchApi, queryAI, formatBytes, formatNumber, getFileTags, exportDuplicates, getContainmentDupes } from '../api';

/* ── Fallback chips (used when smartFolders haven't loaded yet) ──── */
const fallbackChips = [
  { id: 'large-dupes', label: 'Large Duplicates', icon: HardDrive, query: 'size:>100MB', color: '#00D4FF' },
  { id: 'similar-images', label: 'Similar Images', icon: Image, query: 'ext:.jpg,.png,.webp', color: '#EA4D9B' },
  { id: 'recent-docs', label: 'Recent Docs', icon: FileText, query: 'ext:.pdf,.docx,.xlsx', color: '#00E5A0' },
  { id: 'wasted-space', label: 'Wasted Space', icon: Trash2, query: 'size:>500MB', color: '#FFD93D' },
];

const chipIcons = { Recents: Clock, Duplicates: Layers, 'Large Files': HardDrive, 'Photos Unlabeled': Image, 'Near-Dupes': Layers, 'Old Downloads': FolderOpen, 'Big Archives': FolderOpen };
const chipColors = ['#00D4FF', '#EA4D9B', '#00E5A0', '#FFD93D', '#7B61FF', '#F59E0B', '#14B8A6'];

const workspaceTabs = [
  { id: 'results', label: 'Results' },
  { id: 'duplicate-intelligence', label: 'Duplicate Intelligence' },
  { id: 'insights', label: 'Insights' },
  { id: 'actions', label: 'Actions' },
];

const suggestedPrompts = [
  'Find all video files over 1 GB',
  'Show duplicate photos in Downloads',
  'Files not accessed in 2 years',
  'Large archives that can be cleaned',
];

export default function SearchWorkspace() {
  const { stats, recommendations, connected, smartFolders, loadSearchHistory, searchHistory } = useData();
  const [query, setQuery] = useState('');
  const [activeTab, setActiveTab] = useState('results');
  const [isSearchActive, setIsSearchActive] = useState(false);
  const [searchResults, setSearchResults] = useState(null);
  const [aiAnswer, setAiAnswer] = useState(null);
  const [searching, setSearching] = useState(false);
  const [activeChip, setActiveChip] = useState(null);
  const [showHistory, setShowHistory] = useState(false);
  const [showExport, setShowExport] = useState(false);
  const inputRef = useRef(null);
  const historyRef = useRef(null);
  const exportRef = useRef(null);

  // Detect if query is natural language (no power operators)
  const isNaturalLanguage = (q) => !(/^(size:|ext:|type:)/.test(q.trim()));

  const handleSearch = useCallback(async (q) => {
    const searchQuery = q || query;
    if (!searchQuery.trim()) return;
    setSearching(true);
    setIsSearchActive(true);
    setAiAnswer(null);
    setShowHistory(false);

    try {
      const textSearchPromise = searchApi(searchQuery).catch(() => []);
      let aiPromise = null;
      if (isNaturalLanguage(searchQuery)) {
        aiPromise = queryAI(searchQuery).catch(() => null);
      }

      const [textResults, aiResult] = await Promise.all([
        textSearchPromise,
        aiPromise || Promise.resolve(null),
      ]);

      const textList = Array.isArray(textResults) ? textResults : textResults?.files || [];
      const aiList = aiResult?.files ? (Array.isArray(aiResult.files) ? aiResult.files : []) : [];

      if (aiResult?.answer) {
        setAiAnswer(aiResult.answer);
      }

      const seen = new Set();
      const merged = [];
      for (const f of [...aiList, ...textList]) {
        const key = f.id || f.path || f.fullPath;
        if (key && !seen.has(key)) {
          seen.add(key);
          merged.push(f);
        }
      }

      setSearchResults(merged.length > 0 ? merged : textList);
    } catch {
      setSearchResults([]);
    }
    setSearching(false);
  }, [query]);

  const handleChipClick = useCallback((chip) => {
    setQuery(chip.query || chip.label);
    setActiveChip(chip.id || chip.label);
    handleSearch(chip.query || chip.label);
  }, [handleSearch]);

  const handleKeyDown = useCallback((e) => {
    if (e.key === 'Enter') { handleSearch(); }
    if (e.key === 'Escape') { setShowHistory(false); }
  }, [handleSearch]);

  // Global keyboard shortcut: Ctrl+K to focus search
  useEffect(() => {
    const handleGlobalKey = (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key === 'k') {
        e.preventDefault();
        inputRef.current?.focus();
      }
    };
    window.addEventListener('keydown', handleGlobalKey);
    return () => window.removeEventListener('keydown', handleGlobalKey);
  }, []);

  // Focus search on mount
  useEffect(() => {
    const t = setTimeout(() => inputRef.current?.focus(), 300);
    return () => clearTimeout(t);
  }, []);

  // Load search history when input is focused
  const handleInputFocus = useCallback(() => {
    loadSearchHistory(10);
    setShowHistory(true);
  }, [loadSearchHistory]);

  // Close dropdowns on outside click
  useEffect(() => {
    const handleClick = (e) => {
      if (historyRef.current && !historyRef.current.contains(e.target)) setShowHistory(false);
      if (exportRef.current && !exportRef.current.contains(e.target)) setShowExport(false);
    };
    document.addEventListener('mousedown', handleClick);
    return () => document.removeEventListener('mousedown', handleClick);
  }, []);

  // Build dynamic chips from smart folders (fall back to hardcoded)
  const chips = (smartFolders && smartFolders.length > 0)
    ? smartFolders.slice(0, 6).map((sf, i) => ({
        id: sf.name || sf.id || `sf-${i}`,
        label: sf.name || sf.title || 'Folder',
        icon: chipIcons[sf.name] || FolderOpen,
        query: sf.query || sf.name || '',
        color: chipColors[i % chipColors.length],
      }))
    : fallbackChips;

  // Export handler
  const handleExport = useCallback(async (format) => {
    setShowExport(false);
    try {
      const data = await exportDuplicates(format);
      // Create blob download
      const blob = new Blob([typeof data === 'string' ? data : JSON.stringify(data, null, 2)], {
        type: format === 'csv' ? 'text/csv' : format === 'json' ? 'application/json' : 'text/html',
      });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `deepsearch-export.${format}`;
      a.click();
      URL.revokeObjectURL(url);
    } catch { /* export failed silently */ }
  }, []);

  return (
    <div className="parallax-container relative">
      {/* Ambient orbs */}
      <div className="ambient-orb ambient-orb-1" />
      <div className="ambient-orb ambient-orb-2" />
      <div className="ambient-orb ambient-orb-3" />

      <div className="relative z-10 px-8 py-6">
        {/* ── Hero Search Section ──────────────────────────────────── */}
        <ParallaxSection speed={0.08} className="mb-8">
          <div className={`transition-all duration-500 ${isSearchActive ? 'pt-4' : 'pt-16 pb-8'}`}>
            {/* Logo + Title */}
            <div className={`text-center transition-all duration-500 ${isSearchActive ? 'mb-4' : 'mb-10'}`}>
              {!isSearchActive && (
                <>
                  <div className="flex items-center justify-center gap-3 mb-3">
                    <Sparkles className="w-8 h-8 text-[var(--accent-cyan)]" />
                    <h1 className="text-4xl font-bold" style={{ color: 'var(--text-primary)' }}>
                      DeepSearch
                    </h1>
                  </div>
                  <p className="text-lg" style={{ color: 'var(--text-secondary)' }}>
                    Your intelligent file search workspace
                  </p>
                  <p className="text-xs mt-2" style={{ color: 'var(--text-muted)' }}>
                    Press <kbd className="px-1.5 py-0.5 rounded text-[10px] font-mono" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>Ctrl+K</kbd> to focus search anytime
                  </p>
                </>
              )}
            </div>

            {/* Search Bar with History Dropdown */}
            <div className={`max-w-3xl mx-auto transition-all duration-500 ${isSearchActive ? 'max-w-full' : ''}`} ref={historyRef}>
              <div className="relative">
                <Search className="absolute left-5 top-1/2 -translate-y-1/2 w-5 h-5" style={{ color: 'var(--text-muted)' }} />
                <input
                  ref={inputRef}
                  type="text"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  onKeyDown={handleKeyDown}
                  onFocus={handleInputFocus}
                  placeholder="Search your files... try 'all videos over 1GB' or 'ext:.pdf size:>10MB'"
                  className={`search-hero-input w-full pl-14 pr-14 rounded-2xl font-medium transition-all duration-500 ${
                    isSearchActive ? 'py-3.5 text-base' : 'py-5 text-lg'
                  }`}
                />
                {query && (
                  <button
                    onClick={() => handleSearch()}
                    className="absolute right-4 top-1/2 -translate-y-1/2 p-2 rounded-xl transition-all hover:scale-110"
                    style={{ background: 'linear-gradient(135deg, var(--accent-cyan), var(--accent-violet))' }}
                  >
                    <ArrowRight className="w-4 h-4 text-white" />
                  </button>
                )}
              </div>

              {/* Search History Dropdown */}
              {showHistory && !isSearchActive && searchHistory && searchHistory.length > 0 && (
                <div className="absolute z-50 mt-2 w-full max-w-3xl left-1/2 -translate-x-1/2 apple-glass-strong rounded-xl overflow-hidden shadow-2xl">
                  <div className="flex items-center justify-between px-4 py-2" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
                    <span className="text-xs font-semibold" style={{ color: 'var(--text-muted)' }}>RECENT SEARCHES</span>
                    <button onClick={() => setShowHistory(false)}>
                      <X className="w-3.5 h-3.5" style={{ color: 'var(--text-muted)' }} />
                    </button>
                  </div>
                  {searchHistory.slice(0, 8).map((item, idx) => {
                    const queryText = typeof item === 'string' ? item : item.query || item.q || '';
                    if (!queryText) return null;
                    return (
                      <button
                        key={idx}
                        onClick={() => { setQuery(queryText); handleSearch(queryText); setShowHistory(false); }}
                        className="w-full flex items-center gap-3 px-4 py-2.5 text-left transition-colors hover:bg-[var(--bg-card-inner)]"
                      >
                        <Clock className="w-3.5 h-3.5 flex-shrink-0" style={{ color: 'var(--text-muted)' }} />
                        <span className="text-sm truncate" style={{ color: 'var(--text-secondary)' }}>{queryText}</span>
                      </button>
                    );
                  })}
                </div>
              )}
            </div>

            {/* Quick Chips (dynamic from smart folders) */}
            <div className={`flex items-center justify-center gap-3 mt-5 flex-wrap transition-all duration-500 ${
              isSearchActive ? 'justify-start' : ''
            }`}>
              {chips.map((chip) => {
                const Icon = chip.icon;
                return (
                  <button
                    key={chip.id}
                    onClick={() => handleChipClick(chip)}
                    className={`search-chip flex items-center gap-2 ${activeChip === chip.id ? 'active' : ''}`}
                  >
                    <Icon className="w-3.5 h-3.5" style={{ color: chip.color }} />
                    {chip.label}
                  </button>
                );
              })}
              {/* Containment duplicates chip */}
              <button
                onClick={() => handleChipClick({ id: 'containment', label: 'Subset Matches', query: 'type:containment' })}
                className={`search-chip flex items-center gap-2 ${activeChip === 'containment' ? 'active' : ''}`}
              >
                <Layers className="w-3.5 h-3.5" style={{ color: '#7B61FF' }} />
                Subset Matches
              </button>
            </div>

            {/* Suggested Prompts (only when not searching) */}
            {!isSearchActive && (
              <div className="max-w-3xl mx-auto mt-8">
                <p className="text-xs font-semibold mb-3" style={{ color: 'var(--text-muted)' }}>
                  SUGGESTED SEARCHES
                </p>
                <div className="grid grid-cols-2 gap-2">
                  {suggestedPrompts.map((prompt) => (
                    <button
                      key={prompt}
                      onClick={() => { setQuery(prompt); handleSearch(prompt); }}
                      className="text-left px-4 py-3 rounded-xl text-sm transition-all apple-glass hover:border-[var(--accent-cyan)]"
                      style={{ color: 'var(--text-secondary)' }}
                    >
                      <span style={{ color: 'var(--text-muted)' }}>→ </span>
                      {prompt}
                    </button>
                  ))}
                </div>
              </div>
            )}
          </div>
        </ParallaxSection>

        {/* ── Quick Stats Bar (only when not searching) ──────────── */}
        {!isSearchActive && (
          <ParallaxSection speed={0.12} delay={100} className="mb-8">
            <div className="grid grid-cols-4 gap-4">
              {[
                { label: 'Files Indexed', value: formatNumber(stats?.totalFiles || 0), color: 'var(--accent-cyan)' },
                { label: 'Duplicates Found', value: formatNumber(stats?.exactDuplicateGroups || 0), color: 'var(--accent-pink)' },
                { label: 'Space Recoverable', value: formatBytes(stats?.totalSizeBytes || 0), color: 'var(--accent-emerald)' },
                { label: 'AI Engine', value: connected ? 'Online' : 'Offline', color: connected ? 'var(--accent-emerald)' : 'var(--accent-red)' },
              ].map((stat) => (
                <GlassCard key={stat.label} className="p-4 text-center">
                  <p className="text-xs mb-1" style={{ color: 'var(--text-muted)' }}>{stat.label}</p>
                  <p className="text-xl font-bold" style={{ color: stat.color }}>{stat.value}</p>
                </GlassCard>
              ))}
            </div>
          </ParallaxSection>
        )}

        {/* ── Workspace Tabs + Content ────────────────────────────── */}
        {isSearchActive && (
          <ParallaxSection speed={0.05} delay={0} className="mt-2">
            {/* Tab Bar + Export */}
            <div className="flex items-center justify-between mb-6">
              <div className="workspace-tabs">
                {workspaceTabs.map((tab) => (
                  <button
                    key={tab.id}
                    className={`workspace-tab ${activeTab === tab.id ? 'active' : ''}`}
                    onClick={() => setActiveTab(tab.id)}
                  >
                    {tab.label}
                  </button>
                ))}
              </div>

              {/* Export dropdown */}
              <div className="relative" ref={exportRef}>
                <button
                  onClick={() => setShowExport(!showExport)}
                  className="flex items-center gap-2 px-3 py-2 rounded-lg text-xs font-medium transition-colors apple-glass"
                  style={{ color: 'var(--text-secondary)' }}
                >
                  <Download className="w-3.5 h-3.5" />
                  Export
                  <ChevronDown className="w-3 h-3" />
                </button>
                {showExport && (
                  <div className="absolute right-0 top-full mt-1 z-50 apple-glass-strong rounded-lg overflow-hidden shadow-xl min-w-[120px]">
                    {['csv', 'json', 'html'].map((fmt) => (
                      <button
                        key={fmt}
                        onClick={() => handleExport(fmt)}
                        className="w-full text-left px-4 py-2 text-xs font-medium transition-colors hover:bg-[var(--bg-card-inner)]"
                        style={{ color: 'var(--text-secondary)' }}
                      >
                        Export as .{fmt.toUpperCase()}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            </div>

            {/* Tab Content */}
            <div className="min-h-[400px]">
              {activeTab === 'results' && (
                <ResultsPanel
                  results={searchResults}
                  searching={searching}
                  aiAnswer={aiAnswer}
                />
              )}
              {activeTab === 'duplicate-intelligence' && (
                <div className="workspace-panel">
                  <ScanEngine />
                </div>
              )}
              {activeTab === 'insights' && (
                <div className="workspace-panel">
                  <DataInsights />
                </div>
              )}
              {activeTab === 'actions' && (
                <ActionsPanel recommendations={recommendations} />
              )}
            </div>
          </ParallaxSection>
        )}

        {/* ── Default Home Content (when not searching) ───────────── */}
        {!isSearchActive && (
          <ParallaxSection speed={0.1} delay={200}>
            <CommandCenter />
          </ParallaxSection>
        )}
      </div>
    </div>
  );
}

/* ── Results Panel ──────────────────────────────────────────────── */
function ResultsPanel({ results, searching, aiAnswer }) {
  const [expandedId, setExpandedId] = useState(null);
  const [fileTags, setFileTags] = useState({});

  // Lazy-load tags for a file when expanded
  const loadTags = useCallback(async (fileId) => {
    if (!fileId || fileTags[fileId]) return;
    try {
      const tags = await getFileTags(fileId);
      setFileTags(prev => ({ ...prev, [fileId]: tags || [] }));
    } catch {
      setFileTags(prev => ({ ...prev, [fileId]: [] }));
    }
  }, [fileTags]);

  if (searching) {
    return (
      <div className="flex flex-col items-center justify-center py-16 gap-4">
        <div className="w-10 h-10 border-2 border-t-[var(--accent-cyan)] border-[var(--border-subtle)] rounded-full animate-spin" />
        <p style={{ color: 'var(--text-secondary)' }}>Searching with AI...</p>
      </div>
    );
  }

  if (!results) return null;

  if (results.length === 0) {
    return (
      <GlassCard className="p-8 text-center">
        <Search className="w-12 h-12 mx-auto mb-4" style={{ color: 'var(--text-muted)' }} />
        <p className="text-lg font-semibold" style={{ color: 'var(--text-primary)' }}>No results found</p>
        <p className="text-sm mt-1" style={{ color: 'var(--text-secondary)' }}>
          Try a different search term or use power operators like <code>size:&gt;100MB</code> or <code>ext:.pdf</code>
        </p>
        <div className="mt-6 grid grid-cols-2 gap-2 max-w-md mx-auto">
          {suggestedPrompts.slice(0, 2).map((prompt) => (
            <button
              key={prompt}
              className="text-left px-3 py-2 rounded-lg text-xs transition-all apple-glass"
              style={{ color: 'var(--text-muted)' }}
            >
              → {prompt}
            </button>
          ))}
        </div>
      </GlassCard>
    );
  }

  const totalSize = results.reduce((sum, f) => sum + (f.sizeBytes || f.size || 0), 0);

  return (
    <div>
      {/* AI Answer Banner */}
      {aiAnswer && (
        <GlassCard className="p-4 mb-4" glass="strong">
          <div className="flex items-start gap-3">
            <Sparkles className="w-5 h-5 flex-shrink-0 mt-0.5" style={{ color: 'var(--accent-violet)' }} />
            <div>
              <p className="text-xs font-semibold uppercase mb-1" style={{ color: 'var(--accent-violet)' }}>
                AI Intelligence
              </p>
              <p className="text-sm" style={{ color: 'var(--text-primary)' }}>{aiAnswer}</p>
            </div>
          </div>
        </GlassCard>
      )}

      <div className="flex items-center justify-between mb-4">
        <p className="text-sm" style={{ color: 'var(--text-secondary)' }}>
          <span className="font-semibold" style={{ color: 'var(--text-primary)' }}>{results.length}</span> results
          {totalSize > 0 && <> &middot; {formatBytes(totalSize)} total</>}
        </p>
      </div>
      <div className="space-y-2">
        {results.slice(0, 50).map((file, idx) => {
          const fileId = file.id || idx;
          const isExpanded = expandedId === fileId;
          const tags = fileTags[fileId] || [];
          const snippet = file.snippet || file.contentSnippet || null;
          const ext = (file.extension || file.ext || file.name?.split('.').pop() || '').toLowerCase();
          const isImage = ['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'svg'].includes(ext);
          const isDoc = ['pdf', 'docx', 'xlsx', 'pptx', 'txt', 'md', 'csv'].includes(ext);

          return (
            <GlassCard
              key={fileId}
              className={`p-3 transition-all cursor-pointer ${isExpanded ? 'ring-1 ring-[var(--accent-cyan)]' : ''}`}
              hover
              onClick={() => {
                setExpandedId(isExpanded ? null : fileId);
                if (!isExpanded && file.id) loadTags(file.id);
              }}
            >
              <div className="flex items-center justify-between">
                <div className="flex items-center gap-3 min-w-0 flex-1">
                  <div className="w-8 h-8 rounded-lg flex items-center justify-center flex-shrink-0"
                    style={{ background: isImage ? 'rgba(234,77,155,0.15)' : isDoc ? 'rgba(0,212,255,0.15)' : 'rgba(0,229,160,0.15)' }}
                  >
                    {isImage ? <Image className="w-4 h-4" style={{ color: '#EA4D9B' }} /> :
                     isDoc ? <FileText className="w-4 h-4" style={{ color: '#00D4FF' }} /> :
                     <FileText className="w-4 h-4" style={{ color: '#00E5A0' }} />}
                  </div>
                  <div className="min-w-0">
                    <p className="text-sm font-medium truncate" style={{ color: 'var(--text-primary)' }}>
                      {file.name || file.fileName || 'Unknown'}
                    </p>
                    <p className="text-xs truncate" style={{ color: 'var(--text-muted)' }}>
                      {file.path || file.fullPath || ''}
                    </p>
                    {/* Content snippet from FTS5 */}
                    {snippet && (
                      <p className="text-xs mt-1 line-clamp-1" style={{ color: 'var(--text-secondary)' }}>
                        ...{snippet}...
                      </p>
                    )}
                  </div>
                </div>
                <div className="flex items-center gap-2 ml-4 flex-shrink-0">
                  {/* Inline tags */}
                  {tags.length > 0 && tags.slice(0, 2).map((tag, ti) => (
                    <span key={ti} className="text-[10px] px-1.5 py-0.5 rounded-full" style={{
                      background: 'rgba(0,212,255,0.15)', color: 'var(--accent-cyan)',
                      border: '1px solid rgba(0,212,255,0.3)',
                    }}>
                      {typeof tag === 'string' ? tag : tag.name || tag.label || ''}
                    </span>
                  ))}
                  <span className="text-xs font-mono" style={{ color: 'var(--text-secondary)' }}>
                    {formatBytes(file.sizeBytes || file.size || 0)}
                  </span>
                </div>
              </div>

              {/* Expanded detail */}
              {isExpanded && (
                <div className="mt-3 pt-3" style={{ borderTop: '1px solid var(--border-subtle)' }}>
                  <div className="grid grid-cols-3 gap-4 text-xs">
                    <div>
                      <span style={{ color: 'var(--text-muted)' }}>Extension</span>
                      <p className="font-medium" style={{ color: 'var(--text-primary)' }}>.{ext || '?'}</p>
                    </div>
                    <div>
                      <span style={{ color: 'var(--text-muted)' }}>Size</span>
                      <p className="font-medium" style={{ color: 'var(--text-primary)' }}>{formatBytes(file.sizeBytes || file.size || 0)}</p>
                    </div>
                    <div>
                      <span style={{ color: 'var(--text-muted)' }}>Category</span>
                      <p className="font-medium" style={{ color: 'var(--text-primary)' }}>{file.category || (isImage ? 'Image' : isDoc ? 'Document' : 'File')}</p>
                    </div>
                  </div>
                  {/* Tags row */}
                  {tags.length > 0 && (
                    <div className="flex items-center gap-2 mt-3">
                      <Tag className="w-3 h-3" style={{ color: 'var(--text-muted)' }} />
                      {tags.map((tag, ti) => (
                        <span key={ti} className="text-[10px] px-2 py-0.5 rounded-full" style={{
                          background: 'rgba(123,97,255,0.15)', color: '#7B61FF',
                          border: '1px solid rgba(123,97,255,0.3)',
                        }}>
                          {typeof tag === 'string' ? tag : tag.name || tag.label || ''}
                          {tag.confidence != null && <span className="ml-1 opacity-60">{Math.round(tag.confidence * 100)}%</span>}
                        </span>
                      ))}
                    </div>
                  )}
                  {/* Readiness label */}
                  {(isImage || isDoc) && (
                    <p className="text-[10px] mt-2" style={{ color: 'var(--text-muted)' }}>
                      {isImage ? '🖼 Image preview available' : '📄 Metadata + extracted text'}
                    </p>
                  )}
                </div>
              )}
            </GlassCard>
          );
        })}
        {results.length > 50 && (
          <p className="text-center text-sm py-4" style={{ color: 'var(--text-muted)' }}>
            Showing 50 of {results.length} results
          </p>
        )}
      </div>
    </div>
  );
}

/* ── Actions Panel ──────────────────────────────────────────────── */
function ActionsPanel({ recommendations }) {
  const recs = recommendations && recommendations.length > 0
    ? recommendations
    : [
        { title: 'Clean Duplicate Files', description: 'Review and remove exact duplicate files to free up space.', riskLevel: 'low', fileCount: 0 },
        { title: 'Archive Old Files', description: 'Move files untouched for over 2 years to an archive folder.', riskLevel: 'low', fileCount: 0 },
        { title: 'Clear Temp Files', description: 'Remove temporary and cache files that are safe to delete.', riskLevel: 'low', fileCount: 0 },
      ];

  const riskColors = { low: 'var(--accent-emerald)', medium: 'var(--accent-yellow)', high: 'var(--accent-red)' };

  return (
    <div className="grid grid-cols-2 gap-4">
      {recs.map((rec, idx) => (
        <GlassCard key={idx} className="p-5" hover>
          <div className="flex items-center gap-2 mb-2">
            <div
              className="w-2 h-2 rounded-full"
              style={{ background: riskColors[rec.riskLevel] || riskColors.low }}
            />
            <span className="text-xs font-semibold uppercase" style={{ color: 'var(--text-muted)' }}>
              {rec.riskLevel || 'low'} risk
            </span>
          </div>
          <h3 className="font-semibold mb-1" style={{ color: 'var(--text-primary)' }}>
            {rec.title}
          </h3>
          <p className="text-sm" style={{ color: 'var(--text-secondary)' }}>
            {rec.description}
          </p>
          {rec.fileCount > 0 && (
            <p className="text-xs mt-2" style={{ color: 'var(--text-muted)' }}>
              {rec.fileCount} files affected
            </p>
          )}
        </GlassCard>
      ))}
    </div>
  );
}
