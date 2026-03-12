import { useState, useCallback } from 'react';
import {
  Sparkles, Trash2, Shield, CheckCircle, AlertTriangle, Lock,
  Undo2, ChevronRight, FileText, HardDrive, Layers, Clock,
} from 'lucide-react';
import GlassCard from '../components/GlassCard';
import Button from '../components/Button';
import StatusBadge from '../components/StatusBadge';
import { useData } from '../DataContext';
import {
  getExactDupes, getNearDupes, getSmartFolders,
  deleteSelected, formatBytes, formatNumber,
} from '../api';

/* ─── Constants ─── */

const STEPS = [
  { label: 'Scope Selection', short: 'Scope' },
  { label: 'Analysis', short: 'Analyze' },
  { label: 'Review Findings', short: 'Review' },
  { label: 'Preview Actions', short: 'Preview' },
  { label: 'Execute', short: 'Execute' },
];

const SCOPES = [
  {
    id: 'exact-duplicates',
    label: 'Exact Duplicates',
    description: 'Files with identical content (same hash)',
    tier: 1,
    tierLabel: 'SAFE',
    tierVariant: 'success',
    icon: Layers,
  },
  {
    id: 'empty-files',
    label: 'Empty Files',
    description: 'Zero-byte files that serve no purpose',
    tier: 1,
    tierLabel: 'SAFE',
    tierVariant: 'success',
    icon: FileText,
  },
  {
    id: 'near-duplicates',
    label: 'Near Duplicates',
    description: 'Files with very similar content (perceptual match)',
    tier: 2,
    tierLabel: 'REVIEW RECOMMENDED',
    tierVariant: 'warning',
    icon: Layers,
  },
  {
    id: 'large-stale-files',
    label: 'Large Stale Files',
    description: 'Big files not accessed in over 6 months',
    tier: 2,
    tierLabel: 'REVIEW RECOMMENDED',
    tierVariant: 'warning',
    icon: HardDrive,
  },
  {
    id: 'old-downloads',
    label: 'Old Downloads',
    description: 'Downloads folder items older than 90 days',
    tier: 2,
    tierLabel: 'REVIEW RECOMMENDED',
    tierVariant: 'warning',
    icon: Clock,
  },
];

/* Protected tier 3 categories - never auto-selected */
const TIER3_CATEGORIES = ['archives', 'system-folders', 'recent-docs'];

/* ─── Step Indicator ─── */

function StepIndicator({ currentStep }) {
  return (
    <div className="flex items-center justify-center gap-0 mb-8">
      {STEPS.map((step, idx) => {
        const isCompleted = idx < currentStep;
        const isActive = idx === currentStep;
        const isUpcoming = idx > currentStep;

        return (
          <div key={step.label} className="flex items-center">
            {/* Step circle */}
            <div className="flex flex-col items-center" style={{ minWidth: 80 }}>
              <div
                className="w-10 h-10 rounded-full flex items-center justify-center text-sm font-bold transition-all duration-500"
                style={{
                  background: isCompleted
                    ? 'linear-gradient(135deg, #10B981, #059669)'
                    : isActive
                      ? 'linear-gradient(135deg, #3B82F6, #6366F1)'
                      : 'rgba(20, 27, 45, 0.6)',
                  border: isUpcoming
                    ? '2px solid rgba(71, 85, 105, 0.5)'
                    : 'none',
                  color: isUpcoming ? '#5E6B8A' : '#F0F4FF',
                  boxShadow: isActive
                    ? '0 0 20px rgba(59, 130, 246, 0.4)'
                    : isCompleted
                      ? '0 0 12px rgba(16, 185, 129, 0.3)'
                      : 'none',
                }}
              >
                {isCompleted ? <CheckCircle className="w-5 h-5" /> : idx + 1}
              </div>
              <span
                className="text-xs mt-2 font-medium transition-colors duration-300"
                style={{
                  color: isActive ? '#F0F4FF' : isCompleted ? '#10B981' : '#5E6B8A',
                }}
              >
                {step.short}
              </span>
            </div>

            {/* Connector line */}
            {idx < STEPS.length - 1 && (
              <div
                className="h-0.5 transition-all duration-500"
                style={{
                  width: 48,
                  background: isCompleted
                    ? 'linear-gradient(90deg, #10B981, #059669)'
                    : 'rgba(71, 85, 105, 0.3)',
                  marginTop: -20,
                }}
              />
            )}
          </div>
        );
      })}
    </div>
  );
}

/* ─── Scope Selection Card ─── */

