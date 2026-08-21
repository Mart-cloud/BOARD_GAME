import { spawn } from 'node:child_process';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';

const baseUrl = (process.argv[2] || 'http://127.0.0.1:5080').replace(/\/$/, '');
const artifacts = path.resolve('artifacts', 'visual-check-jiji-kill');
const profile = path.join(artifacts, `chrome-profile-${process.pid}`);
const chromePath = process.env.CHROME_PATH ||
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe';
const port = 9300 + Math.floor(Math.random() * 400);
await mkdir(profile, { recursive: true });

const chrome = spawn(chromePath, [
  '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
  `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, 'about:blank'
], { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });

const delay = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));

async function poll(action, description, timeoutMilliseconds = 12000) {
  const deadline = Date.now() + timeoutMilliseconds;
  let lastError;
  while (Date.now() < deadline) {
    try {
      const value = await action();
      if (value) return value;
    } catch (error) {
      lastError = error;
    }
    await delay(80);
  }
  throw new Error(`Timed out waiting for ${description}${lastError ? `: ${lastError.message}` : ''}`);
}

class CdpClient {
  constructor(url) {
    this.url = url;
    this.socket = null;
    this.sequence = 0;
    this.pending = new Map();
  }

  async connect() {
    this.socket = new WebSocket(this.url);
    await new Promise((resolve, reject) => {
      this.socket.addEventListener('open', resolve, { once: true });
      this.socket.addEventListener('error', reject, { once: true });
    });
    this.socket.addEventListener('message', event => {
      const message = JSON.parse(event.data);
      if (!message.id || !this.pending.has(message.id)) return;
      const { resolve, reject, timer } = this.pending.get(message.id);
      this.pending.delete(message.id);
      clearTimeout(timer);
      if (message.error) reject(new Error(message.error.message));
      else resolve(message.result);
    });
    const rejectPending = reason => {
      for (const { reject, timer } of this.pending.values()) {
        clearTimeout(timer);
        reject(reason);
      }
      this.pending.clear();
    };
    this.socket.addEventListener('close', () => rejectPending(new Error('Chrome DevTools connection closed')));
    this.socket.addEventListener('error', () => rejectPending(new Error('Chrome DevTools connection failed')));
  }

  call(method, params = {}) {
    const id = ++this.sequence;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`Chrome DevTools did not answer ${method}`));
      }, 10000);
      this.pending.set(id, { resolve, reject, timer });
      this.socket.send(JSON.stringify({ id, method, params }));
    });
  }

  async evaluate(expression) {
    const response = await this.call('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    if (response.exceptionDetails) throw new Error(response.exceptionDetails.text || 'Browser evaluation failed');
    return response.result.value;
  }

  async waitFor(expression, description) {
    return poll(() => this.evaluate(expression), description);
  }

  async screenshot(name) {
    const result = await this.call('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
    await writeFile(path.join(artifacts, name), Buffer.from(result.data, 'base64'));
  }

  close() {
    this.socket?.close();
  }
}

class GameSocket {
  constructor(token) {
    this.socket = new WebSocket(`${baseUrl.replace('http://', 'ws://').replace('https://', 'wss://')}/games/jiji-kill/ws?token=${encodeURIComponent(token)}`);
    this.messages = [];
    this.socket.addEventListener('message', event => this.messages.push(JSON.parse(event.data)));
  }

  async ready() {
    await new Promise((resolve, reject) => {
      this.socket.addEventListener('open', resolve, { once: true });
      this.socket.addEventListener('error', reject, { once: true });
    });
    await this.wait(message => message.type === 'hello');
  }

  send(type, payload = {}) {
    this.socket.send(JSON.stringify({ type, ...payload }));
  }

  wait(predicate, description = 'WebSocket message') {
    return poll(() => {
      const index = this.messages.findIndex(message => {
        if (message.type === 'error') throw new Error(message.message);
        return predicate(message);
      });
      return index < 0 ? null : this.messages.splice(index, 1)[0];
    }, description);
  }

  close() {
    this.socket.close();
  }
}

async function createGuest(name, avatarId) {
  const response = await fetch(`${baseUrl}/api/guest`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name, avatarId })
  });
  if (!response.ok) throw new Error(`Guest creation failed with ${response.status}`);
  return response.json();
}

let cdp;
const guests = [];
try {
  const version = await poll(async () => {
    const response = await fetch(`http://127.0.0.1:${port}/json/version`);
    return response.ok ? response.json() : null;
  }, 'Chrome DevTools');
  const targetResponse = await fetch(`http://127.0.0.1:${port}/json/new?about:blank`, { method: 'PUT' });
  const target = await targetResponse.json();
  cdp = new CdpClient(target.webSocketDebuggerUrl || version.webSocketDebuggerUrl);
  await cdp.connect();
  await cdp.call('Page.enable');
  await cdp.call('Runtime.enable');
  await cdp.call('Page.addScriptToEvaluateOnNewDocument', {
    source: `try {
      localStorage.setItem('boardGameName', '浏览器房主');
      localStorage.setItem('boardGameAvatar', 'capybara');
    } catch {}`
  });
  await cdp.call('Emulation.setDeviceMetricsOverride', { width: 1440, height: 1000, deviceScaleFactor: 1, mobile: false });
  await cdp.call('Page.navigate', { url: `${baseUrl}/` });
  await cdp.waitFor(`document.querySelector('.game-card-jiji') && document.readyState === 'complete'`, 'lobby game card');
  if (!await cdp.evaluate(`document.querySelector('.game-card-jiji a').getAttribute('href') === '/jiji-kill'`))
    throw new Error('Lobby did not link to JiJi Kill.');
  await cdp.screenshot('01-lobby-desktop.png');

  await cdp.call('Page.navigate', { url: `${baseUrl}/jiji-kill` });
  await cdp.waitFor(`!document.querySelector('#landingScreen').hidden && document.querySelector('#connectionBadge').classList.contains('is-online')`, 'JiJi Kill landing screen');
  if (!await cdp.evaluate(`document.documentElement.scrollWidth <= window.innerWidth + 1`))
    throw new Error('Desktop landing screen overflows horizontally.');
  await cdp.screenshot('02-landing-desktop.png');
  await cdp.evaluate(`document.querySelector('#maxPlayersSelect').value = '4'; document.querySelector('#createRoomButton').click(); true`);
  await cdp.waitFor(`!document.querySelector('#roomScreen').hidden && document.querySelector('#copyRoomCode').textContent.length === 6`, 'host room screen');
  const roomCode = await cdp.evaluate(`document.querySelector('#copyRoomCode').textContent`);
  await cdp.screenshot('03-room-desktop.png');

  const avatars = ['shark', 'rabbit', 'penguin'];
  for (let index = 0; index < 3; index += 1) {
    const identity = await createGuest(`浏览器玩家${index + 2}`, avatars[index]);
    const guest = new GameSocket(identity.token);
    guests.push(guest);
    await guest.ready();
    guest.send('join_room', { roomCode });
    await guest.wait(message => message.type === 'state' && message.state.room.players.length === index + 2, 'joined room state');
    guest.send('set_ready', { ready: true });
  }
  await cdp.waitFor(`document.querySelectorAll('#roomPlayerGrid .room-player:not(.is-empty)').length === 4`, 'four browser players');
  await cdp.evaluate(`document.querySelector('#readyButton').click(); true`);
  await cdp.waitFor(`!document.querySelector('#startButton').disabled`, 'all players ready');
  await cdp.evaluate(`document.querySelector('#startButton').click(); true`);

  const guestSelections = [];
  for (const guest of guests) {
    guestSelections.push(await guest.wait(message => message.type === 'state' && message.state.game?.phase === 'characterSelection', 'guest character options'));
  }
  await cdp.waitFor(`document.querySelector('#characterDialog').open && document.querySelectorAll('#characterOptions button').length >= 2`, 'host character options');
  await cdp.evaluate(`document.querySelector('#characterOptions button').click(); true`);
  for (let index = 0; index < guests.length; index += 1) {
    const game = guestSelections[index].state.game;
    const characterId = game.myCharacterOptions[0].id;
    guests[index].send('select_character', { characterId });
    await guests[index].wait(message => message.type === 'state' && message.state.game?.players.some(player =>
      player.playerId === message.state.room.myPlayerId && player.character), 'selected guest character');
  }
  await cdp.waitFor(`!document.querySelector('#gameScreen').hidden && document.querySelectorAll('#playerRing .table-player').length === 4 && document.querySelector('#phaseLabel').textContent === '出牌阶段' && Number(document.querySelector('#countdownLabel').textContent) > 80`, 'four-player game table with fresh turn deadline');
  if (!await cdp.evaluate(`document.documentElement.scrollWidth <= window.innerWidth + 1`))
    throw new Error('Desktop game table overflows horizontally.');
  await cdp.screenshot('04-game-desktop.png');

  await cdp.call('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: true });
  await delay(400);
  if (!await cdp.evaluate(`document.documentElement.scrollWidth <= window.innerWidth + 1`))
    throw new Error('Mobile game table overflows horizontally.');
  await cdp.screenshot('05-game-mobile.png');
  console.log(`PASS  JiJi Kill Chrome visual flow (${roomCode})`);
  console.log(`Artifacts: ${artifacts}`);
} finally {
  for (const guest of guests) guest.close();
  try {
    await cdp?.call('Browser.close');
  } catch {}
  cdp?.close();
  chrome.kill();
}
