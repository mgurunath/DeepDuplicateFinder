import { useState, useEffect } from 'react';
import { X, ArrowLeftRight, CheckCircle, Trash2, FileText, Image, File } from 'lucide-react';
import GlassCard from './GlassCard';
import Button from './Button';
import { getFilePreview, formatBytes, timeAgo } from '../api';

/**
 * ComparisonView — Side-by-side comparison for near-duplicate files.
 *
 * For images: visual side-by-side comparison
 * For text: content snippets from both files
 * For other: metadata comparison
 *
 * Action buttons: Keep Left / Keep Right / Keep Both
 */
export default function ComparisonView({ fileA, fileB, similarity, onClose, onKeep }) {
  const [previewA, setPreviewA] = useState(null);
  const [previewB, setPreviewB] = useState(null);
  const [loading, setLoading] = useState(true);

  const nameA = fileA?.name || fileA?.fileName || (fileA?.path || '').split(/[/\\]/).pop() || 'File A';
  const nameB = fileB?.name || fileB?.fileName || (fileB?.path || '').split(/[/\\]/).pop() || 'File B';
  const pathA = fileA?.path || fileA?.fullPath || '';
  const pathB = fileB?.path || fileB?.fullPath || '';
  const extA = (fileA?.extension || nameA.split('.').pop() || '').toLowerCase();
  const extB = (fileB?.extension || nameB.split('.').pop() || '').toLowerCase();
  const isImageA = ['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'svg'].includes(extA);
  const isImageB = ['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'svg'].includes(extB);

  const similarityPct = typeof similarity === 'number'
    ? similarity > 1 ? similarity : Math.round(similarity * 100)
    : null;

  // Load previews
  useEffect(() => {
    setLoading(true);
    Promise.all([
      pathA ? getFilePreview(pathA).catch(() => null) : Promise.resolve(null),
      pathB ? getFilePreview(pathB).catch(() => null) : Promise.resolve(null),
    ]).then(([a, b]) => {
      setPreviewA(a);
      setPreviewB(b);
      setLoading(false);
    });
  }, [pathA, pathB]);

  // Close on Escape
  useEffect(() => {
    const handleKey = (e) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', handleKey);
    return () => window.removeEventListener('keydown', handleKey);
  }, [onClose]);

  const getIcon = (ext) => {
    if (['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'svg'].includes(ext)) return <Image className="w-4 h-4" style={{ color: '#EA4D9B' }} />;
    if (['txt', 'md', 'csv', 'json', 'xml', 'html', 'js', 'py', 'cs', 'java'].includes(ext)) return <FileText className="w-4 h-4" style={{ color: '#00D4FF' }} />;
    return <File className="w-4 h-4" style={{ color: 'var(--text-muted)' }} />;
  };

  return (
    <div
      className="fixed inset-0 z-[100] flex items-center justify-center p-6"
      style={{ background: 'rgba(0,0,0,0.75)', backdropFilter: 'blur(8px)' }}
      onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}
    >
      <div
        className="w-full max-w-5xl max-h-[90vh] rounded-2xl overflow-hidden flex flex-col"
        style={{ background: 'var(--bg-surface)', border: '1px solid var(--border-subtle)' }}
      >
        {/* Header */}
        <div className="flex items-center justify-between px-6 py-4" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
          <div className="flex items-center gap-3">
            <ArrowLeftRight className="w-5 h-5" style={{ color: 'var(--accent-cyan)' }} />
            <h2 className="text-base font-semibold" style={{ color: 'var(--text-primary)' }}>Compare Files</h2>
            {similarityPct != null && (
              <span className="text-xs px-2.5 py-1 rounded-full font-medium" style={{
                background: similarityPct >= 90 ? 'rgba(244,63,94,0.15)' : similarityPct >= 70 ? 'rgba(245,158,11,0.15)' : 'rgba(0,212,255,0.15)',
                color: similarityPct >= 90 ? '#F43F5E' : similarityPct >= 70 ? '#F59E0B' : '#00D4FF',
                border: `1px solid ${similarityPct >= 90 ? 'rgba(244,63,94,0.3)' : similarityPct >= 70 ? 'rgba(245,158,11,0.3)' : 'rgba(0,212,255,0.3)'}`,
              }}>
                {similarityPct}% similar
              </span>
            )}
          </div>
          <button onClick={onClose} className="p-1.5 rounded-lg transition-colors hover:bg-[var(--bg-inset)]">
            <X className="w-4 h-4" style={{ color: 'var(--text-muted)' }} />
          </button>
        </div>

        {/* Content: Side by Side */}
        <div className="flex-1 overflow-y-auto">
          {loading ? (
            <div className="flex items-center justify-center py-20 gap-4">
              <div className="w-8 h-8 border-2 border-t-[var(--accent-cyan)] border-[var(--border-subtle)] rounded-full animate-spin" />
              <p className="text-sm" style={{ color: 'var(--text-muted)' }}>Loading previews...</p>
            </div>
          ) : (
            <div className="grid grid-cols-2 gap-px" style={{ background: 'var(--border-subtle)' }}>
              {/* Left panel */}
              <FilePanel
                file={fileA}
                name={nameA}
                path={pathA}
                ext={extA}
                preview={previewA}
                isImage={isImageA}
                icon={getIcon(extA)}
                label="A"
              />
              {/* Right panel */}
              <FilePanel
                file={fileB}
                name={nameB}
                path={pathB}
                ext={extB}
                preview={previewB}
                isImage={isImageB}
                icon={getIcon(extB)}
                label="B"
              />
            </div>
          )}
        </div>

        {/* Actions */}
        <div className="flex items-center justify-center gap-4 px-6 py-4" style={{ borderTop: '1px solid var(--border-subtle)' }}>
          <Button
            variant="success"
            size="md"
            onClick={() => onKeep?.('left')}
          >
            <CheckCircle className="w-4 h-4" />
            Keep Left
          </Button>
          <Button
            variant="secondary"
            size="md"
            onClick={() => onKeep?.('both')}
          >
            Keep Both
          </Button>
          <Button
            variant="success"
            size="md"
            onClick={() => onKeep?.('right')}
          >
            <CheckCircle className="w-4 h-4" />
            Keep Right
          </Button>
        </div>
      </div>
    </div>
  );
}

function FilePanel({ file, name, path, ext, preview, isImage, icon, label }) {
  return (
    <div className="p-5" style={{ background: 'var(--bg-surface)' }}>
      {/* File header */}
      <div className="flex items-center gap-3 mb-4">
        <div className="w-8 h-8 rounded-lg flex items-center justify-center" style={{ background: 'var(--bg-inset)' }}>
          {icon}
        </div>
        <div className="min-w-0 flex-1">
          <p className="text-sm font-medium truncate" style={{ color: 'var(--text-primary)' }}>{name}</p>
          <p className="text-xs truncate" style={{ color: 'var(--text-muted)' }}>{path}</p>
        </div>
        <span className="text-[10px] font-bold w-6 h-6 rounded-full flex items-center justify-center" style={{
          background: 'rgba(0,212,255,0.15)', color: 'var(--accent-cyan)', border: '1px solid rgba(0,212,255,0.3)',
        }}>
          {label}
        </span>
      </div>

      {/* Metadata */}
      <div className="grid grid-cols-3 gap-3 mb-4">
        <div className="text-center p-2 rounded-lg" style={{ background: 'var(--bg-inset)' }}>
          <p className="text-[10px]" style={{ color: 'var(--text-muted)' }}>Size</p>
          <p className="text-xs font-medium" style={{ color: 'var(--text-primary)' }}>
            {formatBytes(file?.sizeBytes || file?.size || preview?.size || 0)}
          </p>
        </div>
        <div className="text-center p-2 rounded-lg" style={{ background: 'var(--bg-inset)' }}>
          <p className="text-[10px]" style={{ color: 'var(--text-muted)' }}>Type</p>
          <p className="text-xs font-medium" style={{ color: 'var(--text-primary)' }}>.{ext}</p>
        </div>
        <div className="text-center p-2 rounded-lg" style={{ background: 'var(--bg-inset)' }}>
          <p className="text-[10px]" style={{ color: 'var(--text-muted)' }}>Modified</p>
          <p className="text-xs font-medium" style={{ color: 'var(--text-primary)' }}>
            {file?.modified ? timeAgo(file.modified) : preview?.modified ? timeAgo(preview.modified) : '—'}
          </p>
        </div>
      </div>

      {/* Preview content */}
      <div className="rounded-xl overflow-hidden" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>
        {isImage && preview?.content ? (
          <img
            src={`data:${preview.mimeType || 'image/jpeg'};base64,${preview.content}`}
            alt={name}
            className="w-full max-h-[300px] object-contain"
          />
        ) : preview?.content ? (
          <pre className="p-3 text-xs font-mono overflow-x-auto max-h-[300px] whitespace-pre-wrap" style={{ color: 'var(--text-secondary)' }}>
            {preview.content.slice(0, 5000)}
            {preview.content.length > 5000 && '\n\n... (truncated)'}
          </pre>
        ) : (file?.snippet || file?.contentSnippet) ? (
          <div className="p-3">
            <p className="text-[10px] mb-1" style={{ color: 'var(--text-muted)' }}>Search Snippet</p>
            <p className="text-xs" style={{ color: 'var(--text-secondary)' }}>...{file.snippet || file.contentSnippet}...</p>
          </div>
        ) : (
          <div className="p-6 text-center">
            <File className="w-8 h-8 mx-auto mb-2" style={{ color: 'var(--text-muted)' }} />
            <p className="text-xs" style={{ color: 'var(--text-muted)' }}>No preview available</p>
          </div>
        )}
      </div>
    </div>
  );
}
