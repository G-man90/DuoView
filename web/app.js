'use strict';

const $ = (id) => document.getElementById(id);
const video = $('screen');
const sound = $('sound');
const pointer = $('pointer');
const page = crypto.randomUUID();
const onHomeScreen = navigator.standalone || matchMedia('(display-mode: standalone)').matches;

const RETRY_MS = 1500;
const LOST_AFTER_MS = 4000;
const MENU_HINT_MS = 4000;
const RESUME_CHECK_MS = 1500;
const MAX_STRETCH = 1.1;
const LIFT = 12; // the padding below #screen in style.css
const PAIR_PREFIX = 'pair-';

let key = '';
let peer = null;
let active = false;
let retryTimer = 0;
let lostTimer = 0;
let menuTimer = 0;
let menuShown = false;
let control = null;
let wakeLock = null;
// From the Home Screen, only full screen hides the iPad's status bar.
let wantFull = Boolean(onHomeScreen) && localStorage.getItem('full') !== 'off';
let host = {};
let previous = null;
let lastHeard = 0;
let lastTouch = 'No touch yet';
let cursor = null;
let shapes = new Map();

function show(message, canStart = false) {
  $('message').textContent = message;
  $('start').hidden = !canStart;
  $('panel').hidden = false;
  $('dock').hidden = true;
  setMenu(false);
}

