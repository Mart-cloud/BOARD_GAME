import fs from 'node:fs';

const debuggerUrl = process.argv[2] ?? 'http://127.0.0.1:9222';
const outputPath = process.argv[3] ?? 'deploy/output/pwa-room-check.png';
const viewportWidth = Number(process.argv[4] ?? 1280);
const viewportHeight = Number(process.argv[5] ?? 720);
const [target] = await fetch(`${debuggerUrl}/json`).then(response => response.json());
if (!target?.webSocketDebuggerUrl) throw new Error('No browser debugging target is available.');

const socket = new WebSocket(target.webSocketDebuggerUrl);
const pending = new Map();
let nextId = 1;

await new Promise((resolve, reject) => {
  socket.addEventListener('open', resolve, { once: true });
  socket.addEventListener('error', reject, { once: true });
});

socket.addEventListener('message', event => {
  const message = JSON.parse(event.data);
  if (!message.id || !pending.has(message.id)) return;
  const { resolve, reject } = pending.get(message.id);
  pending.delete(message.id);
  if (message.error) reject(new Error(message.error.message));
  else resolve(message.result);
});

function command(method, params = {}) {
  const id = nextId++;
  socket.send(JSON.stringify({ id, method, params }));
  return new Promise((resolve, reject) => pending.set(id, { resolve, reject }));
}

async function evaluate(expression) {
  const result = await command('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.text);
  return result.result.value;
}

await command('Page.enable');
await command('Runtime.enable');
await command('Emulation.setDeviceMetricsOverride', {
  width: viewportWidth,
  height: viewportHeight,
  deviceScaleFactor: 1,
  mobile: false
});
await command('Page.navigate', { url: 'http://127.0.0.1:5080/uno' });
await new Promise(resolve => setTimeout(resolve, 1200));
await evaluate(`(async () => {
  const identity = await fetch('/api/guest', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name: '布局检查' })
  }).then(response => response.json());
  localStorage.setItem('boardGameToken', identity.token);
  localStorage.setItem('boardGameName', identity.name);
  location.reload();
})()`);
await new Promise(resolve => setTimeout(resolve, 1800));
await evaluate(`document.querySelector('#createRoomButton').click()`);

for (let attempt = 0; attempt < 30; attempt += 1) {
  const ready = await evaluate(`!document.querySelector('#roomView').hidden && document.querySelectorAll('#seatList .seat').length === 4`);
  if (ready) break;
  if (attempt === 29) throw new Error('Waiting-room seat ring did not render.');
  await new Promise(resolve => setTimeout(resolve, 200));
}

const layout = await evaluate(`(() => {
  const viewport = { left: 0, top: 0, right: innerWidth, bottom: innerHeight };
  const seats = [...document.querySelectorAll('#seatList .seat')].map(element => {
    const rect = element.getBoundingClientRect();
    return { className: element.className, left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom };
  });
  const inside = seats.every(rect => rect.left >= viewport.left && rect.top >= viewport.top && rect.right <= viewport.right && rect.bottom <= viewport.bottom);
  const overlap = seats.some((first, index) => seats.slice(index + 1).some(second =>
    first.left < second.right && first.right > second.left && first.top < second.bottom && first.bottom > second.top));
  return { inside, overlap, seats };
})()`);
if (!layout.inside || layout.overlap) throw new Error(`Invalid seat layout: ${JSON.stringify(layout)}`);

const screenshot = await command('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
fs.writeFileSync(outputPath, Buffer.from(screenshot.data, 'base64'));

function sendSocket(socket, type, payload = {}) {
  socket.send(JSON.stringify({ type, requestId: crypto.randomUUID(), payload }));
}

async function connectGuest(name) {
  const identity = await fetch('http://127.0.0.1:5080/api/guest', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name })
  }).then(response => response.json());
  const guestSocket = new WebSocket(`ws://127.0.0.1:5080/games/uno/ws?token=${encodeURIComponent(identity.token)}`);
  await new Promise((resolve, reject) => {
    guestSocket.addEventListener('open', resolve, { once: true });
    guestSocket.addEventListener('error', reject, { once: true });
  });
  return guestSocket;
}

const roomCode = await evaluate(`appState.room.code`);
const guests = await Promise.all(['左侧玩家', '顶部玩家', '右侧玩家'].map(connectGuest));
guests.forEach(guest => sendSocket(guest, 'room.join', { code: roomCode }));
for (let attempt = 0; attempt < 40; attempt += 1) {
  if (await evaluate(`appState.room?.players.length === 4`)) break;
  if (attempt === 39) throw new Error('Four-player room did not synchronize.');
  await new Promise(resolve => setTimeout(resolve, 150));
}
guests.forEach(guest => sendSocket(guest, 'room.ready', { ready: true }));
await evaluate(`send('room.ready', { ready: true })`);
for (let attempt = 0; attempt < 40; attempt += 1) {
  if (await evaluate(`appState.room?.players.every(player => player.ready)`)) break;
  if (attempt === 39) throw new Error('Four-player ready state did not synchronize.');
  await new Promise(resolve => setTimeout(resolve, 150));
}
await evaluate(`send('room.start')`);
for (let attempt = 0; attempt < 40; attempt += 1) {
  if (await evaluate(`!document.querySelector('#gameView').hidden && document.querySelectorAll('#opponents .opponent').length === 4`)) break;
  if (attempt === 39) throw new Error('Four-player game table did not render.');
  await new Promise(resolve => setTimeout(resolve, 150));
}

const gameLayout = await evaluate(`(() => {
  const viewport = { left: 0, top: 0, right: innerWidth, bottom: innerHeight };
  const players = [...document.querySelectorAll('#opponents .opponent')].map(element => {
    const rect = element.getBoundingClientRect();
    return { className: element.className, left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom };
  });
  const inside = players.every(rect => rect.left >= viewport.left && rect.top >= viewport.top && rect.right <= viewport.right && rect.bottom <= viewport.bottom);
  const overlap = players.some((first, index) => players.slice(index + 1).some(second =>
    first.left < second.right && first.right > second.left && first.top < second.bottom && first.bottom > second.top));
  const piles = document.querySelector('.center-piles').getBoundingClientRect();
  const overlapsPiles = players.some(player =>
    player.left < piles.right && player.right > piles.left && player.top < piles.bottom && player.bottom > piles.top);
  return { inside, overlap, overlapsPiles, players };
})()`);
if (!gameLayout.inside || gameLayout.overlap || gameLayout.overlapsPiles) throw new Error(`Invalid player ring: ${JSON.stringify(gameLayout)}`);
const gameScreenshot = await command('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
const gameOutputPath = outputPath.replace(/\.png$/i, '-game.png');
fs.writeFileSync(gameOutputPath, Buffer.from(gameScreenshot.data, 'base64'));
guests.forEach(guest => guest.close());
socket.close();
console.log(JSON.stringify({ room: layout, game: gameLayout }));