function ScopeCard({ scope, selected, onToggle }) {
  const Icon = scope.icon;
  return (
    <GlassCard
      hover
      onClick={onToggle}
      className={`p-5 cursor-pointer transition-all duration-300 ${
        selected
          ? 'ring-2 ring-[rgba(59,130,246,0.5)] shadow-[0_0_20px_rgba(59,130,246,0.15)]'
          : ''
      }`}
    >
      <div className="flex items-start gap-4">
        {/* Checkbox */}
        <div
          className="w-6 h-6 rounded-md border-2 flex items-center justify-center flex-shrink-0 mt-0.5 transition-all duration-200"
          style={{
            borderColor: selected ? '#3B82F6' : 'rgba(71, 85, 105, 0.5)',
            background: selected ? 'rgba(59, 130, 246, 0.2)' : 'transparent',
          }}
        >
          {selected && <CheckCircle className="w-4 h-4 text-[#3B82F6]" />}
        </div>

        {/* Icon */}
        <div className="w-10 h-10 rounded-xl flex items-center justify-center bg-[rgba(20,27,45,0.6)] flex-shrink-0">
          <Icon className="w-5 h-5 text-[#A8B4D0]" />
        </div>

        {/* Content */}
        <div className="flex-1 min-w-0">
          <div className="flex items-center gap-2 flex-wrap">
            <span className="text-[#F0F4FF] font-semibold">{scope.label}</span>
            <StatusBadge variant={scope.tierVariant}>
              {scope.tier === 1 && <Shield className="w-3 h-3" />}
              {scope.tier === 2 && <AlertTriangle className="w-3 h-3" />}
              {scope.tierLabel}
            </StatusBadge>
          </div>
          <p className="text-[#A8B4D0] text-sm mt-1">{scope.description}</p>
        </div>
      </div>
    </GlassCard>
  );
}

/* ─── Main Component ─── */

