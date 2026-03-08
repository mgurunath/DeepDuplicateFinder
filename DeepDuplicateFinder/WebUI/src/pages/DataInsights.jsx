import { useState, useEffect } from 'react';
import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import Button from '../components/Button';
import { Brain, AlertTriangle, Lightbulb, CheckCircle2, Loader2 } from 'lucide-react';
import { useData } from '../DataContext';
// api utilities used via DataContext

const fallbackInsights = [
  {
    title: 'Critical Storage Alert',
    description: 'System drive has less than 12% free space remaining. Immediate action required.',
    impact: '43.2 GB',
    files: '89,700',
    severity: 'critical',
  },
  {
    title: 'Duplicate Media Collection',
    description: 'Found 127 duplicate videos in Downloads folder consuming significant space.',
    impact: '18.4 GB',
    files: '127',
    severity: 'warning',
  },
  {
    title: 'Large Archive Cluster',
    description: 'Multiple compressed archives contain overlapping files and can be consolidated.',
    impact: '8.2 GB',
    files: '43',
    severity: 'critical',
  },
  {
    title: 'Photo Library Optimization',
    description: 'AI detected similar photos that could be organized into albums or removed.',
    impact: '3.8 GB',
    files: '2,847',
    severity: 'suggestion',
  },
  {
    title: 'Temporary Files Buildup',
    description: 'System temporary folders have accumulated files that can be safely removed.',
    impact: '4.6 GB',
    files: '8,432',
    severity: 'warning',
  },
  {
    title: 'Performance Optimization',
    description: 'System is running optimally. Regular maintenance recommended.',
    impact: null,
    files: null,
    severity: 'info',
  },
];

/** Normalize backend severity to one of: critical, warning, suggestion, info */
function normalizeSeverity(severity) {
  if (!severity) return 'info';
  const s = severity.toLowerCase();
  if (s === 'critical' || s === 'high') return 'critical';
  if (s === 'warning' || s === 'medium') return 'warning';
  if (s === 'suggestion' || s === 'low') return 'suggestion';
  if (s === 'info') return 'info';
  return 'info';
}

/** Map a backend DeepInsightDto to the shape used by the UI */
function mapInsight(dto) {
  const severity = normalizeSeverity(dto.severity);
  return {
    title: dto.title,
    description: dto.description,
    severity,
    impact: dto.impact || null,
    files: null,
    dataPoints: dto.dataPoints || null,
    actionLabel: dto.actionLabel || null,
  };
}

const filterButtons = ['All Insights', 'Critical', 'Warning', 'Suggestion', 'Info'];

const severityColors = {
  critical: '#FF4757',
  warning: '#FFD93D',
  suggestion: '#7B61FF',
  info: '#00D4FF',
};


function getIcon(severity) {
  switch (severity) {
    case 'critical':
      return <AlertTriangle className="w-6 h-6 text-[#FF4757]" />;
    case 'warning':
      return <AlertTriangle className="w-6 h-6 text-[#FFD93D]" />;
    case 'suggestion':
      return <Lightbulb className="w-6 h-6 text-[#7B61FF]" />;
    case 'info':
      return <CheckCircle2 className="w-6 h-6 text-[#00D4FF]" />;
    default:
      return null;
  }
}

function getIconBg(severity) {
  switch (severity) {
    case 'critical':
      return 'bg-[rgba(255,71,87,0.2)]';
    case 'warning':
      return 'bg-[rgba(255,217,61,0.2)]';
    case 'suggestion':
      return 'bg-[rgba(123,97,255,0.2)]';
    case 'info':
      return 'bg-[rgba(0,212,255,0.2)]';
    default:
      return '';
  }
}

function getSeverityBadgeVariant(severity) {
  switch (severity) {
    case 'critical':
      return 'critical';
    case 'warning':
      return 'warning';
    case 'suggestion':
      return 'purple';
    case 'info':
      return 'info';
    default:
      return 'info';
  }
}

