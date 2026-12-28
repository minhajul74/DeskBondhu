'use strict';
// The WebRTC part of a session. The C# app calls these functions and decides what is allowed.

const connection = new RTCPeerConnection({
  iceServers: [{ urls: 'stun:stun.cloudflare.com:3478' }],
  bundlePolicy: 'max-bundle',
});
let sharedScreen = null;
let channel = null;
let relayExpected = false;

function useServers(iceServers) {
  relayExpected = JSON.stringify(iceServers).includes('"turn');
  connection.setConfiguration({ iceServers, bundlePolicy: 'max-bundle' });
}

// Returns the kinds of route in a description, such as "host+srflx" or "relay", without addresses.
function routes(description) {
  const kinds = [...(description?.sdp ?? '').matchAll(/^a=candidate:.* typ (\w+)/gm)].map(match => match[1]);
  return [...new Set(kinds)].sort().join('+') || 'none';
}

const report = state => {
  const value = `this PC ${routes(connection.localDescription)}, other PC ${routes(connection.remoteDescription)}`;
  chrome.webview.postMessage({ type: 'routes', value });
  chrome.webview.postMessage({ type: 'state', value: state });
};
connection.onconnectionstatechange = () => report(connection.connectionState);

function useChannel(newChannel) {
  channel = newChannel;
  // "bye" or a closed channel both mean that the other side stopped.
  channel.onclose = () => report('closed');
  channel.onmessage = event => {
    if (event.data === 'bye') {
      report('closed');
    } else if (sharedScreen && typeof event.data === 'string') {
      // Only the sharing PC accepts input, and the app checks every message.
      chrome.webview.postMessage({ type: 'input', value: event.data });
    } else if (event.data === 'blocked' || event.data === 'unblocked') {
      chrome.webview.postMessage({ type: 'notice', value: event.data });
    }
  };
}

// Waits for the network routes, because the offer and answer are each sent only once.
function routesReady() {
  return new Promise(resolve => {
    if (connection.iceGatheringState === 'complete') return resolve();
    connection.addEventListener('icegatheringstatechange', () => {
      if (connection.iceGatheringState === 'complete') resolve();
    });
    // Normally 3 seconds is enough. A relay can need up to 5 more.
    const ready = () => !relayExpected || routes(connection.localDescription).includes('relay');
    setTimeout(() => {
      if (ready()) return resolve();
      const check = setInterval(() => ready() && resolve(), 200);
      setTimeout(() => { clearInterval(check); resolve(); }, 5000);
    }, 3000);
  });
}

// Called on the viewing PC.
async function createOffer() {
  connection.addTransceiver('video', { direction: 'recvonly' });
  connection.ontrack = event => {
    document.getElementById('screen').srcObject = new MediaStream([event.track]);
  };
  useChannel(connection.createDataChannel('input'));
  sendInput(document.getElementById('screen'));
  await connection.setLocalDescription(await connection.createOffer());
  await routesReady();
  return connection.localDescription.sdp;
}

async function acceptAnswer(sdp) {
  await connection.setRemoteDescription({ type: 'answer', sdp });
}

// Called on the sharing PC, after the app has checked the approval.
async function shareScreen(offerSdp) {
  connection.ondatachannel = event => useChannel(event.channel);
  await connection.setRemoteDescription({ type: 'offer', sdp: offerSdp });
  sharedScreen = await navigator.mediaDevices.getDisplayMedia({
    video: { frameRate: { ideal: 30, max: 30 }, cursor: 'always' },
    audio: false,
  });
  const [track] = sharedScreen.getVideoTracks();
  if (track.getSettings().displaySurface !== 'monitor') {
    stop();
    throw new Error('Choose a whole screen, not a window.');
  }
  track.onended = () => report('closed');
  track.contentHint = 'detail';
  const sender = connection.addTrack(track, sharedScreen);
  chrome.webview.postMessage({ type: 'screen', value: track.label });
  await connection.setLocalDescription(await connection.createAnswer());
  const settings = sender.getParameters();
  settings.degradationPreference = 'maintain-resolution';
  settings.encodings.forEach(encoding => { encoding.maxBitrate = 8_000_000; });
  await sender.setParameters(settings);
  await routesReady();
  return connection.localDescription.sdp;
}

function sendInput(video) {
  const send = message => {
    if (channel.readyState === 'open') channel.send(JSON.stringify(message));
  };

  // The picture keeps its proportions, so there can be empty bars around it.
  const position = event => {
    const box = video.getBoundingClientRect();
    const scale = Math.min(box.width / video.videoWidth, box.height / video.videoHeight);
    const width = video.videoWidth * scale;
    const height = video.videoHeight * scale;
    const x = (event.clientX - box.left - (box.width - width) / 2) / width;
    const y = (event.clientY - box.top - (box.height - height) / 2) / height;
    return { x, y, inside: x >= 0 && x <= 1 && y >= 0 && y <= 1 };
  };
  const limit = value => Math.min(1, Math.max(0, value));
  const ready = () => video.videoWidth > 0;

  let nextMove = null;
  const flushMove = () => {
    if (nextMove) send({ t: 'move', ...nextMove });
    nextMove = null;
  };
  video.addEventListener('pointermove', event => {
    if (!ready()) return;
    const { x, y, inside } = position(event);
    if (!inside && event.buttons === 0) return;
    if (!nextMove) requestAnimationFrame(flushMove);
    nextMove = { x: limit(x), y: limit(y) };
  });

  const held = new Set();
  const button = (event, down) => {
    event.preventDefault();
    if (!ready() || event.button > 2) return;
    const { x, y, inside } = position(event);
    if (down ? !inside : !held.has(event.button)) return;
    if (down) held.add(event.button); else held.delete(event.button);
    flushMove();
    send({ t: 'button', b: event.button, d: down, x: limit(x), y: limit(y) });
  };
  video.addEventListener('mousedown', event => button(event, true));
  window.addEventListener('mouseup', event => button(event, false));
  video.addEventListener('pointerdown', event => {
    if (event.isTrusted) video.setPointerCapture(event.pointerId);
  });
  window.addEventListener('contextmenu', event => event.preventDefault());

  // wheelDelta is 120 for each wheel step, as in Windows. deltaY already includes this PC's scroll speed,
  // so the other PC would apply its own speed on top.
  video.addEventListener('wheel', event => {
    event.preventDefault();
    send({ t: 'wheel', x: Math.round(-event.wheelDeltaX), y: Math.round(event.wheelDeltaY) });
  }, { passive: false });

  const keys = new Set();
  const key = (code, down) => {
    if (down) keys.add(code); else keys.delete(code);
    send({ t: 'key', c: code, d: down });
  };
  window.addEventListener('keydown', event => { event.preventDefault(); key(event.code, true); });
  window.addEventListener('keyup', event => { event.preventDefault(); key(event.code, false); });

  // Keys from KeyboardCapture and text to paste.
  chrome.webview.addEventListener('message', event => {
    const { text, code, down } = event.data;
    if (text) send({ t: 'text', v: text }); else key(code, down);
  });

  // Alt+Tab would otherwise leave Alt pressed on the other PC.
  window.addEventListener('blur', () => {
    keys.forEach(code => send({ t: 'key', c: code, d: false }));
    keys.clear();
  });
}

function tell(notice) {
  if (channel?.readyState === 'open') channel.send(notice);
}

async function stop() {
  // Stop capturing first, then give "bye" time to arrive.
  sharedScreen?.getTracks().forEach(track => track.stop());
  if (channel?.readyState === 'open') {
    channel.send('bye');
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  connection.close();
}
