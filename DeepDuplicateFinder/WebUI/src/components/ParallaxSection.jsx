import { useRef, useEffect, useState } from 'react';

/**
 * ParallaxSection — wraps children in a scroll-reveal section with
 * optional parallax background shift. Uses IntersectionObserver for
 * performant "reveal on scroll" behaviour (Apple product page style).
 *
 * Props:
 *   speed   – parallax multiplier (0 = no shift, 0.3 = subtle, default 0.15)
 *   delay   – stagger delay in ms for the reveal animation
 *   className – extra classes on the outer wrapper
 */
export default function ParallaxSection({ children, speed = 0.15, delay = 0, className = '' }) {
  const ref = useRef(null);
  const [visible, setVisible] = useState(false);
  const [offset, setOffset] = useState(0);

  /* Reveal on scroll via IntersectionObserver */
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const observer = new IntersectionObserver(
      ([entry]) => {
        if (entry.isIntersecting) {
          setVisible(true);
          observer.unobserve(el);
        }
      },
      { threshold: 0.08 }
    );
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  /* Parallax offset driven by scroll position */
  useEffect(() => {
    const container = ref.current?.closest('.parallax-container');
    if (!container || speed === 0) return;

    const onScroll = () => {
      const el = ref.current;
      if (!el) return;
      const rect = el.getBoundingClientRect();
      const containerRect = container.getBoundingClientRect();
      const relativeTop = rect.top - containerRect.top;
      setOffset(relativeTop * speed * -1);
    };

    container.addEventListener('scroll', onScroll, { passive: true });
    return () => container.removeEventListener('scroll', onScroll);
  }, [speed]);

  return (
    <div
      ref={ref}
      className={`reveal-section ${visible ? 'visible' : ''} ${className}`}
      style={{ transitionDelay: `${delay}ms` }}
    >
      {speed !== 0 && (
        <div
          className="absolute inset-0 pointer-events-none"
          style={{ transform: `translateY(${offset}px)`, willChange: 'transform' }}
          aria-hidden
        />
      )}
      {children}
    </div>
  );
}
