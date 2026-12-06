import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from "react";

/** True on a desktop pointer when the visitor has not asked for reduced motion. */
export function canAnimatePointer(): boolean {
  return typeof window !== "undefined"
    && window.matchMedia("(pointer: fine) and (hover: hover) and (prefers-reduced-motion: no-preference)").matches;
}

function prefersReducedMotion(): boolean {
  return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
}

/** Pointer handlers that tilt a card toward the pointer (sets --rx / --ry on it). */
export function tiltHandlers() {
  return {
    onPointerMove(event: ReactPointerEvent<HTMLElement>) {
      if (event.pointerType !== "mouse" || !canAnimatePointer()) return;
      const card = event.currentTarget;
      const box = card.getBoundingClientRect();
      const px = (event.clientX - box.left) / box.width - 0.5;
      const py = (event.clientY - box.top) / box.height - 0.5;
      card.style.setProperty("--rx", `${(-py * 7).toFixed(2)}deg`);
      card.style.setProperty("--ry", `${(px * 9).toFixed(2)}deg`);
      card.style.setProperty("--gx", `${((px + 0.5) * 100).toFixed(1)}%`);
      card.style.setProperty("--gy", `${((py + 0.5) * 100).toFixed(1)}%`);
    },
    onPointerLeave(event: ReactPointerEvent<HTMLElement>) {
      const card = event.currentTarget;
      card.style.setProperty("--rx", "0deg");
      card.style.setProperty("--ry", "0deg");
    },
  };
}

/** Pointer handlers that pull a button a little toward the pointer (sets --mx / --my on it). */
export function magneticHandlers() {
  return {
    onPointerMove(event: ReactPointerEvent<HTMLElement>) {
      if (event.pointerType !== "mouse" || !canAnimatePointer()) return;
      const button = event.currentTarget;
      const box = button.getBoundingClientRect();
      button.style.setProperty("--mx", `${((event.clientX - box.left - box.width / 2) * 0.18).toFixed(1)}px`);
      button.style.setProperty("--my", `${((event.clientY - box.top - box.height / 2) * 0.3).toFixed(1)}px`);
    },
    onPointerLeave(event: ReactPointerEvent<HTMLElement>) {
      event.currentTarget.style.setProperty("--mx", "0px");
      event.currentTarget.style.setProperty("--my", "0px");
    },
  };
}

/**
 * Types the text out letter by letter after a delay. The untyped rest is laid out but invisible,
 * so every letter appears in its final place and nothing shifts, centred or not.
 */
export function Typewriter({ text, delay = 0, speed = 32 }: { text: string; delay?: number; speed?: number }) {
  const [count, setCount] = useState(0);
  const [done, setDone] = useState(false);

  useEffect(() => {
    if (prefersReducedMotion()) {
      setCount(text.length);
      setDone(true);
      return;
    }
    let timer = window.setTimeout(function tick() {
      setCount((current) => {
        const next = current + 1;
        if (next >= text.length) {
          setDone(true);
          return text.length;
        }
        timer = window.setTimeout(tick, speed);
        return next;
      });
    }, delay);
    return () => window.clearTimeout(timer);
  }, [text, delay, speed]);

  return (
    <span className={`landing-type${done ? " is-done" : ""}`}>
      <span aria-hidden="true">
        {text.slice(0, count)}
        <span className="landing-type__caret" />
        <span className="landing-type__rest">{text.slice(count)}</span>
      </span>
      <span className="visually-hidden">{text}</span>
    </span>
  );
}

const glyphs = "0123456789#%&*";

/**
 * A case number that scrambles like a decoder before it settles: once when `start` turns true,
 * and again each time the pointer enters the nearest `replayOn` ancestor (its card).
 */
export function Decode({ value, start, delay = 0, replayOn }: { value: string; start: boolean; delay?: number; replayOn?: string }) {
  const [shown, setShown] = useState(value);
  const [runs, setRuns] = useState(0);
  const ref = useRef<HTMLSpanElement>(null);

  useEffect(() => {
    const host = replayOn ? ref.current?.closest(replayOn) : null;
    if (!host) return;
    const replay = () => setRuns((count) => count + 1);
    host.addEventListener("pointerenter", replay);
    return () => host.removeEventListener("pointerenter", replay);
  }, [replayOn]);

  useEffect(() => {
    if (!start || prefersReducedMotion()) {
      setShown(value);
      return;
    }
    let step = 0;
    let interval = 0;
    const steps = 14;
    const timer = window.setTimeout(() => {
      interval = window.setInterval(() => {
        step += 1;
        const settled = Math.floor((step / steps) * value.length);
        setShown(value.split("").map((char, index) =>
          index < settled ? char : glyphs[Math.floor(Math.random() * glyphs.length)]).join(""));
        if (step >= steps) {
          window.clearInterval(interval);
          setShown(value);
        }
      }, 55);
    }, runs === 0 ? delay : 0);
    return () => {
      window.clearTimeout(timer);
      window.clearInterval(interval);
    };
  }, [value, start, delay, runs]);

  return <span ref={ref}>{shown}</span>;
}
