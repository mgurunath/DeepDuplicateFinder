import { useState, useEffect, useRef, useCallback, useMemo } from 'react';
import {
  Search, ArrowLeft, ArrowRight, ChevronRight, Sparkles,
  FileText, Image, Film, Music, Archive, HardDrive, File,
  Eye, FolderOpen, Copy, Clock, AlertTriangle, X, Loader2, ExternalLink
} from 'lucide-react';
import DeepSearchLogo from '../components/DeepSearchLogo';
import FilePreview from '../components/FilePreview';
import * as api from '../api';

/**
 * SearchResults — Search-engine results page.
 * NO sidebars, NO DataContext.
 *
 * Implements SearchOrchestrator contract:
 *   1. Parse — detect power operators vs natural language vs text search
 *   2. Execute — parallel text + AI queries
 *   3. Merge & Rank — filename > path > content > AI, dedupe by path
 *   4. Filter — client-side by type category
 *   5. Incomplete index — show banner if folders still indexing
 */

// ── File type classification ───────────────────────────────────────
const EXT_CATEGORIES = {
  documents: ['pdf', 'docx', 'xlsx', 'pptx', 'doc', 'xls', 'ppt', 'rtf', 'odt', 'txt', 'md', 'csv', 'json', 'xml', 'html', 'css', 'js', 'jsx', 'ts', 'tsx', 'py', 'cs', 'java', 'go', 'rs', 'rb', 'php', 'sh', 'bat', 'yaml', 'yml', 'toml', 'ini', 'cfg', 'log'],
  images: ['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'svg', 'ico', 'tiff', 'raw', 'heic'],
  videos: ['mp4', 'mkv', 'avi', 'mov', 'wmv', 'flv', 'webm', 'm4v', 'ts'],
  audio: ['mp3', 'wav', 'flac', 'aac', 'ogg', 'wma', 'm4a', 'opus'],
  archives: ['zip', 'rar', '7z', 'tar', 'gz', 'bz2', 'xz', 'iso', 'cab', 'msi'],
};

function classifyExt(ext) {
  const e = (ext || '').toLowerCase().replace(/^\./, '');
  for (const [cat, exts] of Object.entries(EXT_CATEGORIES)) {
    if (exts.includes(e)) return cat;
  }
  return 'other';
}

// ── Filter chip definitions ────────────────────────────────────────
const FILTER_CHIPS = [
  { id: 'all',       label: 'All',       icon: Search,    filter: null },
  { id: 'documents', label: 'Documents', icon: FileText,  filter: 'documents' },
  { id: 'images',    label: 'Images',    icon: Image,     filter: 'images' },
  { id: 'videos',    label: 'Videos',    icon: Film,      filter: 'videos' },
  { id: 'archives',  label: 'Archives',  icon: Archive,   filter: 'archives' },
  { id: 'large',     label: 'Large Files', icon: HardDrive, filter: 'large' },
];

// ── SearchOrchestrator ─────────────────────────────────────────────
const POWER_OPS = /(?:^|\s)(size:|ext:|type:|mtime:|path:)/i;

function hasPowerOperators(q) {
  return POWER_OPS.test(q.trim());
}

// ── Natural language detection ────────────────────────────────────
const NL_STARTERS = /^(where|what|which|find|show|list|get|how|search\s+for|look\s+for|locate|do\s+i\s+have)\b/i;
const NL_WORDS = /\b(my|are|is|were|was|the|from|with|that|those|these|have|has|about|any)\b/gi;

function isNaturalLanguageQuery(q) {
  if (hasPowerOperators(q)) return false;
  const trimmed = q.trim();
  if (NL_STARTERS.test(trimmed)) return true;
  // If query has 2+ NL filler words, it's probably a sentence
  const matches = trimmed.match(NL_WORDS);
  return matches && matches.length >= 2;
}

// ── Keyword extraction (strip stop words for text search fallback) ─
const STOP_WORDS = new Set([
  'where', 'are', 'my', 'the', 'is', 'in', 'at', 'on', 'from', 'to', 'of',
  'a', 'an', 'and', 'or', 'for', 'find', 'show', 'list', 'get', 'all', 'me',
  'with', 'that', 'those', 'these', 'what', 'which', 'how', 'many', 'look',
  'search', 'locate', 'do', 'i', 'have', 'has', 'any', 'some', 'there', 'their',
  'can', 'could', 'please', 'want', 'need', 'about', 'was', 'were', 'been',
]);

function extractKeywords(q) {
  return q.toLowerCase().split(/\s+/).filter(w => w.length > 1 && !STOP_WORDS.has(w));
}

// ── Type intent detection from query words ────────────────────────
const TYPE_SYNONYMS = {
  images:    ['photo', 'photos', 'picture', 'pictures', 'image', 'images', 'pic', 'pics', 'snapshot', 'snapshots', 'screenshot', 'screenshots', 'selfie', 'selfies'],
  videos:    ['video', 'videos', 'movie', 'movies', 'clip', 'clips', 'recording', 'recordings', 'film', 'films'],
  documents: ['document', 'documents', 'doc', 'docs', 'report', 'reports', 'paper', 'papers', 'spreadsheet', 'spreadsheets', 'presentation', 'presentations', 'resume', 'letter'],
  audio:     ['music', 'song', 'songs', 'audio', 'podcast', 'podcasts', 'track', 'tracks', 'playlist'],
  archives:  ['archive', 'archives', 'zip', 'zips', 'backup', 'backups', 'compressed'],
};

function detectTypeIntent(q) {
  const lower = q.toLowerCase();
  for (const [type, synonyms] of Object.entries(TYPE_SYNONYMS)) {
    if (synonyms.some(s => lower.includes(s))) return type;
  }
  return null;
}

// ── Result file icon ───────────────────────────────────────────────
function FileIcon({ ext, size = 16 }) {
  const cat = classifyExt(ext);
  const map = {
    images:    { Icon: Image,    color: '#EA4D9B' },
    videos:    { Icon: Film,     color: '#7B61FF' },
    audio:     { Icon: Music,    color: '#14B8A6' },
    archives:  { Icon: Archive,  color: '#F59E0B' },
    documents: { Icon: FileText, color: '#00D4FF' },
    other:     { Icon: File,     color: 'var(--text-muted)' },
  };
  const { Icon, color } = map[cat] || map.other;
  return <Icon size={size} style={{ color }} />;
}

// ── File type badge ────────────────────────────────────────────────
function TypeBadge({ ext }) {
  if (!ext) return null;
  const e = ext.replace(/^\./, '').toUpperCase();
  const cat = classifyExt(ext);
  const colors = {
    documents: { bg: 'rgba(0,212,255,0.12)', fg: '#00D4FF' },
    images:    { bg: 'rgba(234,77,155,0.12)', fg: '#EA4D9B' },
    videos:    { bg: 'rgba(123,97,255,0.12)', fg: '#7B61FF' },
    audio:     { bg: 'rgba(20,184,166,0.12)', fg: '#14B8A6' },
    archives:  { bg: 'rgba(245,158,11,0.12)', fg: '#F59E0B' },
    other:     { bg: 'rgba(168,180,208,0.12)', fg: 'var(--text-muted)' },
  };
  const c = colors[cat] || colors.other;
  return (
    <span
      className="text-[10px] font-semibold px-1.5 py-0.5 rounded"
      style={{ background: c.bg, color: c.fg }}
    >
      .{e}
    </span>
  );
}

// ── Copied tooltip ─────────────────────────────────────────────────
function useCopyPath() {
  const [copiedPath, setCopiedPath] = useState(null);
  const copy = useCallback(async (path) => {
    try {
      await navigator.clipboard.writeText(path);
      setCopiedPath(path);
      setTimeout(() => setCopiedPath(null), 1500);
    } catch { /* clipboard unavailable */ }
  }, []);
  return { copiedPath, copy };
}

// ════════════════════════════════════════════════════════════════════
// SearchResults page
// ════════════════════════════════════════════════════════════════════
export default function SearchResults({ query, onBack, onOpenDashboard, onSearch }) {
  const [editQuery, setEditQuery] = useState(query || '');
  const [results, setResults] = useState(null);
  const [aiAnswer, setAiAnswer] = useState(null);
  const [searching, setSearching] = useState(false);
  const [activeFilter, setActiveFilter] = useState('all');
  const [coverage, setCoverage] = useState(null);
  const [previewFile, setPreviewFile] = useState(null);
  const [selectedIdx, setSelectedIdx] = useState(-1);
  const [visibleCount, setVisibleCount] = useState(50);
  const inputRef = useRef(null);
  const resultsRef = useRef(null);
  const { copiedPath, copy } = useCopyPath();

  // ── SearchOrchestrator: Execute search ───────────────────────────
  const executeSearch = useCallback(async (q) => {
    if (!q || !q.trim()) return;
    setSearching(true);
    setAiAnswer(null);
    setResults(null);
    setActiveFilter('all');
    setSelectedIdx(-1);
    setVisibleCount(50);

    try {
      // Step 1 — Parse: detect mode (power operators vs natural language vs keywords)
      const isPower = hasPowerOperators(q);
      const isNL = !isPower && isNaturalLanguageQuery(q);
      const typeIntent = detectTypeIntent(q);

      // For NL queries, extract keywords for the text search fallback
      // "where are my sons photos" → text search for "sons" (keywords only)
      const textQuery = isNL ? extractKeywords(q).join(' ') : q;

      // Step 2 — Execute: parallel queries
      // For NL queries: always run AI, text search uses extracted keywords
      // For keyword queries: text search is primary, AI is supplementary
      const textPromise = textQuery.length > 0
        ? api.search(textQuery).catch(() => [])
        : Promise.resolve([]);
      const aiPromise = isPower
        ? Promise.resolve(null)
        : api.queryAI(q).catch(() => null);

      const [textRaw, aiResult] = await Promise.all([textPromise, aiPromise]);

      // Normalize text results
      const textList = Array.isArray(textRaw) ? textRaw : textRaw?.files || [];

      // Extract AI answer + files
      const aiFiles = aiResult?.files
        ? (Array.isArray(aiResult.files) ? aiResult.files : [])
        : [];
      if (aiResult?.answer) {
        setAiAnswer(aiResult.answer);
      }

      // Step 3 — Merge & Rank
      // For NL queries: AI results are primary, text is supplementary
      // For keyword queries: filename > path > content > AI
      const keywords = isNL ? extractKeywords(q) : [q.toLowerCase()];

      const scoreFile = (f, source) => {
        const name = (f.name || f.fileName || '').toLowerCase();
        const path = (f.path || f.fullPath || '').toLowerCase();
        let score = 0;

        // Relevance scoring from content
        for (const kw of keywords) {
          if (name.includes(kw)) score += 500;        // keyword in filename
          else if (path.includes(kw)) score += 250;   // keyword in path
        }
        if (f.snippet || f.contentSnippet) score += 100;  // content match

        // Source priority — flipped for NL queries
        if (isNL) {
          // NL: AI understood the intent → its results are authoritative
          if (source === 'ai')   score += 2000;
          if (source === 'text') score += 5;
        } else {
          // Keywords: text search is precise → rank it higher
          if (source === 'text') score += 10;
          if (source === 'ai')   score += 5;
        }

        // Boost files matching detected type intent
        if (typeIntent) {
          const ext = f.extension || f.ext || name.split('.').pop() || '';
          if (classifyExt(ext) === typeIntent) score += 300;
        }

        return score;
      };

      const seen = new Set();
      const scored = [];

      // For NL queries: add AI results first (they are authoritative)
      // For keyword queries: add text results first (they are precise)
      const primaryList = isNL ? aiFiles : textList;
      const secondaryList = isNL ? textList : aiFiles;
      const primarySource = isNL ? 'ai' : 'text';
      const secondarySource = isNL ? 'text' : 'ai';

      for (const f of primaryList) {
        const key = (f.path || f.fullPath || f.id || '').toLowerCase();
        if (key && !seen.has(key)) {
          seen.add(key);
          scored.push({ ...f, _score: scoreFile(f, primarySource), _aiSurfaced: primarySource === 'ai' });
        }
      }
      for (const f of secondaryList) {
        const key = (f.path || f.fullPath || f.id || '').toLowerCase();
        if (key && !seen.has(key)) {
          seen.add(key);
          scored.push({ ...f, _score: scoreFile(f, secondarySource), _aiSurfaced: secondarySource === 'ai' });
        }
      }

      // Sort by score descending
      scored.sort((a, b) => b._score - a._score);

      setResults(scored);

      // Auto-apply type filter if intent detected
      if (typeIntent) {
        setActiveFilter(typeIntent);
        setVisibleCount(50);
      }
    } catch {
      setResults([]);
    }
    setSearching(false);
  }, []);

  // ── Initial search on mount ──────────────────────────────────────
  useEffect(() => {
    if (query) {
      setEditQuery(query);
      executeSearch(query);
    }
  }, [query, executeSearch]);

  // ── Step 5: Fetch coverage summary for incomplete-index banner ──
  useEffect(() => {
    api.getCoverageSummary()
      .then(setCoverage)
      .catch(() => null);
  }, []);

  // ── Keyboard shortcuts ───────────────────────────────────────────
  useEffect(() => {
    const handler = (e) => {
      // Ctrl+K → focus search
      if ((e.ctrlKey || e.metaKey) && e.key === 'k') {
        e.preventDefault();
        inputRef.current?.focus();
        return;
      }
      // Escape → back to search or close preview
      if (e.key === 'Escape') {
        if (previewFile) {
          setPreviewFile(null);
        } else {
          onBack();
        }
        return;
      }
    };
    window.addEventListener('keydown', handler);
    return () => window.removeEventListener('keydown', handler);
  }, [onBack, previewFile]);

  // ── Re-search handler ───────────────────────────────────────────
  const handleSubmit = (e) => {
    e.preventDefault();
    if (editQuery.trim()) {
      onSearch(editQuery.trim());
    }
  };

  // ── Step 4: Client-side filtering ────────────────────────────────
  const filtered = useMemo(() => {
    if (!results) return [];
    if (activeFilter === 'all') return results;
    if (activeFilter === 'large') {
      return results.filter(f => (f.sizeBytes || f.size || 0) >= 100 * 1024 * 1024);
    }
    return results.filter(f => {
      const ext = f.extension || f.ext || (f.name || f.fileName || '').split('.').pop() || '';
      return classifyExt(ext) === activeFilter;
    });
  }, [results, activeFilter]);

  // ── Coverage incomplete banner ───────────────────────────────────
  const isIndexIncomplete = coverage && (
    (coverage.inProgressCount > 0) ||
    (coverage.pendingCount > 0) ||
    (coverage.totalFolders > 0 && coverage.monitoredCount < coverage.totalFolders)
  );

  // ── Filter counts for badge ──────────────────────────────────────
  const filterCounts = useMemo(() => {
    if (!results) return {};
    const counts = { all: results.length, large: 0 };
    for (const f of results) {
      const ext = f.extension || f.ext || (f.name || f.fileName || '').split('.').pop() || '';
      const cat = classifyExt(ext);
      counts[cat] = (counts[cat] || 0) + 1;
      if ((f.sizeBytes || f.size || 0) >= 100 * 1024 * 1024) counts.large++;
    }
    return counts;
  }, [results]);

  // ═══════════════════════════════════════════════════════════════
  // RENDER
  // ═══════════════════════════════════════════════════════════════
  return (
    <div className="h-full flex flex-col" style={{ background: 'var(--bg-shell)' }}>
      {/* ── Top Bar ──────────────────────────────────────────────── */}
      <header
        className="flex items-center gap-4 px-6 py-3 flex-shrink-0"
        style={{ borderBottom: '1px solid var(--border-subtle)', background: 'var(--bg-surface)' }}
      >
        {/* Logo + Back */}
        <button
          onClick={onBack}
          className="flex items-center gap-2 flex-shrink-0 transition-colors hover:opacity-80"
          title="Back to Search (Esc)"
        >
          <DeepSearchLogo size={28} />
          <span className="text-sm font-light tracking-tight" style={{ color: 'var(--text-primary)' }}>
            Deep<span className="font-semibold">Search</span>
          </span>
        </button>

        {/* Search input */}
        <form onSubmit={handleSubmit} className="flex-1 max-w-2xl">
          <div
            className="flex items-center gap-2 px-4 py-2 rounded-full border transition-all duration-200 focus-within:border-[var(--accent-cyan)] focus-within:shadow-md"
            style={{ background: 'var(--bg-inset)', borderColor: 'var(--border-subtle)' }}
          >
            <Search size={16} style={{ color: 'var(--text-muted)', flexShrink: 0 }} />
            <input
              ref={inputRef}
              type="text"
              value={editQuery}
              onChange={(e) => setEditQuery(e.target.value)}
              placeholder="Search files, folders, content..."
              className="flex-1 bg-transparent outline-none text-sm"
              style={{ color: 'var(--text-primary)' }}
            />
            {editQuery && editQuery !== query && (
              <button
                type="submit"
                className="px-2.5 py-1 rounded-full text-[11px] font-medium"
                style={{ background: 'var(--accent-cyan)', color: '#000' }}
              >
                Search
              </button>
            )}
            {editQuery && (
              <button
                type="button"
                onClick={() => { setEditQuery(''); inputRef.current?.focus(); }}
                className="p-0.5 rounded-full transition-colors hover:bg-[var(--bg-elevated)]"
              >
                <X size={14} style={{ color: 'var(--text-muted)' }} />
              </button>
            )}
          </div>
        </form>

        {/* Dashboard link */}
        <button
          onClick={onOpenDashboard}
          className="text-xs font-medium flex items-center gap-1 flex-shrink-0 transition-colors hover:underline"
          style={{ color: 'var(--accent-cyan)' }}
        >
          Dashboard
          <ArrowRight size={12} />
        </button>
      </header>

      {/* ── Content area ─────────────────────────────────────────── */}
      <div className="flex-1 overflow-y-auto" ref={resultsRef}>
        <div className="max-w-3xl mx-auto px-6 py-5">

          {/* Coverage warning */}
          {isIndexIncomplete && !searching && (
            <div
              className="flex items-center gap-2 px-4 py-2.5 rounded-lg mb-4 text-xs"
              style={{
                background: 'rgba(245,158,11,0.08)',
                border: '1px solid rgba(245,158,11,0.2)',
                color: '#F59E0B',
              }}
            >
              <AlertTriangle size={14} />
              <span>
                Some folders are still being indexed. Results may be incomplete.
              </span>
            </div>
          )}

          {/* Loading state */}
          {searching && (
            <div className="flex flex-col items-center justify-center py-24 gap-4">
              <Loader2 size={32} className="animate-spin" style={{ color: 'var(--accent-cyan)' }} />
              <p className="text-sm" style={{ color: 'var(--text-muted)' }}>
                Searching...
              </p>
            </div>
          )}

          {/* Results */}
          {!searching && results !== null && (
            <>
              {/* Results count + filter chips */}
              <div className="flex items-center justify-between mb-1">
                <p className="text-xs" style={{ color: 'var(--text-muted)' }}>
                  {filtered.length === results.length
                    ? <><span className="font-semibold" style={{ color: 'var(--text-primary)' }}>{results.length}</span> results</>
                    : <><span className="font-semibold" style={{ color: 'var(--text-primary)' }}>{filtered.length}</span> of {results.length} results</>
                  }
                  {query && (
                    <span> for &ldquo;<span style={{ color: 'var(--text-secondary)' }}>{query}</span>&rdquo;</span>
                  )}
                </p>
              </div>

              {/* Filter chips */}
              {results.length > 0 && (
                <div className="flex items-center gap-1.5 mb-5 flex-wrap">
                  {FILTER_CHIPS.map(chip => {
                    const count = filterCounts[chip.filter || 'all'] || 0;
                    if (chip.id !== 'all' && count === 0) return null;
                    const isActive = activeFilter === (chip.filter || 'all');
                    const ChipIcon = chip.icon;
                    return (
                      <button
                        key={chip.id}
                        onClick={() => { setActiveFilter(chip.filter || 'all'); setVisibleCount(50); }}
                        className="flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-medium transition-all duration-150"
                        style={{
                          background: isActive ? 'var(--accent-cyan)' : 'var(--bg-elevated)',
                          color: isActive ? '#000' : 'var(--text-secondary)',
                          border: `1px solid ${isActive ? 'var(--accent-cyan)' : 'var(--border-subtle)'}`,
                        }}
                      >
                        <ChipIcon size={12} />
                        {chip.label}
                        {count > 0 && chip.id !== 'all' && (
                          <span className="ml-0.5 opacity-70">{count}</span>
                        )}
                      </button>
                    );
                  })}
                </div>
              )}

              {/* AI Answer Card */}
              {aiAnswer && (
                <div
                  className="rounded-xl p-4 mb-5"
                  style={{
                    background: 'rgba(123,97,255,0.06)',
                    border: '1px solid rgba(123,97,255,0.15)',
                  }}
                >
                  <div className="flex items-start gap-3">
                    <Sparkles size={18} className="flex-shrink-0 mt-0.5" style={{ color: '#7B61FF' }} />
                    <div>
                      <p className="text-[10px] font-semibold uppercase tracking-wider mb-1" style={{ color: '#7B61FF' }}>
                        AI Answer
                      </p>
                      <p className="text-sm leading-relaxed" style={{ color: 'var(--text-primary)' }}>
                        {aiAnswer}
                      </p>
                    </div>
                  </div>
                </div>
              )}

              {/* Results list */}
              {filtered.length > 0 ? (
                <div className="space-y-1">
                  {filtered.slice(0, visibleCount).map((file, idx) => (
                    <ResultRow
                      key={file.path || file.fullPath || file.id || idx}
                      file={file}
                      index={idx}
                      isSelected={selectedIdx === idx}
                      onSelect={() => setSelectedIdx(idx)}
                      onPreview={() => setPreviewFile(file)}
                      onCopy={() => copy(file.path || file.fullPath)}
                      copiedPath={copiedPath}
                    />
                  ))}
                  {visibleCount < filtered.length && (
                    <div style={{ textAlign: 'center', padding: '20px' }}>
                      <button
                        onClick={() => setVisibleCount(prev => prev + 50)}
                        className="px-6 py-2 rounded-lg text-sm font-medium transition-colors"
                        style={{ background: 'var(--bg-elevated)', color: 'var(--text-secondary)', border: '1px solid var(--border-subtle)' }}
                      >
                        Load more ({filtered.length - visibleCount} remaining)
                      </button>
                    </div>
                  )}
                </div>
              ) : (
                /* Empty / No results */
                <div className="flex flex-col items-center justify-center py-20 gap-3">
                  <Search size={40} style={{ color: 'var(--border-subtle)' }} />
                  <p className="text-base font-medium" style={{ color: 'var(--text-primary)' }}>
                    No results found
                  </p>
                  <p className="text-sm text-center max-w-sm" style={{ color: 'var(--text-muted)' }}>
                    {activeFilter !== 'all'
                      ? `No ${activeFilter} files match your search. Try the "All" filter.`
                      : isIndexIncomplete
                        ? 'Some folders are still being indexed. Results may improve as indexing progresses.'
                        : 'Try different terms or use operators like size:>100MB or ext:pdf'
                    }
                  </p>
                  <button
                    onClick={onBack}
                    className="mt-2 text-xs font-medium flex items-center gap-1 transition-colors hover:underline"
                    style={{ color: 'var(--accent-cyan)' }}
                  >
                    <ArrowLeft size={12} />
                    Back to Search
                  </button>
                </div>
              )}
            </>
          )}
        </div>
      </div>

      {/* ── Footer bar ───────────────────────────────────────────── */}
      <footer
        className="flex items-center justify-between px-6 py-2 flex-shrink-0"
        style={{ borderTop: '1px solid var(--border-subtle)', background: 'var(--bg-surface)' }}
      >
        <button
          onClick={onBack}
          className="text-xs font-medium flex items-center gap-1 transition-colors hover:underline"
          style={{ color: 'var(--text-muted)' }}
        >
          <ArrowLeft size={12} />
          Back to Search
        </button>
        <span className="text-[10px]" style={{ color: 'var(--text-muted)' }}>
          Esc to go back &middot; Ctrl+K to focus search
        </span>
      </footer>

      {/* ── FilePreview modal ────────────────────────────────────── */}
      {previewFile && (
        <FilePreview file={previewFile} onClose={() => setPreviewFile(null)} />
      )}
    </div>
  );
}

// ════════════════════════════════════════════════════════════════════
// ResultRow — Single search result
// ════════════════════════════════════════════════════════════════════
function ResultRow({ file, index, isSelected, onSelect, onPreview, onCopy, copiedPath }) {
  const name = file.name || file.fileName || (file.path || file.fullPath || '').split(/[/\\]/).pop() || 'Unknown';
  const fullPath = file.path || file.fullPath || '';
  const parentPath = fullPath.substring(0, fullPath.length - name.length).replace(/[/\\]$/, '');
  const ext = file.extension || file.ext || name.split('.').pop() || '';
  const size = file.sizeBytes || file.size || 0;
  const modified = file.modified || file.lastModified || file.mtime || null;
  const snippet = file.snippet || file.contentSnippet || null;
  const isAiSurfaced = file._aiSurfaced;
  const isCopied = copiedPath === fullPath;

  return (
    <div
      className="group rounded-lg px-4 py-3 transition-all duration-150 cursor-pointer"
      style={{
        background: isSelected ? 'var(--bg-elevated)' : 'transparent',
        borderLeft: isAiSurfaced ? '2px solid rgba(123,97,255,0.4)' : '2px solid transparent',
      }}
      onClick={onSelect}
      onDoubleClick={onPreview}
    >
      <div className="flex items-start gap-3">
        {/* File icon */}
        <div
          className="w-8 h-8 rounded-lg flex items-center justify-center flex-shrink-0 mt-0.5"
          style={{ background: 'var(--bg-elevated)' }}
        >
          <FileIcon ext={ext} size={16} />
        </div>

        {/* File info */}
        <div className="flex-1 min-w-0">
          <div className="flex items-center gap-2">
            <p className="text-sm font-medium truncate" style={{ color: 'var(--text-primary)' }}>
              {name}
            </p>
            <TypeBadge ext={ext} />
            {isAiSurfaced && (
              <span className="text-[9px] px-1.5 py-0.5 rounded-full" style={{ background: 'rgba(123,97,255,0.12)', color: '#7B61FF' }}>
                AI
              </span>
            )}
          </div>
          <p className="text-xs truncate mt-0.5" style={{ color: 'var(--text-muted)' }}>
            {parentPath}
          </p>
          {snippet && (
            <p className="text-xs mt-1 line-clamp-2 leading-relaxed" style={{ color: 'var(--text-secondary)' }}>
              ...{snippet}...
            </p>
          )}
        </div>

        {/* Metadata + actions */}
        <div className="flex items-center gap-3 flex-shrink-0 ml-2">
          {/* Size + modified */}
          <div className="text-right hidden sm:block">
            <p className="text-xs font-mono" style={{ color: 'var(--text-secondary)' }}>
              {api.formatBytes(size)}
            </p>
            {modified && (
              <p className="text-[10px] flex items-center gap-1 justify-end" style={{ color: 'var(--text-muted)' }}>
                <Clock size={10} />
                {api.timeAgo(modified)}
              </p>
            )}
          </div>

          {/* Action buttons — visible on hover */}
          <div className="flex items-center gap-0.5 opacity-0 group-hover:opacity-100 transition-opacity">
            <ActionButton icon={ExternalLink} label="Open" onClick={(e) => { e.stopPropagation(); window.open(`/api/file/preview?path=${encodeURIComponent(fullPath)}`, '_blank'); }} />
            <ActionButton icon={Eye} label="Preview" onClick={(e) => { e.stopPropagation(); onPreview(); }} />
            <ActionButton icon={FolderOpen} label="Reveal" onClick={(e) => { e.stopPropagation(); /* TODO: reveal in explorer via API */ }} />
            <ActionButton
              icon={Copy}
              label={isCopied ? 'Copied!' : 'Copy Path'}
              onClick={(e) => { e.stopPropagation(); onCopy(); }}
              active={isCopied}
            />
          </div>
        </div>
      </div>
    </div>
  );
}

// ── Action button ──────────────────────────────────────────────────
function ActionButton({ icon: Icon, label, onClick, active }) {
  return (
    <button
      onClick={onClick}
      title={label}
      className="p-1.5 rounded-md transition-colors"
      style={{
        color: active ? 'var(--accent-cyan)' : 'var(--text-muted)',
        background: active ? 'rgba(0,212,255,0.1)' : 'transparent',
      }}
      onMouseEnter={(e) => { if (!active) e.currentTarget.style.background = 'var(--bg-inset)'; }}
      onMouseLeave={(e) => { if (!active) e.currentTarget.style.background = 'transparent'; }}
    >
      <Icon size={14} />
    </button>
  );
}