export default function SmartCleanup() {
  const { refreshAll } = useData();

  // Wizard state
  const [currentStep, setCurrentStep] = useState(0);
  const [selectedScopes, setSelectedScopes] = useState(new Set());

  // Analysis results
  const [analysisProgress, setAnalysisProgress] = useState('');
  const [findings, setFindings] = useState([]);

  // Preview / execution state
  const [fileSelections, setFileSelections] = useState({});
  const [executing, setExecuting] = useState(false);
  const [executeProgress, setExecuteProgress] = useState(0);
  const [completed, setCompleted] = useState(false);
  const [deletedCount, setDeletedCount] = useState(0);
  const [deletedBytes, setDeletedBytes] = useState(0);
  const [confirmVisible, setConfirmVisible] = useState(false);
  const [expandedGroups, setExpandedGroups] = useState(new Set());

  /* ── Scope toggle ── */
  const toggleScope = useCallback((scopeId) => {
    setSelectedScopes((prev) => {
      const next = new Set(prev);
      if (next.has(scopeId)) next.delete(scopeId);
      else next.add(scopeId);
      return next;
    });
  }, []);

  /* ── Toggle group expansion ── */
  const toggleGroup = useCallback((groupId) => {
    setExpandedGroups((prev) => {
      const next = new Set(prev);
      if (next.has(groupId)) next.delete(groupId);
      else next.add(groupId);
      return next;
    });
  }, []);

  /* ── Run analysis (Step 2) ── */
  const runAnalysis = useCallback(async () => {
    setCurrentStep(1);
    const results = [];

    try {
      // Exact duplicates
      if (selectedScopes.has('exact-duplicates')) {
        setAnalysisProgress('Scanning for exact duplicates...');
        try {
          const data = await getExactDupes();
          const groups = Array.isArray(data) ? data : data?.groups || [];
          const files = [];
          for (const group of groups) {
            // API returns { sha256, count, paths: string[], sizeBytes, ext, wastedBytes }
            const pathsArr = group.paths || [];
            const groupSize = group.sizeBytes || 0;
            // Keep all but the first (original) in each group
            pathsArr.slice(1).forEach((p) => {
              const pathStr = typeof p === 'string' ? p : (p.path || p.filePath || '');
              files.push({
                name: pathStr.split(/[/\\]/).pop() || 'Unknown',
                path: pathStr,
                size: groupSize,
                tier: 1,
                scope: 'Exact Duplicates',
                sha256: group.sha256,
              });
            });
          }
          if (files.length > 0) {
            results.push({
              id: 'exact-duplicates',
              scope: 'Exact Duplicates',
              tier: 1,
              tierLabel: 'SAFE',
              tierVariant: 'success',
              files,
              totalSize: files.reduce((s, f) => s + (f.size || 0), 0),
            });
          }
        } catch { /* API may not be available */ }
      }

      // Empty files (derived from exact dupes with sizeBytes === 0)
      if (selectedScopes.has('empty-files')) {
        setAnalysisProgress('Scanning for empty files...');
        try {
          const data = await getExactDupes();
          const groups = Array.isArray(data) ? data : data?.groups || [];
          const files = [];
          for (const group of groups) {
            // API returns { sha256, count, paths: string[], sizeBytes, ext, wastedBytes }
            const groupSize = group.sizeBytes || 0;
            if (groupSize === 0) {
              const pathsArr = group.paths || [];
              pathsArr.forEach((p) => {
                const pathStr = typeof p === 'string' ? p : (p.path || '');
                files.push({
                  name: pathStr.split(/[/\\]/).pop() || 'Unknown',
                  path: pathStr,
                  size: 0,
                  tier: 1,
                  scope: 'Empty Files',
                });
              });
            }
          }
          if (files.length > 0) {
            results.push({
              id: 'empty-files',
              scope: 'Empty Files',
              tier: 1,
              tierLabel: 'SAFE',
              tierVariant: 'success',
              files,
              totalSize: 0,
            });
          }
        } catch { /* ignore */ }
      }

      // Near duplicates
      if (selectedScopes.has('near-duplicates')) {
        setAnalysisProgress('Scanning for near duplicates...');
        try {
          const data = await getNearDupes();
          // API returns [{ id, contentType, members: [{ path, similarity }] }]
          const groups = Array.isArray(data) ? data : data?.groups || [];
          const files = [];
          for (const group of groups) {
            const members = group.members || group.files || [];
            // Keep all but the first (reference) in each group
            members.slice(1).forEach((m) => {
              const filePath = m.path || m.filePath || '';
              const rawSim = m.similarity ?? m.score ?? 0;
              const sim = rawSim > 0 && rawSim <= 1 ? Math.round(rawSim * 100) : Math.round(rawSim);
              files.push({
                name: filePath.split(/[/\\]/).pop() || 'Unknown',
                path: filePath,
                size: 0, // near-dupe API does not return file size
                tier: 2,
                scope: `Near Duplicates (${sim}% match)`,
              });
            });
          }
          if (files.length > 0) {
            results.push({
              id: 'near-duplicates',
              scope: 'Near Duplicates',
              tier: 2,
              tierLabel: 'REVIEW RECOMMENDED',
              tierVariant: 'warning',
              files,
              totalSize: 0, // size not available from near-dupe API
            });
          }
        } catch { /* ignore */ }
      }

      // Large stale files & Old downloads via smart folders
      if (selectedScopes.has('large-stale-files') || selectedScopes.has('old-downloads')) {
        setAnalysisProgress('Scanning smart folders...');
        try {
          const data = await getSmartFolders();
          const folders = Array.isArray(data) ? data : data?.folders || [];

          for (const folder of folders) {
            const folderName = (folder.name || folder.label || '').toLowerCase();
            const folderFiles = folder.files || folder.items || [];

            // Large stale files
            if (selectedScopes.has('large-stale-files') && (
              folderName.includes('large') || folderName.includes('stale') || folderName.includes('old')
            )) {
              const files = folderFiles.map((f) => ({
                name: f.name || f.fileName || f.path?.split(/[/\\]/).pop() || 'Unknown',
                path: f.path || f.filePath || '',
                size: f.size || f.fileSize || 0,
                tier: 2,
                scope: 'Large Stale Files',
              }));
              if (files.length > 0) {
                results.push({
                  id: 'large-stale-files',
                  scope: 'Large Stale Files',
                  tier: 2,
                  tierLabel: 'REVIEW RECOMMENDED',
                  tierVariant: 'warning',
                  files,
                  totalSize: files.reduce((s, f) => s + (f.size || 0), 0),
                });
              }
            }

            // Old downloads
            if (selectedScopes.has('old-downloads') && (
              folderName.includes('download') || folderName.includes('temp')
            )) {
              const files = folderFiles.map((f) => ({
                name: f.name || f.fileName || f.path?.split(/[/\\]/).pop() || 'Unknown',
                path: f.path || f.filePath || '',
                size: f.size || f.fileSize || 0,
                tier: 2,
                scope: 'Old Downloads',
              }));
              if (files.length > 0) {
                results.push({
                  id: 'old-downloads',
                  scope: 'Old Downloads',
                  tier: 2,
                  tierLabel: 'REVIEW RECOMMENDED',
                  tierVariant: 'warning',
                  files,
                  totalSize: files.reduce((s, f) => s + (f.size || 0), 0),
                });
              }
            }
          }
        } catch { /* ignore */ }
      }
    } catch {
      // If everything fails we still advance with empty results
    }

    setFindings(results);
    setAnalysisProgress('');

    // Build initial file selections: Tier 1 = selected, Tier 2 = deselected, Tier 3 = never
    const selections = {};
    results.forEach((group) => {
      group.files.forEach((file, idx) => {
        const key = `${group.id}-${idx}`;
        if (file.tier === 1) {
          selections[key] = true;
        } else if (file.tier === 2) {
          selections[key] = false;
        }
        // tier 3 are never added — they remain protected
      });
    });
    setFileSelections(selections);

    // Auto-advance to Step 3
    setCurrentStep(2);
  }, [selectedScopes]);

  /* ── Execute cleanup (Step 5) ── */
  const executeCleanup = useCallback(async () => {
    setConfirmVisible(false);
    setExecuting(true);
    setExecuteProgress(0);

    // Gather selected file paths
    const selectedFiles = [];
    findings.forEach((group) => {
      group.files.forEach((file, idx) => {
        const key = `${group.id}-${idx}`;
        if (fileSelections[key]) {
          selectedFiles.push(file);
        }
      });
    });

    const totalBytes = selectedFiles.reduce((s, f) => s + (f.size || 0), 0);
    const totalCount = selectedFiles.length;

    try {
      // Call deleteSelected with selected file paths
      const deletePaths = selectedFiles.map((f) => f.path).filter(Boolean);
      if (deletePaths.length > 0) {
        // Simulate progress updates
        const progressInterval = setInterval(() => {
          setExecuteProgress((prev) => Math.min(prev + 8, 90));
        }, 200);

        // API expects { deletePaths, keepPath? }
        await deleteSelected({ deletePaths });

        clearInterval(progressInterval);
        setExecuteProgress(100);
      }

      setDeletedCount(totalCount);
      setDeletedBytes(totalBytes);
      setCompleted(true);
      setExecuting(false);

      // Refresh data context after cleanup
      refreshAll();
    } catch {
      setExecuting(false);
      setExecuteProgress(0);
    }
  }, [findings, fileSelections, refreshAll]);

  /* ── Reset wizard ── */
  const resetWizard = useCallback(() => {
    setCurrentStep(0);
    setSelectedScopes(new Set());
    setFindings([]);
    setFileSelections({});
    setExecuting(false);
    setExecuteProgress(0);
    setCompleted(false);
    setDeletedCount(0);
    setDeletedBytes(0);
    setConfirmVisible(false);
    setExpandedGroups(new Set());
  }, []);

  /* ── Computed values for preview ── */
  const selectedFileCount = Object.values(fileSelections).filter(Boolean).length;
  const selectedFileBytes = findings.reduce((total, group) => {
    return total + group.files.reduce((gTotal, file, idx) => {
      const key = `${group.id}-${idx}`;
      return gTotal + (fileSelections[key] ? (file.size || 0) : 0);
    }, 0);
  }, 0);

  /* ── Toggle file selection ── */
  const toggleFile = useCallback((key, tier) => {
    // Tier 3 files cannot be selected
    if (tier === 3) return;
    setFileSelections((prev) => ({ ...prev, [key]: !prev[key] }));
  }, []);

  /* ── Tier icon helper ── */
  const getTierIcon = (tier) => {
    switch (tier) {
      case 1:
        return <Shield className="w-4 h-4 text-[#10B981]" />;
      case 2:
        return <AlertTriangle className="w-4 h-4 text-[#F59E0B]" />;
      case 3:
        return <Lock className="w-4 h-4 text-[#6366F1]" />;
      default:
        return null;
    }
  };

  const getTierBadge = (tier) => {
    switch (tier) {
      case 1:
        return <StatusBadge variant="success"><Shield className="w-3 h-3" /> SAFE</StatusBadge>;
      case 2:
        return <StatusBadge variant="warning"><AlertTriangle className="w-3 h-3" /> REVIEW</StatusBadge>;
      case 3:
        return <StatusBadge variant="purple"><Lock className="w-3 h-3" /> PROTECTED</StatusBadge>;
      default:
        return null;
    }
  };

  /* ═══════════════════════════════════════════════
   *  RENDER
   * ═══════════════════════════════════════════════ */

  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* Header */}
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-[#F0F4FF] flex items-center gap-3">
          <Sparkles className="w-8 h-8 text-[#00D4FF]" />
          Smart Cleanup
        </h1>
        <p className="text-[#A8B4D0] mt-1">
          Guided wizard to safely clean your file system with tiered safety controls
        </p>
      </div>

      {/* Step Indicator */}
      <StepIndicator currentStep={currentStep} />

      {/* ──────────────────────────────────────────
       *  STEP 1: Scope Selection
       * ────────────────────────────────────────── */}
      {currentStep === 0 && (
        <div>
          <GlassCard className="p-6 mb-6">
            <h2 className="text-xl font-bold text-[#F0F4FF] mb-2">What would you like to clean?</h2>
            <p className="text-[#A8B4D0] text-sm mb-6">
              Select the types of files to scan for. Tier 1 items are safe for automatic cleanup.
              Tier 2 items are flagged for your review before deletion.
            </p>

            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              {SCOPES.map((scope) => (
                <ScopeCard
                  key={scope.id}
                  scope={scope}
                  selected={selectedScopes.has(scope.id)}
                  onToggle={() => toggleScope(scope.id)}
                />
              ))}
            </div>
          </GlassCard>

          {/* Safety legend */}
          <GlassCard className="p-4 mb-6">
            <div className="flex items-center gap-6 flex-wrap">
              <span className="text-[#A8B4D0] text-sm font-medium">Safety tiers:</span>
              <div className="flex items-center gap-2">
                <Shield className="w-4 h-4 text-[#10B981]" />
                <span className="text-[#10B981] text-sm">Tier 1 - Safe to auto-delete</span>
              </div>
              <div className="flex items-center gap-2">
                <AlertTriangle className="w-4 h-4 text-[#F59E0B]" />
                <span className="text-[#F59E0B] text-sm">Tier 2 - Manual review recommended</span>
              </div>
              <div className="flex items-center gap-2">
                <Lock className="w-4 h-4 text-[#6366F1]" />
                <span className="text-[#6366F1] text-sm">Tier 3 - Protected (never auto-selected)</span>
              </div>
            </div>
          </GlassCard>

          <div className="flex justify-end">
            <Button
              variant="primary"
              size="lg"
              disabled={selectedScopes.size === 0}
              onClick={runAnalysis}
            >
              Start Analysis
              <ChevronRight className="w-5 h-5" />
            </Button>
          </div>
        </div>
      )}

      {/* ──────────────────────────────────────────
       *  STEP 2: Analysis
       * ────────────────────────────────────────── */}
      {currentStep === 1 && (
        <GlassCard className="p-12 flex flex-col items-center justify-center gap-6">
          {/* Spinner */}
          <div className="relative w-20 h-20">
            <div
              className="absolute inset-0 rounded-full border-4 border-t-[#3B82F6] border-r-[#6366F1] border-b-[rgba(71,85,105,0.3)] border-l-[rgba(71,85,105,0.3)]"
              style={{ animation: 'spin 1s linear infinite' }}
            />
            <div className="absolute inset-3 rounded-full bg-[rgba(20,27,45,0.8)] flex items-center justify-center">
              <Sparkles className="w-6 h-6 text-[#3B82F6]" />
            </div>
          </div>

          <div className="text-center">
            <h2 className="text-xl font-bold text-[#F0F4FF] mb-2">Analyzing your files...</h2>
            <p className="text-[#A8B4D0] text-sm">{analysisProgress || 'Preparing scan...'}</p>
          </div>

          <div className="w-64 h-2 bg-[rgba(20,27,45,0.6)] rounded-full overflow-hidden">
            <div
              className="h-full rounded-full transition-all duration-300"
              style={{
                width: '60%',
                background: 'linear-gradient(90deg, #3B82F6, #6366F1)',
                animation: 'pulse 1.5s ease-in-out infinite',
              }}
            />
          </div>

          <style>{`
            @keyframes spin { to { transform: rotate(360deg); } }
            @keyframes pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.6; } }
          `}</style>
        </GlassCard>
      )}

      {/* ──────────────────────────────────────────
       *  STEP 3: Review Findings
       * ────────────────────────────────────────── */}
      {currentStep === 2 && (
        <div>
          {findings.length === 0 ? (
            <GlassCard className="p-12 flex flex-col items-center justify-center gap-4">
              <CheckCircle className="w-16 h-16 text-[#10B981]" />
              <h2 className="text-xl font-bold text-[#F0F4FF]">Your system looks clean!</h2>
              <p className="text-[#A8B4D0] text-sm">No cleanup candidates found in the selected scopes.</p>
              <Button variant="secondary" onClick={resetWizard}>
                Start Over
              </Button>
            </GlassCard>
          ) : (
            <>
              {/* Summary banner */}
              <GlassCard className="p-5 mb-6">
                <div className="flex items-center justify-between">
                  <div>
                    <h2 className="text-xl font-bold text-[#F0F4FF]">Review Findings</h2>
                    <p className="text-[#A8B4D0] text-sm mt-1">
                      Found {formatNumber(findings.reduce((t, g) => t + g.files.length, 0))} files across{' '}
                      {findings.length} categor{findings.length === 1 ? 'y' : 'ies'}
                    </p>
                  </div>
                  <div className="text-right">
                    <div className="text-2xl font-bold text-[#F0F4FF]">
                      {formatBytes(findings.reduce((t, g) => t + g.totalSize, 0))}
                    </div>
                    <div className="text-xs text-[#5E6B8A]">Total recoverable</div>
                  </div>
                </div>
              </GlassCard>

              {/* Finding cards */}
              <div className="grid grid-cols-1 lg:grid-cols-2 gap-4 mb-6">
                {findings.map((group) => (
                  <GlassCard key={group.id} className="p-5">
                    <div className="flex items-start justify-between mb-3">
                      <div className="flex items-center gap-3">
                        {getTierIcon(group.tier)}
                        <div>
                          <h3 className="text-[#F0F4FF] font-semibold">{group.scope}</h3>
                          <span className="text-[#5E6B8A] text-xs">
                            {group.files.length} file{group.files.length !== 1 ? 's' : ''}
                          </span>
                        </div>
                      </div>
                      <div className="flex items-center gap-2">
                        <StatusBadge variant={group.tierVariant}>{group.tierLabel}</StatusBadge>
                        <span className="text-[#F0F4FF] font-semibold text-sm">
                          {formatBytes(group.totalSize)}
                        </span>
                      </div>
                    </div>

                    {/* Expandable file list */}
                    <button
                      onClick={() => toggleGroup(group.id)}
                      className="w-full text-left px-3 py-2 rounded-lg bg-[rgba(20,27,45,0.5)] hover:bg-[rgba(20,27,45,0.8)] transition-colors text-sm text-[#A8B4D0] flex items-center gap-2 cursor-pointer"
                    >
                      <ChevronRight
                        className={`w-4 h-4 transition-transform duration-200 ${
                          expandedGroups.has(group.id) ? 'rotate-90' : ''
                        }`}
                      />
                      {expandedGroups.has(group.id) ? 'Hide' : 'Show'} individual files
                    </button>

                    {expandedGroups.has(group.id) && (
                      <div className="mt-3 max-h-48 overflow-y-auto space-y-1">
                        {group.files.map((file, idx) => (
                          <div
                            key={idx}
                            className="flex items-center justify-between px-3 py-2 rounded-lg bg-[rgba(20,27,45,0.3)] text-sm"
                          >
                            <div className="flex items-center gap-2 min-w-0 flex-1">
                              <FileText className="w-3.5 h-3.5 text-[#5E6B8A] flex-shrink-0" />
                              <div className="min-w-0">
                                <div className="text-[#F0F4FF] truncate">{file.name}</div>
                                <div className="text-[#5E6B8A] text-xs truncate">{file.path}</div>
                              </div>
                            </div>
                            <span className="text-[#A8B4D0] text-xs ml-2 flex-shrink-0">
                              {formatBytes(file.size)}
                            </span>
                          </div>
                        ))}
                      </div>
                    )}
                  </GlassCard>
                ))}
              </div>

              <div className="flex justify-between">
                <Button variant="secondary" onClick={resetWizard}>
                  Start Over
                </Button>
                <Button variant="primary" size="lg" onClick={() => setCurrentStep(3)}>
                  Proceed to Preview
                  <ChevronRight className="w-5 h-5" />
                </Button>
              </div>
            </>
          )}
        </div>
      )}

      {/* ──────────────────────────────────────────
       *  STEP 4: Preview Actions
       * ────────────────────────────────────────── */}
      {currentStep === 3 && (
        <div>
          {/* Summary bar */}
          <GlassCard className="p-5 mb-6">
            <div className="flex items-center justify-between flex-wrap gap-4">
              <div className="flex items-center gap-4">
                <div className="w-12 h-12 rounded-xl bg-[rgba(59,130,246,0.15)] flex items-center justify-center">
                  <Trash2 className="w-6 h-6 text-[#3B82F6]" />
                </div>
                <div>
                  <h2 className="text-xl font-bold text-[#F0F4FF]">Preview Actions</h2>
                  <p className="text-[#A8B4D0] text-sm">
                    {formatNumber(selectedFileCount)} file{selectedFileCount !== 1 ? 's' : ''} to delete,{' '}
                    {formatBytes(selectedFileBytes)} to recover
                  </p>
                </div>
              </div>
              <div className="flex items-center gap-3">
                <StatusBadge variant="info">
                  <Shield className="w-3 h-3" />
                  Tier 1: Auto-selected
                </StatusBadge>
                <StatusBadge variant="warning">
                  <AlertTriangle className="w-3 h-3" />
                  Tier 2: Opt-in required
                </StatusBadge>
              </div>
            </div>
          </GlassCard>

          {/* File table */}
          <GlassCard className="p-0 mb-6 overflow-hidden">
            {/* Table header */}
            <div className="grid grid-cols-[40px_1fr_120px_100px_80px] gap-2 px-5 py-3 bg-[rgba(20,27,45,0.6)] border-b border-[rgba(71,85,105,0.3)] text-xs text-[#5E6B8A] font-semibold uppercase tracking-wider">
              <span></span>
              <span>File</span>
              <span>Scope</span>
              <span>Size</span>
              <span>Safety</span>
            </div>

            {/* Table body */}
            <div className="max-h-[400px] overflow-y-auto">
              {findings.map((group) =>
                group.files.map((file, idx) => {
                  const key = `${group.id}-${idx}`;
                  const isProtected = file.tier === 3 || TIER3_CATEGORIES.includes(group.id);
                  const isSelected = isProtected ? false : !!fileSelections[key];

                  return (
                    <div
                      key={key}
                      className={`grid grid-cols-[40px_1fr_120px_100px_80px] gap-2 px-5 py-3 border-b border-[rgba(71,85,105,0.15)] items-center transition-colors ${
                        isProtected
                          ? 'opacity-60 bg-[rgba(99,102,241,0.04)]'
                          : isSelected
                            ? 'bg-[rgba(59,130,246,0.06)]'
                            : 'hover:bg-[rgba(20,27,45,0.3)]'
                      }`}
                    >
                      {/* Checkbox */}
                      <div className="flex items-center justify-center">
                        {isProtected ? (
                          <Lock className="w-4 h-4 text-[#6366F1]" />
                        ) : (
                          <button
                            onClick={() => toggleFile(key, file.tier)}
                            className="w-5 h-5 rounded border-2 flex items-center justify-center transition-all cursor-pointer"
                            style={{
                              borderColor: isSelected ? '#3B82F6' : 'rgba(71, 85, 105, 0.5)',
                              background: isSelected ? 'rgba(59, 130, 246, 0.2)' : 'transparent',
                            }}
                          >
                            {isSelected && <CheckCircle className="w-3.5 h-3.5 text-[#3B82F6]" />}
                          </button>
                        )}
                      </div>

                      {/* File info */}
                      <div className="min-w-0">
                        <div className="text-[#F0F4FF] text-sm truncate">{file.name}</div>
                        <div className="text-[#5E6B8A] text-xs truncate">{file.path}</div>
                      </div>

                      {/* Scope */}
                      <span className="text-[#A8B4D0] text-xs">{file.scope}</span>

                      {/* Size */}
                      <span className="text-[#F0F4FF] text-sm font-medium">{formatBytes(file.size)}</span>

                      {/* Safety tier */}
                      <div>{isProtected ? getTierBadge(3) : getTierBadge(file.tier)}</div>
                    </div>
                  );
                })
              )}
            </div>
          </GlassCard>

          {/* Dry run summary */}
          <GlassCard className="p-5 mb-6" style={{ borderLeft: '4px solid rgba(245, 158, 11, 0.5)' }}>
            <div className="flex items-start gap-3">
              <AlertTriangle className="w-5 h-5 text-[#F59E0B] flex-shrink-0 mt-0.5" />
              <div>
                <h3 className="text-[#F0F4FF] font-semibold mb-2">Dry Run Summary</h3>
                <div className="text-[#A8B4D0] text-sm space-y-1">
                  <p>
                    <span className="text-[#F0F4FF] font-medium">{formatNumber(selectedFileCount)}</span> file{selectedFileCount !== 1 ? 's' : ''} will be deleted
                  </p>
                  <p>
                    <span className="text-[#F0F4FF] font-medium">{formatBytes(selectedFileBytes)}</span> of disk space will be recovered
                  </p>
                  {Object.entries(
                    findings.reduce((acc, group) => {
                      const count = group.files.filter((_, idx) => fileSelections[`${group.id}-${idx}`]).length;
                      if (count > 0) acc[group.scope] = count;
                      return acc;
                    }, {})
                  ).map(([scope, count]) => (
                    <p key={scope} className="flex items-center gap-2">
                      <ChevronRight className="w-3 h-3 text-[#5E6B8A]" />
                      {scope}: {count} file{count !== 1 ? 's' : ''}
                    </p>
                  ))}
                </div>
              </div>
            </div>
          </GlassCard>

          {/* Action buttons */}
          <div className="flex justify-between">
            <Button variant="secondary" onClick={() => setCurrentStep(2)}>
              Back to Review
            </Button>
            <Button
              variant="danger"
              size="lg"
              disabled={selectedFileCount === 0}
              onClick={() => { setCurrentStep(4); setConfirmVisible(true); }}
            >
              <Trash2 className="w-5 h-5" />
              Execute Cleanup
            </Button>
          </div>
        </div>
      )}

      {/* ──────────────────────────────────────────
       *  STEP 5: Execute
       * ────────────────────────────────────────── */}
      {currentStep === 4 && (
        <div>
          {/* Confirmation dialog */}
          {confirmVisible && !executing && !completed && (
            <GlassCard className="p-8 mb-6" style={{ borderLeft: '4px solid rgba(244, 63, 94, 0.5)' }}>
              <div className="flex flex-col items-center text-center gap-4">
                <div className="w-16 h-16 rounded-full bg-[rgba(244,63,94,0.15)] flex items-center justify-center">
                  <AlertTriangle className="w-8 h-8 text-[#F43F5E]" />
                </div>
                <h2 className="text-xl font-bold text-[#F0F4FF]">Are you sure?</h2>
                <p className="text-[#A8B4D0] text-sm max-w-md">
                  This will delete{' '}
                  <span className="text-[#F0F4FF] font-semibold">{formatNumber(selectedFileCount)} files</span>{' '}
                  ({formatBytes(selectedFileBytes)}). Deleted files can be restored within 7 days.
                </p>
                <div className="flex gap-3 mt-2">
                  <Button variant="secondary" size="lg" onClick={() => { setConfirmVisible(false); setCurrentStep(3); }}>
                    Cancel
                  </Button>
                  <Button variant="danger" size="lg" onClick={executeCleanup}>
                    <Trash2 className="w-5 h-5" />
                    Confirm Deletion
                  </Button>
                </div>
              </div>
            </GlassCard>
          )}

          {/* Executing progress */}
          {executing && (
            <GlassCard className="p-12 flex flex-col items-center justify-center gap-6">
              <div className="w-16 h-16 rounded-full bg-[rgba(244,63,94,0.1)] flex items-center justify-center">
                <Trash2 className="w-8 h-8 text-[#F43F5E] animate-pulse" />
              </div>
              <div className="text-center">
                <h2 className="text-xl font-bold text-[#F0F4FF] mb-2">Cleaning up...</h2>
                <p className="text-[#A8B4D0] text-sm">
                  Deleting {formatNumber(selectedFileCount)} files ({formatBytes(selectedFileBytes)})
                </p>
              </div>

              {/* Progress bar */}
              <div className="w-80 space-y-2">
                <div className="h-3 bg-[rgba(20,27,45,0.6)] rounded-full overflow-hidden">
                  <div
                    className="h-full rounded-full transition-all duration-300"
                    style={{
                      width: `${executeProgress}%`,
                      background: 'linear-gradient(90deg, #F43F5E, #E11D48)',
                    }}
                  />
                </div>
                <div className="flex justify-between text-xs text-[#5E6B8A]">
                  <span>Progress</span>
                  <span>{executeProgress}%</span>
                </div>
              </div>
            </GlassCard>
          )}

          {/* Completion */}
          {completed && (
            <div className="space-y-6">
              {/* Success message */}
              <GlassCard className="p-12 flex flex-col items-center justify-center gap-4">
                <div className="w-20 h-20 rounded-full bg-[rgba(16,185,129,0.15)] flex items-center justify-center">
                  <CheckCircle className="w-10 h-10 text-[#10B981]" />
                </div>
                <h2 className="text-2xl font-bold text-[#F0F4FF]">Cleanup Complete!</h2>
                <p className="text-[#A8B4D0] text-sm">
                  Successfully cleaned {formatNumber(deletedCount)} files,
                  recovering {formatBytes(deletedBytes)} of disk space.
                </p>
              </GlassCard>

              {/* Undo banner */}
              <GlassCard
                className="p-4"
                style={{ borderLeft: '4px solid rgba(99, 102, 241, 0.5)' }}
              >
                <div className="flex items-center gap-3">
                  <Undo2 className="w-5 h-5 text-[#6366F1] flex-shrink-0" />
                  <div className="flex-1">
                    <span className="text-[#F0F4FF] text-sm font-medium">
                      {formatNumber(deletedCount)} files deleted.
                    </span>{' '}
                    <span className="text-[#A8B4D0] text-sm">
                      These can be restored within 7 days.
                    </span>
                  </div>
                </div>
              </GlassCard>

              {/* Done button */}
              <div className="flex justify-center">
                <Button variant="primary" size="lg" onClick={resetWizard}>
                  <Sparkles className="w-5 h-5" />
                  Done
                </Button>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
