export default function GlassCard({ children, className = '', hover = false, onClick, glass = 'default' }) {
  const glassClass = glass === 'strong' ? 'apple-glass-strong' : 'apple-glass';
  return (
    <div
      onClick={onClick}
      className={`${glassClass} rounded-2xl transition-all duration-300 ${
        hover ? 'hover:shadow-[0_0_30px_rgba(0,212,255,0.15)] hover:border-[rgba(0,212,255,0.3)] cursor-pointer hover:-translate-y-0.5' : ''
      } ${className}`}
    >
      {children}
    </div>
  );
}
