'use client';
import { useEffect, useRef } from 'react';

/** Loads and plays a clip while it is in view. A click pauses it, browsers that refuse to play by themselves get controls. */
export function ClipVideo({ src, poster, alt }: { src: string; poster?: string; alt: string }) {
  const ref = useRef<HTMLVideoElement>(null);

  useEffect(() => {
    const video = ref.current!;
    video.muted = true;
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) {
      video.controls = true;
      return;
    }

    let paused = false;
    const play = () =>
      video.play().catch((error) => {
        if (error.name === 'NotAllowedError') video.controls = true;
      });
    const observer = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) video.pause();
      else if (!paused) play();
    }, { threshold: 0.25 });
    const toggle = () => {
      if (video.controls) return;
      paused = !video.paused;
      if (paused) video.pause();
      else play();
    };

    observer.observe(video);
    video.addEventListener('click', toggle);
    return () => {
      observer.disconnect();
      video.removeEventListener('click', toggle);
    };
  }, []);

  return (
    <video ref={ref} src={src} poster={poster} aria-label={alt} title="Click to pause or play" width={1640} height={920}
      muted loop playsInline preload="none" className="aspect-[1640/920] h-auto w-full rounded-lg border" />
  );
}
