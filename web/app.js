'use strict';

const $ = (id) => document.getElementById(id);
const video = $('screen');
const sound = $('sound');
const pointer = $('pointer');
const key = location.hash.slice(1);

const RETRY_MS = 1500;
const LOST_AFTER_MS = 4000;
const MENU_HINT_MS = 4000;
const RESUME_CHECK_MS = 1500;

let peer = null;
let active = false;
let retryTimer = 0;
let lostTimer = 0;
let menuTimer = 0;
let menuShown = false;
let control = null;
let wakeLock = null;
let host = {};
let previous = null;
let lastHeard = 0;
let cursor = null;
let shapes = new Map();

function show(message, canStart = false) {
  $('message').textContent = message;
  $('start').hidden = !canStart;
  $('panel').hidden = false;
  $('dock').hidden = true;
  setMenu(false);
}

async function post(path, body) {
  const response = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${key}` },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(8000)
  });
  if (response.status === 401) {
    active = false;
    throw new Error('This code has expired. Scan the new code on your laptop.');
  }
  if (!response.ok) {
    const details = await response.json().catch(() => ({}));
    throw new Error(details.error || 'The laptop did not accept the connection.');
  }
  return response.status === 204 ? null : response.json();
}

function gathered(connection) {
  if (connection.iceGatheringState === 'complete') return Promise.resolve();
  return new Promise((resolve) => {
    const done = () => { if (connection.iceGatheringState === 'complete') resolve(); };
    connection.addEventListener('icegatheringstatechange', done);
    setTimeout(resolve, 1500);
  });
}

function close() {
  clearTimeout(retryTimer);
  clearTimeout(lostTimer);
  peer?.close();
  peer = null;
  control = null;
  previous = null;
  cursor = null;
  shapes = new Map();
  pointer.hidden = true;
}

function retry(message) {
  close();
  show(message, !active);
  if (active && document.visibilityState === 'visible') retryTimer = setTimeout(connect, RETRY_MS);
}

async function connect() {
  close();
  const connection = new RTCPeerConnection({ iceServers: [] });
  peer = connection;

  connection.ontrack = ({ receiver, streams, track }) => {
    if ('jitterBufferTarget' in receiver) receiver.jitterBufferTarget = 0;
    if ('playoutDelayHint' in receiver) receiver.playoutDelayHint = 0;
    const player = track.kind === 'audio' ? sound : video;
    if (track.kind === 'audio') receiver.jitterBufferTarget = null;
    player.srcObject = streams[0] || new MediaStream([track]);
    player.play().catch(() => {});
  };

  connection.ondatachannel = ({ channel }) => {
    if (channel.label === 'control' && connection === peer) control = channel;
    channel.onmessage = ({ data }) => {
      if (connection !== peer) return;
      lastHeard = performance.now();
      const message = JSON.parse(data);
      if (channel.label === 'cursor') {
        const [sequence, x, y, shape] = message;
        if (cursor && sequence < cursor.sequence) return;
        cursor = { sequence, x, y, shape };
        drawCursor();
      } else if (message.type === 'cursor') {
        shapes.set(message.id, message);
        drawCursor();
      } else if (message.type === 'stats') {
        host = message;
        showSound();
      }
    };
  };

  connection.onconnectionstatechange = () => {
    if (connection !== peer) return;
    clearTimeout(lostTimer);
    if (connection.connectionState === 'connected') {
      $('panel').hidden = true;
      $('dock').hidden = false;
      if (!menuShown) hintMenu();
      keepAwake();
    } else if (connection.connectionState === 'disconnected') {
      lostTimer = setTimeout(() => retry('Connection lost. Reconnecting…'), LOST_AFTER_MS);
    } else if (connection.connectionState === 'failed') {
      retry('Could not reach the laptop. Trying again…');
    }
  };

  try {
    const ratio = window.devicePixelRatio || 1;
    const session = await post('/api/session', {
      width: Math.round(screen.width * ratio),
      height: Math.round(screen.height * ratio)
    });
    if (connection !== peer) return;
    await connection.setRemoteDescription({ type: 'offer', sdp: session.sdp });
    const answer = await connection.createAnswer();
    answer.sdp = answer.sdp.replace(/useinbandfec=1(?!;stereo)/, 'useinbandfec=1;stereo=1');
    await connection.setLocalDescription(answer);
    await gathered(connection);
    if (connection !== peer) return;
    await post(`/api/session/${session.id}/answer`, { sdp: connection.localDescription.sdp });
  } catch (error) {
    if (connection !== peer) return;
    const offline = error instanceof TypeError || error.name === 'TimeoutError';
    retry(offline ? 'Cannot reach the laptop. Check that both are on the same network.' : error.message);
  }
}

/** Where the picture sits on the page, since it may have black bars beside it. */
function picture() {
  const scale = Math.min(video.clientWidth / video.videoWidth, video.clientHeight / video.videoHeight);
  return {
    scale,
    left: (video.clientWidth - video.videoWidth * scale) / 2,
    top: (video.clientHeight - video.videoHeight * scale) / 2
  };
}

/** Sends a touch to the laptop, as a position from 0 to 1 across the picture. */
function sendTouch(kind, point, distance) {
  if (control?.readyState !== 'open' || !video.videoWidth) return;
  const { scale, left, top } = picture();
  const message = [
    kind,
    (point.x - left) / (video.videoWidth * scale),
    (point.y - top) / (video.videoHeight * scale)
  ];
  if (distance) message.push(distance.x / scale, distance.y / scale);
  control.send(JSON.stringify(message));
}

/** The cursor arrives apart from the video, so it is drawn on top at the same scale. */
function drawCursor() {
  const shape = cursor && shapes.get(cursor.shape);
  pointer.hidden = !shape || !video.videoWidth;
  if (pointer.hidden) return;

  if (pointer.dataset.shape !== `${shape.id}`) {
    pointer.dataset.shape = shape.id;
    pointer.src = `data:image/png;base64,${shape.png}`;
  }
  const { scale, left, top } = picture();
  const x = left + (cursor.x - shape.x) * scale;
  const y = top + (cursor.y - shape.y) * scale;
  pointer.style.transform = `translate(${x}px, ${y}px) scale(${scale})`;
}

function showSound() {
  $('toggle-sound').textContent = host.soundOnViewer ? 'Sound: this screen' : 'Sound: laptop';
}

async function keepAwake() {
  if (!active || document.visibilityState !== 'visible' || (wakeLock && !wakeLock.released)) return;
  try {
    wakeLock = await navigator.wakeLock?.request('screen');
  } catch {
    wakeLock = null;
  }
}

/** iPadOS pauses this page while another app is open, so check the stream on return. */
function resume() {
  if (!active || document.visibilityState !== 'visible') return;
  keepAwake();
  if (peer?.connectionState !== 'connected') {
    show('Reconnecting…');
    connect();
    return;
  }
  video.play().catch(() => {});
  sound.play().catch(() => {});
  const returned = performance.now();
  const connection = peer;
  setTimeout(() => {
    if (connection === peer && document.visibilityState === 'visible' && lastHeard < returned) connect();
  }, RESUME_CHECK_MS);
}

function setMenu(open) {
  clearTimeout(menuTimer);
  $('tools').hidden = !open;
  $('menu').setAttribute('aria-expanded', open);
}

/** Opens the menu briefly the first time, so its button is easy to find later. */
function hintMenu() {
  menuShown = true;
  setMenu(true);
  menuTimer = setTimeout(() => setMenu(false), MENU_HINT_MS);
}

function placeDock({ left, height }) {
  $('dock').classList.toggle('left', left);
  $('dock').style.setProperty('--dock-top', `clamp(40px, ${height * 100}%, 100% - 40px)`);
}

/** Tapping the button opens the menu. Dragging moves it along either side. */
function watchMenuButton() {
  const button = $('menu');
  let start = null;
  let place = null;

  button.addEventListener('pointerdown', (event) => {
    start = { x: event.clientX, y: event.clientY };
    place = null;
    button.setPointerCapture(event.pointerId);
  });
  button.addEventListener('pointermove', (event) => {
    if (!start || (!place && Math.hypot(event.clientX - start.x, event.clientY - start.y) < 10)) return;
    place = { left: event.clientX < innerWidth / 2, height: event.clientY / innerHeight };
    placeDock(place);
  });
  for (const type of ['pointerup', 'pointercancel']) {
    button.addEventListener(type, () => {
      start = null;
      if (place) localStorage.setItem('dock', JSON.stringify(place));
    });
  }
  button.addEventListener('click', () => {
    if (!place) setMenu($('tools').hidden);
    place = null;
  });

  const saved = localStorage.getItem('dock');
  if (saved) placeDock(JSON.parse(saved));
}

async function measure() {
  if (!peer || $('stats').hidden) return;
  let inbound = null;
  let roundTrip = 0;
  for (const report of (await peer.getStats()).values()) {
    if (report.type === 'inbound-rtp' && report.kind === 'video') inbound = report;
    if (report.type === 'candidate-pair' && report.nominated && report.currentRoundTripTime !== undefined) {
      roundTrip = report.currentRoundTripTime * 1000;
    }
  }
  if (!inbound) return;

  if (previous) {
    const seconds = (inbound.timestamp - previous.timestamp) / 1000;
    const delta = (name) => (inbound[name] || 0) - (previous[name] || 0);
    const average = (total, count) => (delta(count) > 0 ? delta(total) / delta(count) * 1000 : 0);
    const buffer = average('jitterBufferDelay', 'jitterBufferEmittedCount');
    const decode = average('totalDecodeTime', 'framesDecoded');
    const latency = (host.encodeMs || 0) + roundTrip / 2 + buffer + decode;

    $('stats').textContent = [
      `${video.videoWidth} x ${video.videoHeight}`,
      `${(delta('framesDecoded') / seconds).toFixed(0)} FPS`,
      `${(delta('bytesReceived') * 8 / seconds / 1e6).toFixed(1)} Mbps`,
      `~${latency.toFixed(0)} ms latency`,
      `  encode ${(host.encodeMs || 0).toFixed(0)}  network ${(roundTrip / 2).toFixed(0)}  buffer ${buffer.toFixed(0)}  decode ${decode.toFixed(0)}`,
      `${delta('packetsLost')} lost, ${delta('framesDropped')} dropped`,
      host.encoder || ''
    ].join('\n');
  }
  previous = inbound;
}

$('start').addEventListener('click', () => {
  active = true;
  show('Connecting…');
  // Safari only allows sound later if playback was first asked for during a tap.
  sound.play().catch(() => {});
  keepAwake();
  connect();
});

$('full').addEventListener('click', () => {
  setMenu(false);
  const root = document.documentElement;
  const current = document.fullscreenElement || document.webkitFullscreenElement;
  if (current) (document.exitFullscreen || document.webkitExitFullscreen).call(document);
  else (root.requestFullscreen || root.webkitRequestFullscreen)?.call(root);
});

$('toggle-sound').addEventListener('click', async () => {
  sound.play().catch(() => {});
  const onViewer = !host.soundOnViewer;
  try {
    await post('/api/sound', { onViewer });
    host.soundOnViewer = onViewer;
    showSound();
  } catch {
    // The label keeps showing what the laptop last reported.
  }
});

$('toggle-stats').addEventListener('click', () => {
  $('stats').hidden = !$('stats').hidden;
  previous = null;
});

// The touch that closes the menu must not also click on the laptop.
video.addEventListener('pointerdown', (event) => {
  if ($('tools').hidden) return;
  setMenu(false);
  event.stopImmediatePropagation();
});
watchTouches(video, sendTouch);
watchMenuButton();
document.addEventListener('pointerup', () => { if (active && sound.paused) sound.play().catch(() => {}); });
window.addEventListener('resize', drawCursor);
video.addEventListener('resize', drawCursor);
document.addEventListener('visibilitychange', resume);
window.addEventListener('pageshow', (event) => { if (event.persisted) resume(); });
setInterval(measure, 1000);

if (!key) show('Scan the code shown by DuoView on your laptop to open this page.');
