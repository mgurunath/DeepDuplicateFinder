const variants = {
  primary: 'bg-gradient-to-r from-[#3B82F6] to-[#6366F1] text-white hover:shadow-[0_0_25px_rgba(59,130,246,0.5)] hover:from-[#2563EB] hover:to-[#4F46E5]',
  secondary: 'bg-[rgba(30,41,59,0.8)] text-[#E5E7EB] border border-[rgba(71,85,105,0.6)] hover:border-[#3B82F6] hover:bg-[rgba(30,41,59,0.95)]',
  danger: 'bg-[rgba(244,63,94,0.15)] text-[#F43F5E] border border-[rgba(244,63,94,0.3)] hover:bg-[rgba(244,63,94,0.25)]',
  success: 'bg-[rgba(16,185,129,0.15)] text-[#10B981] border border-[rgba(16,185,129,0.3)] hover:bg-[rgba(16,185,129,0.25)]',
};

const sizes = {
  sm: 'px-3 py-1.5 text-xs',
  md: 'px-4 py-2 text-sm',
  lg: 'px-6 py-3 text-base',
};

export default function Button({ variant = 'primary', size = 'md', children, className = '', onClick, disabled }) {
  return (
    <button
      onClick={onClick}
      disabled={disabled}
      className={`rounded-lg font-semibold transition-all duration-300 flex items-center justify-center gap-2 ${variants[variant]} ${sizes[size]} ${disabled ? 'opacity-50 cursor-not-allowed' : ''} ${className}`}
    >
      {children}
    </button>
  );
}
