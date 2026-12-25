'use strict';

const $ = (id) => document.getElementById(id);
const video = $('screen');
const key = location.hash.slice(1);

const RETRY_MS = 1500;
const LOST_AFTER_MS = 4000;
const TOOLS_VISIBLE_MS = 4000;
const RESUME_CHECK_MS = 1500;

let peer = null;
let active = false;
let retryTimer = 0;
let lostTimer = 0;
let toolsTimer = 0;
let wakeLock = null;
let host = {};
let previous = null;
let lastHeard = 0;

function show(message, canStart = false) {
  $('message').textContent = message;
  $('start').hidden = !canStart;
  $('panel').hidden = false;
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
  previous = null;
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
    video.srcObject = streams[0] || new MediaStream([track]);
    video.play().catch(() => {});
  };

  connection.ondatachannel = ({ channel }) => {
    channel.onmessage = ({ data }) => {
      lastHeard = performance.now();
      const message = JSON.parse(data);
      if (message.type === 'stats') host = message;
    };
  };

  connection.onconnectionstatechange = () => {
    if (connection !== peer) return;
    clearTimeout(lostTimer);
    if (connection.connectionState === 'connected') {
      $('panel').hidden = true;
      showTools();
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
    await connection.setLocalDescription(await connection.createAnswer());
    await gathered(connection);
    if (connection !== peer) return;
    await post(`/api/session/${session.id}/answer`, { sdp: connection.localDescription.sdp });
  } catch (error) {
    if (connection !== peer) return;
    const offline = error instanceof TypeError || error.name === 'TimeoutError';
    retry(offline ? 'Cannot reach the laptop. Check that both are on the same network.' : error.message);
  }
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
  const returned = performance.now();
  const connection = peer;
  setTimeout(() => {
    if (connection === peer && document.visibilityState === 'visible' && lastHeard < returned) connect();
  }, RESUME_CHECK_MS);
}

function showTools() {
  if (!$('panel').hidden) return;
  $('tools').hidden = false;
  clearTimeout(toolsTimer);
  toolsTimer = setTimeout(() => { $('tools').hidden = true; }, TOOLS_VISIBLE_MS);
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
  keepAwake();
  connect();
});

$('full').addEventListener('click', () => {
  const root = document.documentElement;
  const current = document.fullscreenElement || document.webkitFullscreenElement;
  if (current) (document.exitFullscreen || document.webkitExitFullscreen).call(document);
  else (root.requestFullscreen || root.webkitRequestFullscreen)?.call(root);
});

$('toggle-stats').addEventListener('click', () => {
  $('stats').hidden = !$('stats').hidden;
  previous = null;
});

document.addEventListener('pointerdown', showTools);
document.addEventListener('visibilitychange', resume);
window.addEventListener('pageshow', (event) => { if (event.persisted) resume(); });
setInterval(measure, 1000);

if (!key) show('Scan the code shown by DuoView on your laptop to open this page.');
