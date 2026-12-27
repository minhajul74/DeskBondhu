'use strict';
// The WebRTC half of a session. The app calls these functions and makes every permission decision.

const connection = new RTCPeerConnection({
  iceServers: [{ urls: 'stun:stun.cloudflare.com:3478' }],
  bundlePolicy: 'max-bundle',
});
let sharedScreen = null;
let channel = null;
let relayExpected = false;

// Adds relay servers. Call before creating an offer or an answer.
function useServers(iceServers) {
  relayExpected = JSON.stringify(iceServers).includes('"turn');
  connection.setConfiguration({ iceServers, bundlePolicy: 'max-bundle' });
}

// The kinds of network route each PC offered, without any address: host, srflx (direct) or relay.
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
  // Both ways of hearing that the other side stopped, without waiting for a network timeout.
  channel.onclose = () => report('closed');
  channel.onmessage = event => {
    if (event.data === 'bye') {
      report('closed');
    } else if (sharedScreen && typeof event.data === 'string') {
      // Only the sharing side listens to input. The app checks every message before using it.
      chrome.webview.postMessage({ type: 'input', value: event.data });
    } else if (event.data === 'blocked' || event.data === 'unblocked') {
      chrome.webview.postMessage({ type: 'notice', value: event.data });
    }
  };
}

// Waits for the network routes, so that one signed message contains everything.
function routesReady() {
  return new Promise(resolve => {
    if (connection.iceGatheringState === 'complete') return resolve();
    connection.addEventListener('icegatheringstatechange', () => {
      if (connection.iceGatheringState === 'complete') resolve();
    });
    // A relay can take longer to answer, and without it the PCs may never connect.
    const ready = () => !relayExpected || routes(connection.localDescription).includes('relay');
    setTimeout(() => {
      if (ready()) return resolve();
      const check = setInterval(() => ready() && resolve(), 200);
      setTimeout(() => { clearInterval(check); resolve(); }, 5000);
    }, 3000);
  });
}

// The PC that wants to see the other screen.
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

// The PC that shares its screen. The app calls this only after checking the approval.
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
  // Text matters more than smooth motion on a desktop.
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

// Sends this PC's mouse and keyboard while the pointer or focus is on the shared picture.
function sendInput(video) {
  const send = message => {
    if (channel.readyState === 'open') channel.send(JSON.stringify(message));
  };

  // The picture keeps its shape, so there can be empty bars around it.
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

  // wheelDelta counts the wheel itself, 120 for each step, as Windows does. deltaY would include this PC's
  // own scroll speed, and the other PC would then apply its speed on top.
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

  // The app catches keys such as Windows and PrtSc, which never reach a page, and sends text to paste.
  chrome.webview.addEventListener('message', event => {
    const { text, code, down } = event.data;
    if (text) send({ t: 'text', v: text }); else key(code, down);
  });

  // Without this, Alt+Tab here would leave Alt pressed on the other PC.
  window.addEventListener('blur', () => {
    keys.forEach(code => send({ t: 'key', c: code, d: false }));
    keys.clear();
  });
}

// Tells the viewer that Windows is showing a prompt that cannot be shared.
function tell(notice) {
  if (channel?.readyState === 'open') channel.send(notice);
}

async function stop() {
  // The capture ends first. Then the other side gets a moment to hear the goodbye.
  sharedScreen?.getTracks().forEach(track => track.stop());
  if (channel?.readyState === 'open') {
    channel.send('bye');
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  connection.close();
}
