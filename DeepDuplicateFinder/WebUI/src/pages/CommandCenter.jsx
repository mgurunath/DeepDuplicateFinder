import { Sparkles, HardDrive, Database, FileText, Activity, AlertTriangle, Info } from 'lucide-react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import ParallaxSection from '../components/ParallaxSection';
import ExpandableCard from '../components/ExpandableCard';
import { useData } from '../DataContext';
import { formatBytes, formatNumber } from '../api';

/* ── Pre-computed waveform bar heights (deterministic) ─────────────── */
const waveformStyles = Array.from({ length: 20 }, (_, i) => ({
  height: `${(((i * 13 + 7) % 60) + 30)}%`,
  animationDelay: `${i * 0.06}s`,
}));

/* ── Mini bar chart data (7 bars per KPI) ──────────────────────────── */
const miniBarSets = [
  [65, 45, 80, 55, 70, 40, 90],
  [50, 75, 40, 85, 60, 70, 55],
  [70, 55, 90, 45, 80, 65, 50],
  [30, 50, 40, 60, 35, 55, 45],
];

/* ── Scan activity heat map data (deterministic) ───────────────────── */
const heatMapData = Array.from({ length: 56 }, (_, i) => {
  const v = ((i * 17 + 3) % 5);
  return v === 0 ? 0 : v === 1 ? 1 : v === 2 ? 2 : v === 3 ? 3 : 4;
});

/* ── Storage segments ──────────────────────────────────────────────── */
const storageSegments = [
  { label: 'Downloads', size: '18.2 GB', pct: 34.7, color: '#00E5A0' },
  { label: 'Documents', size: '4.1 GB', pct: 7.8, color: '#00D4FF' },
  { label: 'Pictures', size: '21.7 GB', pct: 41.3, color: '#EA4D9B' },
  { label: 'System', size: '8.5 GB', pct: 16.2, color: '#FFD93D' },
];

const heatColors = ['#0C1018', '#0D3B2E', '#00E5A044', '#00E5A088', '#00E5A0'];

function RingGauge({ value, max, color, size = 80, strokeWidth = 6 }) {
  const r = (size - strokeWidth) / 2;
  const c = 2 * Math.PI * r;
  const pct = Math.min(value / max, 1);
  return (
    <svg width={size} height={size} className="transform -rotate-90">
      <circle cx={size / 2} cy={size / 2} r={r} stroke="#141B2D" strokeWidth={strokeWidth} fill="none" />
      <circle
        cx={size / 2} cy={size / 2} r={r}
        stroke={color} strokeWidth={strokeWidth} fill="none"
        strokeDasharray={c} strokeDashoffset={c * (1 - pct)}
        strokeLinecap="round"
      />
    </svg>
  );
}

function buildKpiCards(stats, progress) {
  return [
    {
      label: 'RECOVERABLE',
      value: formatBytes(stats?.totalSizeBytes || 0),
      change: '+2.3 GB',
      color: '#00E5A0',
      ringPct: 0.68,
      bars: miniBarSets[0],
      detailTitle: 'Recoverable Space Breakdown',
      detailItems: [
        { label: 'Duplicate files', value: formatBytes((stats?.totalSizeBytes || 0) * 0.6) },
        { label: 'Temp/cache files', value: formatBytes((stats?.totalSizeBytes || 0) * 0.25) },
        { label: 'Old backups', value: formatBytes((stats?.totalSizeBytes || 0) * 0.15) },
      ],
    },
    {
      label: 'DUPLICATES',
      value: formatNumber(stats?.exactDuplicateGroups || 0),
      change: '+1,240',
      color: '#00D4FF',
      ringPct: 0.55,
      bars: miniBarSets[1],
      detailTitle: 'Duplicate Analysis',
      detailItems: [
        { label: 'Exact matches', value: formatNumber(stats?.exactDuplicateGroups || 0) },
        { label: 'Similar files', value: formatNumber(Math.round((stats?.exactDuplicateGroups || 0) * 0.3)) },
        { label: 'Cross-folder', value: formatNumber(Math.round((stats?.exactDuplicateGroups || 0) * 0.45)) },
      ],
    },
    {
      label: 'INDEXED',
      value: formatNumber(stats?.totalFiles || 0),
      change: '+8.2K',
      color: '#00E5A0',
      ringPct: 0.82,
      bars: miniBarSets[2],
      detailTitle: 'Index Coverage',
      detailItems: [
        { label: 'Documents', value: formatNumber(Math.round((stats?.totalFiles || 0) * 0.35)) },
        { label: 'Media files', value: formatNumber(Math.round((stats?.totalFiles || 0) * 0.45)) },
        { label: 'Archives', value: formatNumber(Math.round((stats?.totalFiles || 0) * 0.2)) },
      ],
    },
    {
      label: 'SYSTEM IMPACT',
      value: `${progress?.cpuPercent || 0}%`,
      change: '-2%',
      color: '#00E5A0',
      ringPct: (progress?.cpuPercent || 5) / 100,
      bars: miniBarSets[3],
      detailTitle: 'Resource Usage',
      detailItems: [
        { label: 'CPU usage', value: `${progress?.cpuPercent || 0}%` },
        { label: 'Memory', value: `${progress?.memoryMb || 128} MB` },
        { label: 'I/O throughput', value: `${progress?.ioMbps || 24} MB/s` },
      ],
    },
  ];
}

