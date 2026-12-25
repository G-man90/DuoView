'use strict';

const LONG_PRESS_MS = 500;
const DOUBLE_TAP_MS = 500;
const DOUBLE_TAP_DISTANCE = 30;
const DRAG_DISTANCE = 10;
const GLIDE_FRICTION = 0.004;

/**
 * Turns touches into mouse actions: tap, drag, long press to right-click and
 * two-finger scroll. Calls act(kind, point) or act('scroll', point, distance).
 */
function watchTouches(surface, act) {
  const fingers = new Map();
  let state = 'idle';
  let start = null;
  let latest = null;
  let lastTap = null;
  let pressTimer = 0;
  let frame = 0;
  let glide = 0;
  let scrolled = { x: 0, y: 0 };
  let speed = { x: 0, y: 0, time: 0 };

  const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
  const centre = () => {
    const all = [...fingers.values()];
    return { x: all.reduce((sum, f) => sum + f.x, 0) / all.length, y: all.reduce((sum, f) => sum + f.y, 0) / all.length };
  };

  /** Sends at most one move or scroll per screen refresh. */
  function flush() {
    cancelAnimationFrame(frame);
    frame = 0;
    if (state === 'drag') act('move', latest);
    if (state === 'scroll' && (scrolled.x || scrolled.y)) {
      act('scroll', start, scrolled);
      scrolled = { x: 0, y: 0 };
    }
  }

  function schedule() {
    if (!frame) frame = requestAnimationFrame(flush);
  }

  function beginScroll() {
    state = 'scroll';
    start = latest = centre();
    scrolled = { x: 0, y: 0 };
    speed = { x: 0, y: 0, time: performance.now() };
  }

  function trackScroll() {
    const now = performance.now();
    const point = centre();
    const moved = { x: point.x - latest.x, y: point.y - latest.y };
    const elapsed = Math.max(1, now - speed.time);
    const blend = Math.min(1, elapsed / 50);
    speed = {
      x: speed.x + (moved.x / elapsed - speed.x) * blend,
      y: speed.y + (moved.y / elapsed - speed.y) * blend,
      time: now
    };
    scrolled.x += moved.x;
    scrolled.y += moved.y;
    latest = point;
    schedule();
  }

  function startGlide() {
    if (performance.now() - speed.time > 60) return;
    const point = start;
    let { x, y, time } = speed;
    const step = (now) => {
      const elapsed = Math.max(0, now - time);
      time = now;
      const slow = Math.exp(-GLIDE_FRICTION * elapsed);
      x *= slow;
      y *= slow;
      if (Math.hypot(x, y) < 0.03) return;
      act('scroll', point, { x: x * elapsed, y: y * elapsed });
      glide = requestAnimationFrame(step);
    };
    glide = requestAnimationFrame(step);
  }

  function tap() {
    // Windows only sees a double-click when both clicks land on the same spot.
    const now = performance.now();
    const again = lastTap && now - lastTap.time < DOUBLE_TAP_MS && distance(lastTap.point, start) < DOUBLE_TAP_DISTANCE;
    const point = again ? lastTap.point : start;
    lastTap = again ? null : { point, time: now };
    act('click', point);
  }

  function finish(cancelled) {
    clearTimeout(pressTimer);
    flush();
    if (state === 'press' && !cancelled) tap();
    if (state === 'drag') act('up', latest);
    if (state === 'scroll' && !cancelled) startGlide();
    state = fingers.size && !cancelled ? 'done' : 'idle';
  }

  surface.addEventListener('pointerdown', (event) => {
    if (event.button !== 0) return;
    cancelAnimationFrame(glide);
    fingers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (fingers.size === 1) {
      state = 'press';
      start = latest = { x: event.clientX, y: event.clientY };
      pressTimer = setTimeout(() => {
        state = 'done';
        act('context', start);
      }, LONG_PRESS_MS);
    } else if (fingers.size === 2 && state === 'press') {
      clearTimeout(pressTimer);
      beginScroll();
    }
  });

  surface.addEventListener('pointermove', (event) => {
    const finger = fingers.get(event.pointerId);
    if (!finger) return;
    finger.x = event.clientX;
    finger.y = event.clientY;
    if (state === 'scroll') {
      trackScroll();
      return;
    }
    if (state !== 'press' && state !== 'drag') return;
    if (fingers.size > 1 && event.pointerId !== fingers.keys().next().value) return;
    latest = { x: event.clientX, y: event.clientY };
    if (state === 'press' && distance(start, latest) > DRAG_DISTANCE) {
      clearTimeout(pressTimer);
      act('down', start);
      state = 'drag';
    }
    if (state === 'drag') schedule();
  });

  const lift = (event) => {
    const first = fingers.keys().next().value === event.pointerId;
    if (!fingers.delete(event.pointerId)) return;
    const cancelled = event.type === 'pointercancel';
    if (state === 'scroll' || first) finish(cancelled);
    if (!fingers.size) state = 'idle';
  };
  surface.addEventListener('pointerup', lift);
  surface.addEventListener('pointercancel', lift);

  // Stops Safari from selecting, zooming or closing full screen during a gesture.
  for (const type of ['touchstart', 'touchmove']) {
    surface.addEventListener(type, (event) => event.preventDefault(), { passive: false });
  }
  surface.addEventListener('contextmenu', (event) => event.preventDefault());

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') return;
    cancelAnimationFrame(glide);
    fingers.clear();
    finish(true);
  });
}
