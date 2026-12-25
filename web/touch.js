'use strict';

const EDGE = 60;
const STILL = 12;

/** Touches that began along the bottom, as iPadOS reported them, until the page reports them on. */
const NO_EDGE = { down: 0, up: 0, cancel: 0, lowest: -1 };
const edge = { ...NO_EDGE };

const isEdge = (point) => point.y > innerHeight - EDGE;

/**
 * Reports every finger on the surface, so Windows can treat them as its own.
 * Calls send([[finger, 'down' | 'move' | 'up' | 'cancel', point], ...]).
 */
function watchTouches(surface, send) {
  const fingers = new Map();
  const starts = new Map();
  const moved = new Set();
  let frame = 0;

  /** Sends at most one move per screen refresh, for all fingers together. */
  function flush(...changes) {
    cancelAnimationFrame(frame);
    frame = 0;
    const moves = [...moved].map((id) => [id, 'move', fingers.get(id)]);
    moved.clear();
    if (moves.length) send(moves);
    if (changes.length) send(changes);
  }

  surface.addEventListener('pointerdown', (event) => {
    if (event.button !== 0) return;
    surface.setPointerCapture(event.pointerId);
    const point = { x: event.clientX, y: event.clientY };
    fingers.set(event.pointerId, point);
    starts.set(event.pointerId, point);
    if (isEdge(point)) {
      const height = innerHeight - point.y;
      edge.lowest = edge.down++ ? Math.min(edge.lowest, height) : height;
    }
    flush([event.pointerId, 'down', point]);
  });

  surface.addEventListener('pointermove', (event) => {
    if (!fingers.has(event.pointerId)) return;
    fingers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    moved.add(event.pointerId);
    if (!frame) frame = requestAnimationFrame(() => flush());
  });

  /** iPadOS cancels taps along the bottom, where its dock and the Windows taskbar both are. */
  function isEdgeTap(id, point) {
    const start = starts.get(id);
    return isEdge(start) && Math.hypot(point.x - start.x, point.y - start.y) < STILL;
  }

  const lift = (kind) => (event) => {
    const point = fingers.get(event.pointerId);
    if (!point) return;
    if (isEdge(starts.get(event.pointerId))) edge[kind]++;
    flush([event.pointerId, kind === 'cancel' && isEdgeTap(event.pointerId, point) ? 'up' : kind, point]);
    fingers.delete(event.pointerId);
    starts.delete(event.pointerId);
  };
  surface.addEventListener('pointerup', lift('up'));
  surface.addEventListener('pointercancel', lift('cancel'));

  // Stops Safari from selecting, zooming or scrolling during a touch.
  for (const type of ['touchstart', 'touchmove']) {
    surface.addEventListener(type, (event) => event.preventDefault(), { passive: false });
  }
  surface.addEventListener('contextmenu', (event) => event.preventDefault());

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible' || !fingers.size) return;
    flush(...[...fingers].map(([id, point]) => [id, 'cancel', point]));
    fingers.clear();
    starts.clear();
  });
}
