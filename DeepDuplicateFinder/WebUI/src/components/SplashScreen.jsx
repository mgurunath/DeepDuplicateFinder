import { useState, useCallback, useRef, useEffect } from 'react';

/**
 * SplashScreen — Full-screen video splash that plays once on app startup.
 * Automatically transitions out when the video ends, or on click/key to skip.
 * Shows only once per session (sessionStorage).
 */
export default function SplashScreen({ onComplete }) {
  const [phase, setPhase] = useState('playing'); // playing | fading | done
  const videoRef = useRef(null);

  const finish = useCallback(() => {
    if (phase === 'done') return;
    setPhase('fading');
    setTimeout(() => {
      setPhase('done');
      onComplete();
    }, 600);
  }, [phase, onComplete]);

  // Auto-finish when video ends
  const handleEnded = useCallback(() => {
    finish();
  }, [finish]);

  // Skip on click or keypress
  useEffect(() => {
    const handleKey = (e) => {
      if (e.key === 'Escape' || e.key === 'Enter' || e.key === ' ') {
        finish();
      }
    };
    window.addEventListener('keydown', handleKey);
    return () => window.removeEventListener('keydown', handleKey);
  }, [finish]);

  // Safety timeout — if video fails to load or play, auto-skip after 8s
  useEffect(() => {
    const t = setTimeout(finish, 8000);
    return () => clearTimeout(t);
  }, [finish]);

  if (phase === 'done') return null;

  return (
    <div
      className={`fixed inset-0 z-[9999] flex items-center justify-center cursor-pointer transition-opacity duration-600 ${
        phase === 'fading' ? 'opacity-0' : 'opacity-100'
      }`}
      style={{ background: '#000' }}
      onClick={finish}
      role="button"
      tabIndex={0}
      aria-label="Skip splash screen"
    >
      <video
        ref={videoRef}
        src="/splash.mp4"
        autoPlay
        muted
        playsInline
        onEnded={handleEnded}
        className="max-w-full max-h-full object-contain"
      />

      {/* Skip hint */}
      <div className="absolute bottom-8 left-1/2 -translate-x-1/2 text-white/40 text-xs font-medium tracking-wider">
        CLICK OR PRESS ESC TO SKIP
      </div>
    </div>
  );
}
