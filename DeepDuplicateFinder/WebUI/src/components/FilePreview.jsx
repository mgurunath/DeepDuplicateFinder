import { useState, useEffect, useCallback } from 'react';
import { X, FileText, Image, Archive, Code, Film, Music, File, Tag, Clock, HardDrive, ExternalLink } from 'lucide-react';
import GlassCard from './GlassCard';
import StatusBadge from './StatusBadge';
import { getFilePreview, getFileTags, inspectArchive, formatBytes, timeAgo } from '../api';

/**
 * FilePreview — Lightweight modal for previewing file contents.
 *
 * Supports:
 * - Images: rendered directly from base64
 * - Text/Code: displayed in monospace pre block
 * - Archives: show file listing via inspectArchive
 * - Other: metadata-only display
 *
 * Readiness labels are shown to set expectations:
 * - "Image preview" for images
 * - "Metadata + extracted text" for documents
 * - "Metadata mode" for video/audio
 */
export default function FilePreview({ file, onClose }) {
  const [preview, setPreview] = useState(null);
  const [tags, setTags] = useState([]);
  const [archiveEntries, setArchiveEntries] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const filePath = file?.path || file?.fullPath || '';
  const fileName = file?.name || file?.fileName || filePath.split(/[/\\]/).pop() || 'Unknown';
  const ext = (file?.extension || file?.ext || fileName.split('.').pop() || '').toLowerCase();

  const isImage = ['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'svg', 'ico'].includes(ext);
  const isText = ['txt', 'md', 'csv', 'json', 'xml', 'html', 'css', 'js', 'jsx', 'ts', 'tsx', 'py', 'cs', 'java', 'go', 'rs', 'rb', 'php', 'sh', 'bat', 'yaml', 'yml', 'toml', 'ini', 'cfg', 'log'].includes(ext);
  const isDoc = ['pdf', 'docx', 'xlsx', 'pptx', 'doc', 'xls', 'ppt', 'rtf', 'odt'].includes(ext);
  const isArchive = ['zip', 'rar', '7z', 'tar', 'gz', 'bz2', 'xz', 'iso', 'cab'].includes(ext);
  const isVideo = ['mp4', 'mkv', 'avi', 'mov', 'wmv', 'flv', 'webm'].includes(ext);
  const isAudio = ['mp3', 'wav', 'flac', 'aac', 'ogg', 'wma', 'm4a'].includes(ext);

  // Load preview data
  useEffect(() => {
    if (!filePath) return;
    setLoading(true);
    setError(null);

    const load = async () => {
      try {
        // Load file preview from backend
        const p = await getFilePreview(filePath).catch(() => null);
        setPreview(p);

        // Load tags
        if (file?.id) {
          const t = await getFileTags(file.id).catch(() => []);
          setTags(t || []);
        }

        // Load archive contents
        if (isArchive) {
          const entries = await inspectArchive(filePath).catch(() => null);
          setArchiveEntries(entries);
        }
      } catch (e) {
        setError(e.message || 'Failed to load preview');
      }
      setLoading(false);
    };
    load();
  }, [filePath, file?.id, isArchive]);

  // Close on Escape
  useEffect(() => {
    const handleKey = (e) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', handleKey);
    return () => window.removeEventListener('keydown', handleKey);
  }, [onClose]);

  const getFileIcon = () => {
    if (isImage) return <Image className="w-5 h-5" style={{ color: '#EA4D9B' }} />;
    if (isText || isDoc) return <FileText className="w-5 h-5" style={{ color: '#00D4FF' }} />;
    if (isArchive) return <Archive className="w-5 h-5" style={{ color: '#F59E0B' }} />;
    if (isVideo) return <Film className="w-5 h-5" style={{ color: '#7B61FF' }} />;
    if (isAudio) return <Music className="w-5 h-5" style={{ color: '#14B8A6' }} />;
    return <File className="w-5 h-5" style={{ color: 'var(--text-muted)' }} />;
  };

  const getReadinessLabel = () => {
    if (isImage) return { text: 'Image preview', color: '#00E5A0' };
    if (isText) return { text: 'Full text preview', color: '#00D4FF' };
    if (isDoc) return { text: 'Metadata + extracted text', color: '#F59E0B' };
    if (isArchive) return { text: 'Archive listing', color: '#7B61FF' };
    if (isVideo) return { text: 'Metadata mode', color: '#A8B4D0' };
    if (isAudio) return { text: 'Metadata mode', color: '#A8B4D0' };
    return { text: 'Metadata only', color: 'var(--text-muted)' };
  };

  const readiness = getReadinessLabel();

  return (
    <div
      className="fixed inset-0 z-[100] flex items-center justify-center p-8"
      style={{ background: 'rgba(0,0,0,0.7)', backdropFilter: 'blur(8px)' }}
      onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}
    >
      <div
        className="w-full max-w-3xl max-h-[85vh] rounded-2xl overflow-hidden flex flex-col"
        style={{ background: 'var(--bg-surface)', border: '1px solid var(--border-subtle)' }}
      >
        {/* Header */}
        <div className="flex items-center justify-between px-6 py-4" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
          <div className="flex items-center gap-3 min-w-0">
            {getFileIcon()}
            <div className="min-w-0">
              <h2 className="text-base font-semibold truncate" style={{ color: 'var(--text-primary)' }}>{fileName}</h2>
              <p className="text-xs truncate" style={{ color: 'var(--text-muted)' }}>{filePath}</p>
            </div>
          </div>
          <div className="flex items-center gap-3 flex-shrink-0">
            <span className="text-[10px] px-2 py-1 rounded-full" style={{ color: readiness.color, background: `${readiness.color}15`, border: `1px solid ${readiness.color}30` }}>
              {readiness.text}
            </span>
            <button onClick={onClose} className="p-1.5 rounded-lg transition-colors hover:bg-[var(--bg-inset)]">
              <X className="w-4 h-4" style={{ color: 'var(--text-muted)' }} />
            </button>
          </div>
        </div>

        {/* Content */}
        <div className="flex-1 overflow-y-auto p-6">
          {loading ? (
            <div className="flex flex-col items-center justify-center py-16 gap-4">
              <div className="w-8 h-8 border-2 border-t-[var(--accent-cyan)] border-[var(--border-subtle)] rounded-full animate-spin" />
              <p className="text-sm" style={{ color: 'var(--text-muted)' }}>Loading preview...</p>
            </div>
          ) : (
            <div className="space-y-6">
              {/* Metadata Grid */}
              <div className="grid grid-cols-4 gap-4">
                <MetadataItem icon={HardDrive} label="Size" value={formatBytes(file?.sizeBytes || file?.size || preview?.size || 0)} />
                <MetadataItem icon={FileText} label="Type" value={`.${ext}` || 'Unknown'} />
                <MetadataItem icon={Clock} label="Modified" value={file?.modified ? timeAgo(file.modified) : preview?.modified ? timeAgo(preview.modified) : 'Unknown'} />
                <MetadataItem icon={Tag} label="Category" value={file?.category || (isImage ? 'Image' : isDoc ? 'Document' : isText ? 'Code/Text' : isArchive ? 'Archive' : isVideo ? 'Video' : 'File')} />
              </div>

              {/* Tags */}
              {tags.length > 0 && (
                <div className="flex items-center gap-2 flex-wrap">
                  <Tag className="w-3.5 h-3.5" style={{ color: 'var(--text-muted)' }} />
                  {tags.map((tag, i) => (
                    <span key={i} className="text-[10px] px-2 py-0.5 rounded-full" style={{
                      background: 'rgba(123,97,255,0.15)', color: '#7B61FF', border: '1px solid rgba(123,97,255,0.3)',
                    }}>
                      {typeof tag === 'string' ? tag : tag.name || tag.label || ''}
                      {tag.confidence != null && <span className="ml-1 opacity-60">{Math.round(tag.confidence * 100)}%</span>}
                    </span>
                  ))}
                </div>
              )}

              {/* Image Preview */}
              {isImage && preview?.content && (
                <div className="rounded-xl overflow-hidden" style={{ background: 'var(--bg-inset)' }}>
                  <img
                    src={`data:${preview.mimeType || 'image/jpeg'};base64,${preview.content}`}
                    alt={fileName}
                    className="max-w-full max-h-[400px] mx-auto object-contain"
                  />
                </div>
              )}

              {/* Text/Code Preview */}
              {(isText || isDoc) && preview?.content && (
                <div className="rounded-xl overflow-hidden" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>
                  <div className="px-4 py-2 flex items-center justify-between" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
                    <span className="text-xs font-medium" style={{ color: 'var(--text-muted)' }}>
                      {isDoc ? 'Extracted Text' : 'File Content'}
                    </span>
                    <span className="text-[10px]" style={{ color: 'var(--text-muted)' }}>
                      {preview.content.length > 50000 ? 'Truncated to 50KB' : `${preview.content.length} chars`}
                    </span>
                  </div>
                  <pre className="p-4 text-xs font-mono overflow-x-auto max-h-[400px] whitespace-pre-wrap" style={{ color: 'var(--text-secondary)' }}>
                    {preview.content}
                  </pre>
                </div>
              )}

              {/* Archive Listing */}
              {isArchive && archiveEntries && (
                <div className="rounded-xl overflow-hidden" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>
                  <div className="px-4 py-2" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
                    <span className="text-xs font-medium" style={{ color: 'var(--text-muted)' }}>
                      Archive Contents ({Array.isArray(archiveEntries) ? archiveEntries.length : archiveEntries?.entries?.length || 0} entries)
                    </span>
                  </div>
                  <div className="max-h-[400px] overflow-y-auto">
                    {(Array.isArray(archiveEntries) ? archiveEntries : archiveEntries?.entries || []).map((entry, i) => (
                      <div key={i} className="flex items-center justify-between px-4 py-2 text-xs" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
                        <span className="truncate flex-1" style={{ color: 'var(--text-secondary)' }}>
                          {entry.name || entry.path || entry}
                        </span>
                        {(entry.size || entry.sizeBytes) && (
                          <span className="ml-4 font-mono flex-shrink-0" style={{ color: 'var(--text-muted)' }}>
                            {formatBytes(entry.size || entry.sizeBytes)}
                          </span>
                        )}
                      </div>
                    ))}
                  </div>
                </div>
              )}

              {/* Fallback: no preview content available */}
              {!preview?.content && !archiveEntries && !loading && (
                <GlassCard className="p-6 text-center">
                  {getFileIcon()}
                  <p className="text-sm mt-3" style={{ color: 'var(--text-secondary)' }}>
                    {error ? `Preview unavailable: ${error}` : 'Preview not available for this file type'}
                  </p>
                  <p className="text-xs mt-1" style={{ color: 'var(--text-muted)' }}>
                    File metadata is shown above. Content preview requires the backend preview endpoint.
                  </p>
                </GlassCard>
              )}

              {/* Content snippet from search (fallback when no backend preview) */}
              {!preview?.content && (file?.snippet || file?.contentSnippet) && (
                <div className="rounded-xl overflow-hidden" style={{ background: 'var(--bg-inset)', border: '1px solid var(--border-subtle)' }}>
                  <div className="px-4 py-2" style={{ borderBottom: '1px solid var(--border-subtle)' }}>
                    <span className="text-xs font-medium" style={{ color: 'var(--text-muted)' }}>Search Snippet</span>
                  </div>
                  <p className="p-4 text-xs" style={{ color: 'var(--text-secondary)' }}>
                    ...{file.snippet || file.contentSnippet}...
                  </p>
                </div>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

function MetadataItem({ icon: Icon, label, value }) {
  return (
    <GlassCard className="p-3 text-center">
      <Icon className="w-4 h-4 mx-auto mb-1" style={{ color: 'var(--accent-cyan)' }} />
      <p className="text-[10px] mb-0.5" style={{ color: 'var(--text-muted)' }}>{label}</p>
      <p className="text-xs font-medium truncate" style={{ color: 'var(--text-primary)' }}>{value}</p>
    </GlassCard>
  );
}
