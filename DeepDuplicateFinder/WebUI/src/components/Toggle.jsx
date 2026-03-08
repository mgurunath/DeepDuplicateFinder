export default function Toggle({ enabled, onToggle, small = false }) {
  const sz = small ? 'w-12 h-6' : 'w-14 h-7';
  const dot = small ? 'w-4 h-4' : 'w-5 h-5';

  return (
    <div
      onClick={onToggle}
      className={`${sz} rounded-full flex items-center px-1 cursor-pointer transition-all duration-300 ${
        enabled
          ? 'bg-gradient-to-r from-[#00D4FF] to-[#00E5A0] shadow-[0_0_10px_rgba(0,212,255,0.4)]'
          : 'bg-[#141B2D]'
      }`}
    >
      <div
        className={`${dot} rounded-full shadow-lg transition-all duration-300 ${
          enabled ? 'bg-white ml-auto' : 'bg-[#5E6B8A]'
        }`}
      />
    </div>
  );
}
