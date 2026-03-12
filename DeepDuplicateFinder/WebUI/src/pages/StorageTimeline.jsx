import { HardDrive, Database, FolderOpen, Layers, Undo2, BarChart3, TrendingUp } from 'lucide-react';
import GlassCard from '../components/GlassCard';
import { useData } from '../DataContext';
import { formatBytes, formatNumber } from '../api';

const categoryColors = [
  '#00E5A0', '#00D4FF', '#EA4D9B', '#FFD93D', '#7B61FF',
  '#F59E0B', '#F43F5E', '#6366F1', '#14B8A6', '#A855F7',
];

function driveBarColor(pct) {
  if (pct > 85) return '#F43F5E';
  if (pct > 70) return '#F59E0B';
  return '#00E5A0';
}

export default function StorageTimeline() {
  const { storageStatus, contentCategories, stats, scanHistory, smartFolders } = useData();

  const drives = storageStatus?.drives || [];
  const undoCount = storageStatus?.undoCount || 0;

  /* ── File Type Breakdown — compute totals for stacked bar ── */
  const categories = (contentCategories || []).filter(c => c && c.sizeBytes > 0);
  const totalCategoryBytes = categories.reduce((s, c) => s + (c.sizeBytes || 0), 0);

  /* ── Scan History — build points for line chart ── */
  const historyPoints = (scanHistory || [])
    .filter(h => h && (h.filesScanned != null || h.totalFiles != null))
    .map(h => ({
      label: h.startedAt || h.timestamp || '',
      value: h.filesScanned ?? h.totalFiles ?? 0,
    }));

  /* ── Duplicate Impact ── */
  const duplicateBytes = stats?.totalSizeBytes || 0;
  const exactGroups = stats?.exactDuplicateGroups || 0;
  const totalFiles = stats?.totalFiles || 0;

  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* ─── Header ────────────────────────────────────────────── */}
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-[#F0F4FF] flex items-center gap-3">
          <HardDrive className="w-8 h-8" />
          Storage &amp; Drives
        </h1>
        <p className="text-[#A8B4D0] mt-1">
          Current storage state, file composition, and scan trends
        </p>
      </div>

      {/* ─── Drive Overview Cards ──────────────────────────────── */}
      {drives.length > 0 ? (
        <div className="grid grid-cols-3 gap-4 mb-6">
          {drives.map((drive, idx) => {
            const total = drive.total || 1;
            const used = drive.used || 0;
            const free = drive.free || 0;
            const pct = Math.round((used / total) * 100);
            const barColor = driveBarColor(pct);
            const label = drive.root || drive.name || drive.mountPoint || `Drive ${idx + 1}`;

            return (
              <GlassCard key={label + idx} className="p-5" hover>
                <div className="flex items-center gap-3 mb-3">
                  <div
                    className="w-10 h-10 rounded-xl flex items-center justify-center"
                    style={{ background: 'rgba(0,212,255,0.12)' }}
                  >
                    <HardDrive className="w-5 h-5 text-[#00D4FF]" />
                  </div>
                  <div className="flex-1 min-w-0">
                    <h3 className="text-[#F0F4FF] font-bold text-sm truncate">{label}</h3>
                    <p className="text-[#5E6B8A] text-xs">{formatBytes(total)} total</p>
                  </div>
                  <span
                    className="text-xs font-bold px-2 py-0.5 rounded-full"
                    style={{
                      background: `${barColor}22`,
                      color: barColor,
                    }}
                  >
                    {pct}%
                  </span>
                </div>

                {/* Progress bar */}
                <div className="h-2 bg-[#141B2D] rounded-full overflow-hidden mb-3">
                  <div
                    className="h-full rounded-full transition-all duration-500"
                    style={{ width: `${pct}%`, backgroundColor: barColor }}
                  />
                </div>

                <div className="flex justify-between text-xs">
                  <span className="text-[#A8B4D0]">
                    Used: <span className="text-[#F0F4FF] font-semibold">{formatBytes(used)}</span>
                  </span>
                  <span className="text-[#A8B4D0]">
                    Free: <span className="text-[#F0F4FF] font-semibold">{formatBytes(free)}</span>
                  </span>
                </div>
              </GlassCard>
            );
          })}
        </div>
      ) : (
        <GlassCard className="p-6 mb-6 text-center">
          <HardDrive className="w-8 h-8 mx-auto mb-2" style={{ color: '#5E6B8A', opacity: 0.4 }} />
          <p className="text-sm text-[#A8B4D0]">No drive information available</p>
          <p className="text-xs text-[#5E6B8A] mt-1">Run a scan to detect storage devices</p>
        </GlassCard>
      )}

      {/* ─── File Type Breakdown ───────────────────────────────── */}
      <GlassCard className="p-5 mb-6">
        <div className="flex items-center gap-2 mb-4">
          <Database className="w-5 h-5 text-[#00D4FF]" />
          <h2 className="text-[#F0F4FF] font-bold text-lg">File Type Breakdown</h2>
        </div>

        {categories.length > 0 ? (
          <>
            {/* Stacked horizontal bar */}
            <svg width="100%" height="28" className="rounded-lg overflow-hidden mb-4">
              {(() => {
                let offset = 0;
                return categories.map((cat, i) => {
                  const widthPct = totalCategoryBytes > 0
                    ? (cat.sizeBytes / totalCategoryBytes) * 100
                    : 0;
                  const x = offset;
                  offset += widthPct;
                  return (
                    <rect
                      key={cat.category || i}
                      x={`${x}%`}
                      y="0"
                      width={`${widthPct}%`}
                      height="28"
                      fill={categoryColors[i % categoryColors.length]}
                      rx={i === 0 ? 6 : 0}
                    />
                  );
                });
              })()}
            </svg>

            {/* Legend */}
            <div className="flex flex-wrap gap-x-5 gap-y-2">
              {categories.map((cat, i) => {
                const pct = totalCategoryBytes > 0
                  ? ((cat.sizeBytes / totalCategoryBytes) * 100).toFixed(1)
                  : '0';
                return (
                  <div key={cat.category || i} className="flex items-center gap-2">
                    <div
                      className="w-2.5 h-2.5 rounded-full"
                      style={{ backgroundColor: categoryColors[i % categoryColors.length] }}
                    />
                    <span className="text-[#A8B4D0] text-xs">{cat.category}</span>
                    <span className="text-[#F0F4FF] text-xs font-semibold">
                      {formatBytes(cat.sizeBytes)}
                    </span>
                    <span className="text-[#5E6B8A] text-[10px]">({pct}%)</span>
                  </div>
                );
              })}
            </div>
          </>
        ) : (
          <p className="text-sm text-[#5E6B8A] text-center py-4">
            No content category data available yet
          </p>
        )}
      </GlassCard>

      {/* ─── Duplicate Impact ──────────────────────────────────── */}
      <GlassCard className="p-5 mb-6">
        <div className="flex items-center gap-2 mb-4">
          <Layers className="w-5 h-5 text-[#EA4D9B]" />
          <h2 className="text-[#F0F4FF] font-bold text-lg">Duplicate Impact</h2>
        </div>

        <div className="grid grid-cols-3 gap-4">
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl text-center">
            <div className="text-2xl font-bold text-[#EA4D9B]">{formatBytes(duplicateBytes)}</div>
            <div className="text-xs text-[#5E6B8A] mt-1">Space Wasted by Duplicates</div>
          </div>
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl text-center">
            <div className="text-2xl font-bold text-[#00D4FF]">{formatNumber(exactGroups)}</div>
            <div className="text-xs text-[#5E6B8A] mt-1">Duplicate Groups</div>
          </div>
          <div className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl text-center">
            <div className="text-2xl font-bold text-[#00E5A0]">{formatNumber(totalFiles)}</div>
            <div className="text-xs text-[#5E6B8A] mt-1">Total Indexed Files</div>
          </div>
        </div>

        {duplicateBytes > 0 && totalFiles > 0 && (
          <div className="mt-4 flex items-center gap-3">
            <div className="flex-1 h-1.5 bg-[#141B2D] rounded-full overflow-hidden">
              <div
                className="h-full rounded-full bg-gradient-to-r from-[#EA4D9B] to-[#F43F5E]"
                style={{
                  width: `${Math.min(100, (exactGroups / Math.max(totalFiles, 1)) * 100).toFixed(1)}%`,
                }}
              />
            </div>
            <span className="text-[#5E6B8A] text-xs whitespace-nowrap">
              {((exactGroups / Math.max(totalFiles, 1)) * 100).toFixed(1)}% duplicate ratio
            </span>
          </div>
        )}
      </GlassCard>

      {/* ─── Scan History Trend ────────────────────────────────── */}
      <GlassCard className="p-5 mb-6">
        <div className="flex items-center gap-2 mb-4">
          <TrendingUp className="w-5 h-5 text-[#7B61FF]" />
          <h2 className="text-[#F0F4FF] font-bold text-lg">Scan History Trend</h2>
        </div>

        {historyPoints.length >= 2 ? (
          <div className="relative">
            <svg viewBox="0 0 600 200" className="w-full" style={{ height: 200 }}>
              {/* Grid lines */}
              {[0, 1, 2, 3, 4].map(i => (
                <line
                  key={`grid-${i}`}
                  x1="40"
                  y1={20 + i * 40}
                  x2="580"
                  y2={20 + i * 40}
                  stroke="#1E293B"
                  strokeWidth="1"
                />
              ))}

              {/* Line chart */}
              {(() => {
                const maxVal = Math.max(...historyPoints.map(p => p.value), 1);
                const points = historyPoints.map((p, i) => {
                  const x = 40 + (i / (historyPoints.length - 1)) * 540;
                  const y = 180 - ((p.value / maxVal) * 160);
                  return { x, y, value: p.value, label: p.label };
                });

                const pathD = points
                  .map((p, i) => `${i === 0 ? 'M' : 'L'} ${p.x} ${p.y}`)
                  .join(' ');

                const areaD = pathD
                  + ` L ${points[points.length - 1].x} 180 L ${points[0].x} 180 Z`;

                return (
                  <>
                    {/* Area fill */}
                    <path d={areaD} fill="url(#trendGradient)" opacity="0.3" />
                    {/* Line */}
                    <path d={pathD} fill="none" stroke="#7B61FF" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round" />
                    {/* Dots */}
                    {points.map((p, i) => (
                      <circle key={i} cx={p.x} cy={p.y} r="4" fill="#7B61FF" stroke="#0C1018" strokeWidth="2" />
                    ))}
                    {/* Value labels */}
                    {points.map((p, i) => (
                      <text
                        key={`lbl-${i}`}
                        x={p.x}
                        y={p.y - 12}
                        textAnchor="middle"
                        fill="#A8B4D0"
                        fontSize="10"
                        fontWeight="600"
                      >
                        {formatNumber(p.value)}
                      </text>
                    ))}
                  </>
                );
              })()}

              <defs>
                <linearGradient id="trendGradient" x1="0" y1="0" x2="0" y2="1">
                  <stop offset="0%" stopColor="#7B61FF" stopOpacity="0.5" />
                  <stop offset="100%" stopColor="#7B61FF" stopOpacity="0" />
                </linearGradient>
              </defs>
            </svg>

            {/* X-axis labels */}
            <div className="flex justify-between px-10 mt-1">
              {historyPoints.map((p, i) => (
                <span key={i} className="text-[9px] text-[#5E6B8A] truncate max-w-[80px]">
                  {p.label ? new Date(p.label).toLocaleDateString() : `Scan ${i + 1}`}
                </span>
              ))}
            </div>
          </div>
        ) : (
          <div className="text-center py-8">
            <BarChart3 className="w-10 h-10 mx-auto mb-3" style={{ color: '#5E6B8A', opacity: 0.4 }} />
            <p className="text-sm text-[#A8B4D0]">Run more scans to see trends</p>
            <p className="text-xs text-[#5E6B8A] mt-1">
              At least 2 completed scans are needed to display the trend line
            </p>
          </div>
        )}
      </GlassCard>

      {/* ─── Smart Folder Summary ──────────────────────────────── */}
      <GlassCard className="p-5 mb-6">
        <div className="flex items-center gap-2 mb-4">
          <FolderOpen className="w-5 h-5 text-[#FFD93D]" />
          <h2 className="text-[#F0F4FF] font-bold text-lg">Smart Folders</h2>
        </div>

        {(smartFolders || []).length > 0 ? (
          <div className="grid grid-cols-3 gap-3">
            {smartFolders.map((sf, i) => (
              <div
                key={sf.name || sf.id || i}
                className="bg-[rgba(20,27,45,0.5)] p-4 rounded-xl flex items-center gap-3 transition-all hover:bg-[rgba(20,27,45,0.7)]"
              >
                <div
                  className="w-9 h-9 rounded-lg flex items-center justify-center flex-shrink-0"
                  style={{ background: 'rgba(255,217,61,0.12)' }}
                >
                  <FolderOpen className="w-4 h-4 text-[#FFD93D]" />
                </div>
                <div className="flex-1 min-w-0">
                  <h4 className="text-[#F0F4FF] text-sm font-semibold truncate">
                    {sf.name || sf.label || 'Unnamed'}
                  </h4>
                  <p className="text-[#5E6B8A] text-xs">
                    {formatNumber(sf.fileCount ?? sf.count ?? 0)} files
                  </p>
                </div>
              </div>
            ))}
          </div>
        ) : (
          <p className="text-sm text-[#5E6B8A] text-center py-4">
            No smart folders configured
          </p>
        )}
      </GlassCard>

      {/* ─── Undo Buffer ───────────────────────────────────────── */}
      {undoCount > 0 && (
        <GlassCard className="p-4 flex items-center gap-3" glass="strong">
          <div
            className="w-10 h-10 rounded-xl flex items-center justify-center flex-shrink-0"
            style={{ background: 'rgba(123,97,255,0.15)' }}
          >
            <Undo2 className="w-5 h-5 text-[#7B61FF]" />
          </div>
          <div className="flex-1">
            <span className="text-sm font-semibold text-[#F0F4FF]">
              {undoCount} {undoCount === 1 ? 'file' : 'files'} can be recovered
            </span>
            <p className="text-xs text-[#5E6B8A] mt-0.5">
              Recently deleted files are held in the undo buffer and can be restored within the retention window.
            </p>
          </div>
          <div
            className="text-[10px] font-bold px-3 py-1.5 rounded-full flex-shrink-0"
            style={{ background: 'rgba(123,97,255,0.15)', color: '#7B61FF' }}
          >
            RECOVERABLE
          </div>
        </GlassCard>
      )}
    </div>
  );
}
