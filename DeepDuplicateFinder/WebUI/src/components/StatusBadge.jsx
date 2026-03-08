const variants = {
  critical: 'bg-[rgba(244,63,94,0.12)] text-[#F43F5E] border border-[rgba(244,63,94,0.25)]',
  warning: 'bg-[rgba(245,158,11,0.12)] text-[#F59E0B] border border-[rgba(245,158,11,0.25)]',
  success: 'bg-[rgba(16,185,129,0.12)] text-[#10B981] border border-[rgba(16,185,129,0.25)]',
  info: 'bg-[rgba(59,130,246,0.12)] text-[#3B82F6] border border-[rgba(59,130,246,0.25)]',
  purple: 'bg-[rgba(99,102,241,0.12)] text-[#6366F1] border border-[rgba(99,102,241,0.25)]',
  gold: 'bg-[rgba(245,158,11,0.12)] text-[#F59E0B] border border-[rgba(245,158,11,0.25)]',
};

export default function StatusBadge({ variant = 'info', children, className = '' }) {
  return (
    <span className={`px-2 py-1 rounded-lg text-xs font-semibold inline-flex items-center gap-1 ${variants[variant] || variants.info} ${className}`}>
      {children}
    </span>
  );
}