export default function DataInsights() {
  const { deepInsights, loadInsights } = useData();
  const [activeFilter, setActiveFilter] = useState('all');

  useEffect(() => { loadInsights(); }, [loadInsights]);

  // Determine which insights to display: live data or fallback
  const allInsights =
    deepInsights && deepInsights.length > 0
      ? deepInsights.map(mapInsight)
      : fallbackInsights;

  // Severity counts
  const criticalCount = allInsights.filter((i) => i.severity === 'critical').length;
  const warningCount = allInsights.filter((i) => i.severity === 'warning').length;
  const suggestionCount = allInsights.filter((i) => i.severity === 'suggestion').length;
  const infoCount = allInsights.filter((i) => i.severity === 'info').length;

  // Health score: 100 minus weighted severity penalties, clamped [0, 100]
  const health = Math.max(
    0,
    Math.min(100, 100 - criticalCount * 15 - warningCount * 8 - suggestionCount * 3),
  );

  const circumference = 439.82;
  const healthOffset = circumference * (1 - health / 100);

  // Summary items derived from live counts
  const computedSummaryItems = [
    { count: criticalCount, label: 'Critical', borderColor: 'rgba(255,71,87,0.3)' },
    { count: warningCount, label: 'Warning', borderColor: 'rgba(255,217,61,0.3)' },
    { count: suggestionCount, label: 'Suggestion', borderColor: 'rgba(123,97,255,0.3)' },
    { count: infoCount, label: 'Info', borderColor: 'rgba(0,212,255,0.3)' },
  ];

  // Filter insights by active filter
  const filteredInsights =
    activeFilter === 'all'
      ? allInsights
      : allInsights.filter((i) => i.severity === activeFilter);

  // Loading state: deepInsights is null when data hasn't arrived yet
  if (deepInsights === null) {
    return (
      <div className="overflow-y-auto p-6 grid-glow">
        <div className="mb-8">
          <h1 className="text-3xl font-bold text-[#F0F4FF] flex items-center gap-3">
            <Brain className="w-8 h-8" />
            AI Insights
          </h1>
          <p className="text-[#A8B4D0] mt-1">
            Intelligent recommendations powered by machine learning
          </p>
        </div>
        <GlassCard className="p-12 flex flex-col items-center justify-center gap-4">
          <Loader2 className="w-10 h-10 text-[#00D4FF] animate-spin" />
          <span className="text-[#A8B4D0] text-lg">Loading insights...</span>
        </GlassCard>
      </div>
    );
  }

  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* Header */}
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-[#F0F4FF] flex items-center gap-3">
          <Brain className="w-8 h-8" />
          AI Insights
        </h1>
        <p className="text-[#A8B4D0] mt-1">
          Intelligent recommendations powered by machine learning
        </p>
      </div>

      {/* Intelligence Overview */}
      <GlassCard className="p-6 mb-6">
        <div className="flex items-start gap-8">
          {/* Health Gauge Circle */}
          <div className="relative w-40 h-40">
            <svg className="transform -rotate-90 w-40 h-40">
              <defs>
                <linearGradient id="healthGradient" x1="0%" y1="0%" x2="100%" y2="0%">
                  <stop offset="0%" stopColor="#00E5A0" />
                  <stop offset="100%" stopColor="#00D4FF" />
                </linearGradient>
              </defs>
              <circle
                cx={80}
                cy={80}
                r={70}
                stroke="#141B2D"
                strokeWidth={12}
                fill="none"
              />
              <circle
                cx={80}
                cy={80}
                r={70}
                stroke="url(#healthGradient)"
                strokeWidth={12}
                fill="none"
                strokeDasharray={circumference}
                strokeDashoffset={healthOffset}
                strokeLinecap="round"
              />
            </svg>
            <div className="absolute inset-0 flex flex-col items-center justify-center">
              <span className="text-4xl font-bold text-[#00E5A0]">{health}%</span>
              <span className="text-sm text-[#5E6B8A]">System Health</span>
            </div>
          </div>

          {/* Right Side */}
          <div className="flex-1">
            <h2 className="text-xl font-bold text-[#F0F4FF]">Intelligence Overview</h2>
            <p className="text-[#A8B4D0] text-sm mt-2">
              AI has identified {allInsights.length} insight{allInsights.length !== 1 ? 's' : ''} across your file system.
              {criticalCount > 0 && ` Addressing critical items could improve your system health.`}
            </p>
            <div className="grid grid-cols-4 gap-3 mt-4">
              {computedSummaryItems.map((item) => (
                <div
                  key={item.label}
                  className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center"
                  style={{ borderLeft: `4px solid ${item.borderColor}` }}
                >
                  <div className="text-2xl font-bold text-[#F0F4FF]">{item.count}</div>
                  <div className="text-xs text-[#5E6B8A]">{item.label}</div>
                </div>
              ))}
            </div>
          </div>
        </div>
      </GlassCard>

      {/* Filter Buttons */}
      <div className="flex gap-2 mb-6">
        {filterButtons.map((label) => {
          const filterValue = label === 'All Insights' ? 'all' : label.toLowerCase();
          const isActive = activeFilter === filterValue;
          return (
            <button
              key={label}
              onClick={() => setActiveFilter(filterValue)}
              className={`px-4 py-2 rounded-lg text-sm font-semibold transition-all cursor-pointer ${
                isActive
                  ? 'bg-gradient-to-r from-[rgba(0,212,255,0.15)] to-[rgba(0,229,160,0.15)] text-[#00D4FF] border border-[rgba(0,212,255,0.3)]'
                  : 'bg-[rgba(20,27,45,0.5)] text-[#A8B4D0] border border-[rgba(42,53,85,0.5)] hover:bg-[rgba(20,27,45,0.8)]'
              }`}
            >
              {label}
            </button>
          );
        })}
      </div>

      {/* Insight Cards */}
      <div className="grid grid-cols-2 gap-4">
        {filteredInsights.map((insight, idx) => (
          <GlassCard
            key={insight.title + '-' + idx}
            className="p-5"
            hover={true}
            style={{ borderLeftColor: severityColors[insight.severity] }}
          >
            <div style={{ borderLeft: `4px solid ${severityColors[insight.severity]}`, marginLeft: '-20px', paddingLeft: '16px' }}>
              <div className="flex items-start gap-4">
                {/* Icon */}
                <div
                  className={`w-12 h-12 rounded-xl flex items-center justify-center ${getIconBg(
                    insight.severity
                  )}`}
                >
                  {getIcon(insight.severity)}
                </div>

                <div className="flex-1">
                  {/* Title + Badge */}
                  <div className="flex items-center gap-2">
                    <h3 className="text-[#F0F4FF] font-bold text-lg">{insight.title}</h3>
                    <StatusBadge variant={getSeverityBadgeVariant(insight.severity)}>
                      {insight.severity.charAt(0).toUpperCase() + insight.severity.slice(1)}
                    </StatusBadge>
                  </div>

                  {/* Description */}
                  <p className="text-[#A8B4D0] text-sm mt-1">{insight.description}</p>

                  {/* Data Points */}
                  {insight.dataPoints && insight.dataPoints.length > 0 && (
                    <div className="flex flex-wrap gap-3 mt-3">
                      {insight.dataPoints.map((dp, dpIdx) => (
                        <div
                          key={dpIdx}
                          className="bg-[rgba(20,27,45,0.6)] px-3 py-1.5 rounded-lg"
                        >
                          <span className="text-xs text-[#5E6B8A]">{dp.label || dp.key}: </span>
                          <span className="text-sm font-semibold text-[#F0F4FF]">{dp.value}</span>
                        </div>
                      ))}
                    </div>
                  )}

                  {/* Gains Row */}
                  {insight.impact && (
                    <div className="flex items-center gap-2 mt-3">
                      <StatusBadge variant="success">+{insight.impact} Gain</StatusBadge>
                      {insight.files && (
                        <span className="text-[#5E6B8A] text-xs">{insight.files} files</span>
                      )}
                    </div>
                  )}

                  {/* Buttons */}
                  <div className="flex gap-2 mt-3">
                    {insight.actionLabel ? (
                      <Button variant="primary" size="sm" className="flex-1">
                        {insight.actionLabel}
                      </Button>
                    ) : (
                      <Button variant="primary" size="sm" className="flex-1">
                        Resolve
                      </Button>
                    )}
                    <Button variant="secondary" size="sm" className="flex-1">
                      AI Explain
                    </Button>
                  </div>
                </div>
              </div>
            </div>
          </GlassCard>
        ))}
      </div>
    </div>
  );
}
