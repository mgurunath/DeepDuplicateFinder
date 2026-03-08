import { useState } from 'react';
import { ChevronDown } from 'lucide-react';

/**
 * ExpandableCard — Apple-style glassmorphic card that expands inline
 * when clicked, showing detail content below the summary with a
 * smooth height animation. The parallax page flow adjusts seamlessly.
 *
 * Props:
 *   children     – always-visible summary content
 *   detail       – JSX shown when expanded
 *   className    – extra classes on outer wrapper
 *   defaultOpen  – start expanded (default false)
 *   glassVariant – 'default' | 'strong' (frosted glass intensity)
 */
export default function ExpandableCard({
  children,
  detail,
  className = '',
  defaultOpen = false,
  glassVariant = 'default',
}) {
  const [open, setOpen] = useState(defaultOpen);

  const glassClass = glassVariant === 'strong' ? 'apple-glass-strong' : 'apple-glass';

  return (
    <div
      className={`rounded-2xl card-interactive ${glassClass} ${className}`}
      onClick={() => detail && setOpen((v) => !v)}
      role={detail ? 'button' : undefined}
      tabIndex={detail ? 0 : undefined}
      onKeyDown={(e) => {
        if (detail && (e.key === 'Enter' || e.key === ' ')) {
          e.preventDefault();
          setOpen((v) => !v);
        }
      }}
    >
      {/* Summary row */}
      <div className="relative">
        {children}
        {detail && (
          <div className="absolute top-4 right-4">
            <ChevronDown
              className={`w-4 h-4 text-[#5E6B8A] chevron-rotate ${open ? 'open' : ''}`}
            />
          </div>
        )}
      </div>

      {/* Expandable detail area */}
      {detail && (
        <div className={`expandable-content ${open ? 'expanded' : ''}`}>
          <div>
            <div className="apple-divider" />
            <div className="px-4 pb-4" onClick={(e) => e.stopPropagation()}>
              {detail}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