async function post(path, body, timeout = 8000) {
  const response = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${key}` },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(timeout)
  });
  if (response.status === 401) {
    active = false;
    throw new Error('This iPad is not paired. Scan the code DuoView shows on your laptop.');
  }
  if (response.status === 409) {
    active = false;
    throw new Error('DuoView is open on another screen.');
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
  show(message, !active && Boolean(key));
  if (active && document.visibilityState === 'visible') retryTimer = setTimeout(() => connect(false), RETRY_MS);
}

/** Only someone at this screen may take over from another one, or the two would keep swapping. */
async function connect(takeOver) {
  close();
  const connection = new RTCPeerConnection({ iceServers: [] });
  peer = connection;

  connection.ontrack = ({ receiver, streams, track }) => {
    if ('jitterBufferTarget' in receiver) receiver.jitterBufferTarget = 0;
    if ('playoutDelayHint' in receiver) receiver.playoutDelayHint = 0;
    const player = track.kind === 'audio' ? sound : video;
    if (track.kind === 'audio') receiver.jitterBufferTarget = null;
    player.srcObject = streams[0] || new MediaStream([track]);
    play(player);
  };

  connection.ondatachannel = ({ channel }) => {
    if (channel.label === 'control' && connection === peer) control = channel;
    channel.onclose = () => { if (connection === peer) retry('Connection lost. Reconnecting…'); };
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
        showSwitches();
        measure(channel);
      }
    };
  };

  connection.onconnectionstatechange = () => {
    if (connection !== peer) return;
    clearTimeout(lostTimer);
    if (connection.connectionState === 'connected') {
      lastHeard = performance.now();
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
      height: Math.round(screen.height * ratio),
      page,
      takeOver
    }, 20000);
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

/** In Low Power Mode, iPadOS will not start a video until the screen is touched. */
function play(player) {
  player.play().catch((error) => {
    if (player === video && error.name === 'NotAllowedError') show('Tap Start to show your second screen.', true);
  });
}

/** Where the picture sits on the page. Thin black bars are stretched away; wide ones stay. */
function picture() {
  let x = video.clientWidth / video.videoWidth;
  const height = video.clientHeight - LIFT;
  let y = height / video.videoHeight;
  const fills = Math.max(x, y) <= Math.min(x, y) * MAX_STRETCH;
  if (!fills) x = y = Math.min(x, y);
  return {
    fills,
    scaleX: x,
    scaleY: y,
    left: (video.clientWidth - video.videoWidth * x) / 2,
    top: (height - video.videoHeight * y) / 2
  };
}

function fitPicture() {
  if (video.videoWidth) video.style.objectFit = picture().fills ? 'fill' : 'contain';
  drawCursor();
}

/** Sends fingers to the laptop, as positions from 0 to 1 across the picture. Just below it counts as its last row. */
function sendTouches(fingers) {
  const [, kind, point] = fingers.at(-1);
  lastTouch = `Touch ${kind} at ${point.x.toFixed(0)}, ${point.y.toFixed(0)} of ${innerWidth} x ${innerHeight}`;
  if (host.touch === false || control?.readyState !== 'open' || !video.videoWidth) return;
  const { scaleX, scaleY, left, top } = picture();
  control.send(JSON.stringify(fingers.map(([finger, kind, point]) => [
    finger,
    kind,
    (point.x - left) / (video.videoWidth * scaleX),
    Math.min((point.y - top) / scaleY, video.videoHeight - 1) / video.videoHeight
  ])));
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
  const { scaleX, scaleY, left, top } = picture();
  const x = left + (cursor.x - shape.x) * scaleX;
  const y = top + (cursor.y - shape.y) * scaleY;
  pointer.style.transform = `translate(${x}px, ${y}px) scale(${scaleX}, ${scaleY})`;
}

function showSwitches() {
  $('toggle-sound').textContent = host.soundOnViewer ? 'Sound: this screen' : 'Sound: laptop';
  $('toggle-touch').textContent = host.touch === false ? 'Touch: off' : 'Touch: on';
}

/** The label keeps showing what the laptop last reported if this fails. */
async function change(path, body, values) {
  try {
    await post(path, body);
    Object.assign(host, values);
    showSwitches();
  } catch (error) {
    console.warn(error.message);
  }
}

/** Keeps the iPad from locking. It is asked for again whenever iPadOS lets it go. */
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
    connect(true);
    return;
  }
  play(video);
  play(sound);
  const returned = performance.now();
  const connection = peer;
  setTimeout(() => {
    if (connection === peer && document.visibilityState === 'visible' && lastHeard < returned) connect(true);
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

/** The laptop reports every second, so silence means it has gone, long before WebRTC notices. */
function checkConnection() {
  keepAwake();
  if (document.visibilityState !== 'visible' || peer?.connectionState !== 'connected') return;
  if (performance.now() - lastHeard > LOST_AFTER_MS) retry('Connection lost. Reconnecting…');
}

/** Runs each time the laptop reports, and tells it how the network did. */
async function measure(channel) {
  const connection = peer;
  const { at } = host;
  let inbound = null;
  let roundTrip = 0;
  for (const report of (await connection.getStats()).values()) {
    if (report.type === 'inbound-rtp' && report.kind === 'video') inbound = report;
    if (report.type === 'candidate-pair' && report.nominated && report.currentRoundTripTime !== undefined) {
      roundTrip = report.currentRoundTripTime * 1000;
    }
  }
  if (!inbound || connection !== peer) return;

  if (previous) {
    const seconds = (inbound.timestamp - previous.timestamp) / 1000;
    const delta = (name) => (inbound[name] || 0) - (previous[name] || 0);
    const average = (total, count) => (delta(count) > 0 ? delta(total) / delta(count) * 1000 : 0);
    const buffer = average('jitterBufferDelay', 'jitterBufferEmittedCount');
    const decode = average('totalDecodeTime', 'framesDecoded');
    const latency = (host.encodeMs || 0) + roundTrip / 2 + buffer + decode;
    const fps = delta('framesDecoded') / seconds;

    if (channel.readyState === 'open') {
      channel.send(JSON.stringify({
        at, lost: delta('packetsLost'), received: delta('packetsReceived'),
        fps, latency, dropped: delta('framesDropped'),
        edgeDowns: edge.down, edgeUps: edge.up, edgeCancels: edge.cancel, edgeLowest: edge.lowest,
        pageWidth: innerWidth, pageHeight: innerHeight, fullScreen: Number(isFull())
      }));
      Object.assign(edge, NO_EDGE);
    }

    if (!$('stats').hidden) $('stats').textContent = [
      `${video.videoWidth} x ${video.videoHeight}`,
      `${fps.toFixed(0)} FPS`,
      `${(delta('bytesReceived') * 8 / seconds / 1e6).toFixed(1)} of ${host.maxMbps} Mbps`,
      `~${latency.toFixed(0)} ms latency`,
      `  encode ${(host.encodeMs || 0).toFixed(0)}  network ${(roundTrip / 2).toFixed(0)}  buffer ${buffer.toFixed(0)}  decode ${decode.toFixed(0)}`,
      `${delta('packetsLost')} lost, ${delta('framesDropped')} dropped`,
      host.encoder || '',
      lastTouch,
      wakeLock && !wakeLock.released ? 'Screen stays awake' : 'Screen may lock: touch it once'
    ].join('\n');
  }
  previous = inbound;
}

function begin() {
  active = true;
  show('Connecting…');
  keepAwake();
  connect(true);
}

/** The scanned code works once. It is swapped for a key that stays with this iPad. */
async function openPage() {
  const hash = location.hash.slice(1);
  key = localStorage.getItem('key') || '';
  if (hash.startsWith(PAIR_PREFIX)) {
    show('Pairing…');
    try {
      ({ key } = await post('/api/pair', { code: hash.slice(PAIR_PREFIX.length) }));
    } catch (error) {
      key = '';
      show(error instanceof TypeError || error.name === 'TimeoutError'
        ? 'Cannot reach the laptop. Reload this page to try again.' : error.message);
      return;
    }
  } else if (hash) key = hash;

  if (!key) {
    show('Scan the code DuoView shows on your laptop.');
    return;
  }
  // A Home Screen icon cannot read what Safari stored, so the key stays in the address too.
  localStorage.setItem('key', key);
  history.replaceState(null, '', `#${key}`);
  begin();
}

