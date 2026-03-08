/**
 * DeepSearch Logo – concentric circles with network nodes, cyan→blue gradient, orange core.
 * Designed to match the official branding.
 */
export default function DeepSearchLogo({ size = 36, className = '' }) {
  const id = 'ds-logo-grad';
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 100 100"
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
      className={className}
    >
      <defs>
        <linearGradient id={id} x1="0%" y1="0%" x2="100%" y2="100%">
          <stop offset="0%" stopColor="#00D4FF" />
          <stop offset="100%" stopColor="#3B82F6" />
        </linearGradient>
      </defs>

      {/* Outer ring */}
      <circle cx="50" cy="50" r="44" stroke={`url(#${id})`} strokeWidth="2.5" fill="none" />

      {/* Network lines (connecting outer nodes through center) */}
      <line x1="50" y1="6" x2="50" y2="94" stroke={`url(#${id})`} strokeWidth="0.8" opacity="0.4" />
      <line x1="6" y1="50" x2="94" y2="50" stroke={`url(#${id})`} strokeWidth="0.8" opacity="0.4" />
      <line x1="18" y1="18" x2="82" y2="82" stroke={`url(#${id})`} strokeWidth="0.8" opacity="0.4" />
      <line x1="82" y1="18" x2="18" y2="82" stroke={`url(#${id})`} strokeWidth="0.8" opacity="0.4" />

      {/* Middle ring */}
      <circle cx="50" cy="50" r="28" stroke={`url(#${id})`} strokeWidth="2" fill="none" />

      {/* Inner ring */}
      <circle cx="50" cy="50" r="14" stroke={`url(#${id})`} strokeWidth="2" fill="none" />

      {/* Orange core */}
      <circle cx="50" cy="50" r="7" fill="#E8623E" />

      {/* Outer nodes (8 dots on outer ring) */}
      {[0, 45, 90, 135, 180, 225, 270, 315].map((deg) => {
        const rad = (deg * Math.PI) / 180;
        const x = 50 + 44 * Math.cos(rad);
        const y = 50 + 44 * Math.sin(rad);
        return <circle key={deg} cx={x} cy={y} r="3.5" fill={`url(#${id})`} />;
      })}
    </svg>
  );
}