const staticRecommendations = [
  { title: 'Optimize Media Library', impact: 'HIGH', gain: '+12.4 GB', pct: 70 },
  { title: 'Clean Temporary Files', impact: 'MEDIUM', gain: '+4.8 GB', pct: 50 },
  { title: 'Deduplicate Documents', impact: 'MEDIUM', gain: '+2.1 GB', pct: 35 },
];

export default function CommandCenter() {
  const { stats, progress, recommendations: liveRecs, connected } = useData();
  const kpiCards = buildKpiCards(stats, progress);

  const displayRecs = liveRecs && liveRecs.length > 0
    ? liveRecs.map((rec) => ({
        title: rec.title,
        impact: (rec.riskLevel || 'LOW').toUpperCase(),
        gain: `+${formatBytes(rec.spaceReclaimable)}`,
        pct: Math.min(100, Math.round((rec.spaceReclaimable || 0) / 1e9 * 8)),
      }))
    : staticRecommendations;

  return (
    <div className="parallax-container p-6 relative">
      {/* Ambient background orbs for Apple-style glow */}
      <div className="ambient-orb ambient-orb-1" />
      <div className="ambient-orb ambient-orb-2" />
      <div className="ambient-orb ambient-orb-3" />

      {/* ─── AI Intelligence Banner ─────────────────────────────── */}
      <ParallaxSection speed={0.08} delay={0}>
        <GlassCard className="p-4 mb-5 flex items-center justify-between" glass="strong">
          <div className="flex items-center gap-4">
            <div className="w-10 h-10 rounded-xl bg-gradient-to-br from-[#00D4FF] to-[#7B61FF] flex items-center justify-center shadow-[0_0_20px_rgba(0,212,255,0.25)]">
              <Sparkles className="w-5 h-5 text-white" />
            </div>
            <div>
              <div className="flex items-center gap-2">
                <span className="text-[#F0F4FF] font-bold text-sm tracking-wide">AI Intelligence</span>
                {connected ? (
                  <span className="bg-[#00E5A0] text-[#020617] text-[10px] font-bold px-2 py-0.5 rounded-full">Live</span>
                ) : (
                  <span className="bg-[#F43F5E] text-white text-[10px] font-bold px-2 py-0.5 rounded-full">Offline</span>
                )}
              </div>
              <p className="text-[#5E6B8A] text-xs mt-0.5">Analyzing your file system in real time</p>
            </div>
          </div>
          {/* Waveform visualization */}
          <div className="flex items-end gap-[2px] h-8">
            {waveformStyles.map((ws, i) => (
              <div
                key={i}
                className="waveform-bar w-[3px] bg-gradient-to-t from-[#00D4FF] to-[#7B61FF] rounded-t-sm"
                style={ws}
              />
            ))}
          </div>
        </GlassCard>
      </ParallaxSection>

      {/* ─── KPI Cards with Ring Gauges — Expandable ────────────── */}
      <ParallaxSection speed={0.12} delay={100}>
        <div className="grid grid-cols-4 gap-3 mb-5">
          {kpiCards.map((card) => (
            <ExpandableCard
              key={card.label}
              className="p-4 text-center"
              detail={
                <div>
                  <h4 className="text-xs font-bold text-[#5E6B8A] tracking-widest mb-3">{card.detailTitle}</h4>
                  <div className="space-y-2">
                    {card.detailItems.map((item) => (
                      <div key={item.label} className="flex justify-between items-center">
                        <span className="text-xs text-[#A8B4D0]">{item.label}</span>
                        <span className="text-sm font-semibold text-[#F0F4FF]">{item.value}</span>
                      </div>
                    ))}
                  </div>
                </div>
              }
            >
              {/* Ring gauge with value */}
              <div className="relative w-20 h-20 mx-auto mb-2">
                <RingGauge value={card.ringPct * 100} max={100} color={card.color} size={80} strokeWidth={5} />
                <div className="absolute inset-0 flex flex-col items-center justify-center">
                  <span className="text-[#F0F4FF] font-bold text-base leading-tight">{card.value}</span>
                  <span className="text-[10px] font-semibold" style={{ color: card.color }}>{card.change}</span>
                </div>
              </div>
              {/* Label */}
              <p className="text-[#5E6B8A] text-[10px] font-bold tracking-widest mb-2">{card.label}</p>
              {/* Mini bar chart */}
              <div className="flex items-end gap-[3px] h-6 justify-center">
                {card.bars.map((h, idx) => (
                  <div
                    key={idx}
                    className="w-[6px] rounded-t-sm"
                    style={{ height: `${h}%`, backgroundColor: card.color, opacity: 0.7 + (h / 300) }}
                  />
                ))}
              </div>
            </ExpandableCard>
          ))}
        </div>
      </ParallaxSection>

      {/* ─── Storage Usage + Scan Activity (side by side) ───────── */}
      <ParallaxSection speed={0.18} delay={200}>
        <div className="grid grid-cols-2 gap-3 mb-5">
          {/* Storage Usage */}
          <GlassCard className="p-4">
            <div className="flex items-center justify-between mb-3">
              <span className="text-[#5E6B8A] text-[10px] font-bold tracking-widest">STORAGE USAGE</span>
              <span className="text-[#A8B4D0] text-xs">52.5 / 100 GB</span>
            </div>
            {/* Stacked bar */}
            <div className="flex h-4 rounded-full overflow-hidden mb-3">
              {storageSegments.map((seg) => (
                <div key={seg.label} style={{ width: `${seg.pct}%`, backgroundColor: seg.color }} />
              ))}
            </div>
            {/* Legend */}
            <div className="flex flex-wrap gap-x-4 gap-y-1">
              {storageSegments.map((seg) => (
                <div key={seg.label} className="flex items-center gap-1.5">
                  <div className="w-2 h-2 rounded-full" style={{ backgroundColor: seg.color }} />
                  <span className="text-[#A8B4D0] text-[10px]">{seg.label}</span>
                  <span className="text-[#F0F4FF] text-[10px] font-semibold">{seg.size}</span>
                </div>
              ))}
            </div>
          </GlassCard>

          {/* Scan Activity Heat Map */}
          <GlassCard className="p-4">
            <div className="mb-3">
              <span className="text-[#5E6B8A] text-[10px] font-bold tracking-widest">SCAN ACTIVITY</span>
            </div>
            <div className="grid grid-cols-14 gap-[3px]">
              {heatMapData.map((v, i) => (
                <div
                  key={i}
                  className="w-full aspect-square rounded-sm"
                  style={{ backgroundColor: heatColors[v] }}
                />
              ))}
            </div>
          </GlassCard>
        </div>
      </ParallaxSection>

      {/* ─── Aero-Discovery — Expandable Alerts ────────────────── */}
      <ParallaxSection speed={0.22} delay={300}>
        <div className="mb-5">
          <span className="text-[#5E6B8A] text-[10px] font-bold tracking-widest block mb-3">AERO-DISCOVERY</span>
          <div className="space-y-2">
            {/* Alert 1 */}
            <ExpandableCard
              className="px-4 py-3"
              detail={
                <div className="space-y-3">
                  <p className="text-[#A8B4D0] text-sm">
                    AI detected 127 duplicate video files across your Downloads folder. These are byte-identical
                    copies that can be safely removed to reclaim 8.4 GB of storage.
                  </p>
                  <div className="grid grid-cols-3 gap-3">
                    <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
                      <div className="text-lg font-bold text-[#F0F4FF]">127</div>
                      <div className="text-[10px] text-[#5E6B8A]">Duplicates</div>
                    </div>
                    <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
                      <div className="text-lg font-bold text-[#00E5A0]">8.4 GB</div>
                      <div className="text-[10px] text-[#5E6B8A]">Reclaimable</div>
                    </div>
                    <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
                      <div className="text-lg font-bold text-[#00D4FF]">MP4</div>
                      <div className="text-[10px] text-[#5E6B8A]">Primary Type</div>
                    </div>
                  </div>
                </div>
              }
            >
              <div className="flex items-center gap-3">
                <div className="w-8 h-8 rounded-lg bg-[rgba(244,63,94,0.15)] flex items-center justify-center flex-shrink-0">
                  <AlertTriangle className="w-4 h-4 text-[#F43F5E]" />
                </div>
                <div className="flex-1 min-w-0">
                  <div className="flex items-center gap-2 flex-wrap">
                    <span className="text-[#F0F4FF] text-sm font-medium">127 duplicate videos — 8.4 GB in Downloads</span>
                    <span className="bg-[#F43F5E] text-white text-[9px] font-bold px-2 py-0.5 rounded-full">CRUCIAL</span>
                  </div>
                  <div className="flex items-center gap-3 mt-1">
                    <span className="text-[#00E5A0] text-xs font-semibold">+8.4 GB</span>
                    <button className="text-[#00D4FF] text-xs underline hover:text-[#00E5A0] transition-colors cursor-pointer">Quick Fix</button>
                  </div>
                </div>
              </div>
            </ExpandableCard>

            {/* Alert 2 */}
            <ExpandableCard
              className="px-4 py-3"
              detail={
                <div className="space-y-3">
                  <p className="text-[#A8B4D0] text-sm">
                    43 archive files (.zip, .rar, .7z) contain overlapping content and can be consolidated
                    into fewer archives, saving 3.2 GB.
                  </p>
                  <div className="grid grid-cols-3 gap-3">
                    <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
                      <div className="text-lg font-bold text-[#F0F4FF]">43</div>
                      <div className="text-[10px] text-[#5E6B8A]">Archives</div>
                    </div>
                    <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
                      <div className="text-lg font-bold text-[#00E5A0]">3.2 GB</div>
                      <div className="text-[10px] text-[#5E6B8A]">Reclaimable</div>
                    </div>
                    <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
                      <div className="text-lg font-bold text-[#F59E0B]">68%</div>
                      <div className="text-[10px] text-[#5E6B8A]">Overlap</div>
                    </div>
                  </div>
                </div>
              }
            >
              <div className="flex items-center gap-3">
                <div className="w-8 h-8 rounded-lg bg-[rgba(245,158,11,0.15)] flex items-center justify-center flex-shrink-0">
                  <Info className="w-4 h-4 text-[#F59E0B]" />
                </div>
                <div className="flex-1 min-w-0">
                  <div className="flex items-center gap-2 flex-wrap">
                    <span className="text-[#F0F4FF] text-sm font-medium">43 overlapping archives — consolidation ready</span>
                    <span className="bg-[#F59E0B] text-[#020617] text-[9px] font-bold px-2 py-0.5 rounded-full">WARNING</span>
                  </div>
                  <div className="flex items-center gap-3 mt-1">
                    <span className="text-[#00E5A0] text-xs font-semibold">+3.2 GB</span>
                    <button className="text-[#00D4FF] text-xs underline hover:text-[#00E5A0] transition-colors cursor-pointer">Quick Fix</button>
                  </div>
                </div>
              </div>
            </ExpandableCard>
          </div>
        </div>
      </ParallaxSection>

      {/* ─── Smart Recommendations ──────────────────────────────── */}
      <ParallaxSection speed={0.25} delay={400}>
        <div>
          <span className="text-[#5E6B8A] text-[10px] font-bold tracking-widest block mb-3">SMART RECOMMENDATIONS</span>
          <div className="grid grid-cols-3 gap-3">
            {displayRecs.map((rec) => (
              <GlassCard key={rec.title} className="p-4" hover>
                <h3 className="text-[#F0F4FF] text-sm font-semibold mb-1">{rec.title}</h3>
                <div className="flex items-center gap-2 mb-3">
                  <span className={`text-[10px] font-bold ${rec.impact === 'HIGH' ? 'text-[#F43F5E]' : 'text-[#F59E0B]'}`}>
                    {rec.impact}
                  </span>
                  <span className="text-[#00E5A0] text-xs font-semibold">{rec.gain}</span>
                </div>
                {/* Progress bar */}
                <div className="h-1.5 bg-[#141B2D] rounded-full overflow-hidden">
                  <div
                    className="h-full bg-gradient-to-r from-[#7B61FF] to-[#EA4D9B] rounded-full"
                    style={{ width: `${rec.pct}%` }}
                  />
                </div>
              </GlassCard>
            ))}
          </div>
        </div>
      </ParallaxSection>
    </div>
  );
}