const isFull = () => Boolean(document.fullscreenElement || document.webkitFullscreenElement);

function enterFull() {
  const root = document.documentElement;
  (root.requestFullscreen || root.webkitRequestFullscreen)?.call(root)?.catch?.(() => {});
}

$('start').addEventListener('click', () => {
  if (peer?.connectionState === 'connected' && video.srcObject) {
    $('panel').hidden = true;
    $('dock').hidden = false;
    play(video);
    play(sound);
    keepAwake();
  } else begin();
});

$('full').addEventListener('click', () => {
  setMenu(false);
  wantFull = !isFull();
  localStorage.setItem('full', wantFull ? 'on' : 'off');
  if (wantFull) enterFull();
  else (document.exitFullscreen || document.webkitExitFullscreen).call(document);
});

$('toggle-sound').addEventListener('click', () => {
  play(sound);
  const onViewer = !host.soundOnViewer;
  change('/api/sound', { onViewer }, { soundOnViewer: onViewer });
});

$('toggle-touch').addEventListener('click', () => {
  const enabled = host.touch === false;
  change('/api/touch', { enabled }, { touch: enabled });
});

$('open-guide').addEventListener('click', () => {
  setMenu(false);
  $('guide').hidden = false;
});
$('close-guide').addEventListener('click', () => { $('guide').hidden = true; });

$('toggle-stats').addEventListener('click', () => {
  $('stats').hidden = !$('stats').hidden;
});

// The touch that closes the menu must not also click on the laptop.
video.addEventListener('pointerdown', (event) => {
  if ($('tools').hidden) return;
  setMenu(false);
  event.stopImmediatePropagation();
});
watchTouches(video, sendTouches);
watchMenuButton();
document.addEventListener('pointerup', () => {
  if (!active) return;
  if (sound.paused) play(sound);
  keepAwake();
  // Safari closes full screen on a swipe down, and pages cannot stop it. The next touch restores it.
  if (wantFull && !isFull()) enterFull();
});
window.addEventListener('resize', fitPicture);
video.addEventListener('resize', fitPicture);
document.addEventListener('visibilitychange', resume);
window.addEventListener('pageshow', (event) => { if (event.persisted) resume(); });
window.addEventListener('online', resume);
window.addEventListener('hashchange', () => location.reload());
setInterval(checkConnection, 1000);

$('open-guide').hidden = Boolean(onHomeScreen);
$('full').hidden = !(document.fullscreenEnabled || document.webkitFullscreenEnabled);
openPage();
