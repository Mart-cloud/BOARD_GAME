'use strict';

const $ = selector => document.querySelector(selector);
const $$ = selector => [...document.querySelectorAll(selector)];
const testAdapter = globalThis.boardGameTestAdapter || null;
const WEB_CLIENT_VERSION = '20260807.2';

const AVATARS = [
  ['snake', '蛇'], ['crab', '螃蟹'], ['horse', '马'], ['donkey', '驴'],
  ['camel', '骆驼'], ['crocodile', '鳄鱼'], ['shark', '鲨鱼'], ['cat', '猫'],
  ['dog', '狗'], ['butterfly', '蝴蝶'], ['sheep', '羊'], ['cow', '牛'],
  ['elephant', '大象'], ['tiger', '老虎'], ['zebra', '斑马'], ['gorilla', '猩猩'],
  ['capybara', '卡皮巴拉（水豚）'], ['penguin', '企鹅'], ['rabbit', '兔子'], ['cockroach', '蟑螂']
];

const SOCIAL_INTERACTIONS = {
  egg: { icon: '🥚' },
  tomato: { icon: '🍅' },
  rose: { icon: '🌹' }
};
const UNO_SOUND_URL = '/assets/audio/uno.wav';
const UNO_FALLBACK_DURATION_MS = 2304;
const DRAW_SEQUENCE_GAP_MS = 90;
const SHUFFLE_EFFECT_DURATION_MS = 950;
const CARD_GAIN_EVENTS = new Set([
  'card_drawn',
  'draw_penalty_taken',
  'uno_challenge_succeeded',
  'uno_challenge_failed'
]);

const appState = {
  guest: null,
  socket: null,
  room: null,
  maxPlayers: 4,
  selectedCardId: null,
  pendingWildId: null,
  pending: new Map(),
  reconnectAttempt: 0,
  reconnectTimer: null,
  shouldReconnect: true,
  shownResultMatchId: null,
  volume: 0.7,
  audioContext: null,
  unoAudio: null,
  unoAudioUnlockPromise: null,
  unoAudioPlayToken: 0,
  unoAudioUnlocked: false,
  unoAudioActive: false,
  unoAudioLastError: null,
  cardDrag: null,
  connectionTimer: null,
  animationMatchId: null,
  observedTopCard: null,
  observedShuffleCount: 0,
  observedPendingDrawCount: 0,
  observedTurnSequence: 0,
  discardHistory: [],
  turnAnnouncementTimer: null,
  turnStartTimer: null,
  announcedTurnSequence: 0,
  socialMenuTargetPlayerId: null,
  deferShuffleAnimation: false,
  serverEpochAtSync: null,
  monotonicTimeAtSync: null
};

const views = {
  boot: $('#bootView'),
  home: $('#homeView'),
  room: $('#roomView'),
  game: $('#gameView')
};

const eventMessages = {
  match_started: '牌已发好，游戏开始。',
  player_reconnected: '有玩家重新连接。',
  player_disconnected: '有玩家暂时离线。',
  turn_timed_out: '回合超时，服务器已自动摸牌。',
  uno_declared: '玩家已声明 UNO。',
  uno_challenge_opened: '有玩家未声明 UNO，可以质疑。',
  uno_challenge_succeeded: '质疑成功，未声明 UNO 的玩家补一张牌。',
  uno_challenge_failed: '质疑失败，质疑者补一张牌。',
  direction_reversed: '出牌方向已经反转。',
  player_skipped: '下一位玩家被跳过。',
  draw_penalty_started: '罚牌累计开始。',
  draw_penalty_stacked: '罚牌数量继续累加。',
  draw_penalty_taken: '当前玩家已摸取累计罚牌。',
  draw_pile_exhausted: '牌堆和可回收弃牌都已用完，本次只摸取实际可用的牌。',
  post_penalty_play_available: '罚牌已结算，可以出一张合法牌或继续普通摸牌。',
  post_penalty_card_played: '玩家摸完罚牌后打出了一张牌。',
  post_penalty_play_declined: '玩家放弃直接出牌，进入普通摸牌。',
  post_draw_card_played: '玩家摸牌后打出了一张牌。',
  post_draw_passed: '玩家摸牌后选择了过。',
  seat_changed: '座位已经调整。',
  end_vote_started: '有玩家发起了结束本局投票。',
  end_vote_approved: '一名玩家同意结束本局。',
  end_vote_rejected: '结束本局投票未通过。',
  end_vote_expired: '结束本局投票已超时。',
  match_ended_by_vote: '所有玩家同意，本局提前结束。',
  match_ended_by_admin: '管理员已终止本局。',
  rematch_prepared: '新一局房间已经准备好。'
};

function showView(name) {
  Object.entries(views).forEach(([key, element]) => { element.hidden = key !== name; });
}

function setConnection(status, label) {
  const element = $('#connectionState');
  element.className = `connection is-${status}`;
  element.querySelector('span').textContent = label;
}

function toast(message, isError = false) {
  if (!message) return;
  const element = document.createElement('div');
  element.className = `toast${isError ? ' is-error' : ''}`;
  element.textContent = message;
  $('#toastRegion').append(element);
  window.setTimeout(() => element.remove(), 3600);
}

function fallbackCopyText(value) {
  const input = document.createElement('textarea');
  input.value = value;
  input.setAttribute('readonly', '');
  input.style.position = 'fixed';
  input.style.opacity = '0';
  document.body.append(input);
  input.select();
  const copied = document.execCommand('copy');
  input.remove();
  return copied;
}

async function copyRoomCode(code) {
  if (!code) return;
  let copied = false;
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(code);
      copied = true;
    }
  } catch {
    // HTTP deployments may not expose the Clipboard API; use the legacy copy path below.
  }
  if (!copied) copied = fallbackCopyText(code);
  toast(copied ? '房间码已复制。' : `房间码：${code}`, !copied);
}

function setGameVolume(value, persist = true) {
  appState.volume = Math.max(0, Math.min(1, Number(value)));
  if (persist) {
    localStorage.setItem('boardGameVolume', String(appState.volume));
    localStorage.setItem('boardGameVolumeUserSet', '1');
  }
  $('#volumeSlider').value = String(Math.round(appState.volume * 100));
  $('#volumeValue').textContent = `${Math.round(appState.volume * 100)}%`;
  $$('audio, video').forEach(media => { media.volume = appState.volume; });
  if (appState.unoAudio) appState.unoAudio.volume = appState.volume;
}

function synchronizeServerClock(serverTimeUtc) {
  const serverTime = new Date(serverTimeUtc).getTime();
  if (!Number.isFinite(serverTime)) return;
  appState.serverEpochAtSync = serverTime;
  appState.monotonicTimeAtSync = performance.now();
}

function serverNow() {
  if (!Number.isFinite(appState.serverEpochAtSync) || !Number.isFinite(appState.monotonicTimeAtSync)) {
    return Date.now();
  }
  return appState.serverEpochAtSync + (performance.now() - appState.monotonicTimeAtSync);
}

function getAudioContext() {
  const AudioContext = window.AudioContext || window.webkitAudioContext;
  if (!AudioContext) return null;
  appState.audioContext ||= new AudioContext();
  if (appState.audioContext.state === 'suspended') appState.audioContext.resume().catch(() => {});
  return appState.audioContext;
}

function playGameSound(eventName) {
  if (appState.volume <= 0) return;
  const profile = {
    card_played: [440, 0.07],
    card_drawn: [280, 0.08],
    end_vote_started: [520, 0.12],
    end_vote_approved: [660, 0.08],
    end_vote_rejected: [210, 0.14],
    match_finished: [780, 0.2],
    match_ended_by_vote: [360, 0.18],
    social_egg: [190, 0.12],
    social_tomato: [150, 0.14],
    social_rose: [720, 0.18]
  }[eventName];
  if (!profile) return;
  const context = getAudioContext();
  if (!context || context.state !== 'running') return;
  const oscillator = context.createOscillator();
  const gain = context.createGain();
  oscillator.type = 'sine';
  oscillator.frequency.value = profile[0];
  gain.gain.setValueAtTime(Math.max(0.0001, appState.volume * 0.055), context.currentTime);
  gain.gain.exponentialRampToValueAtTime(0.0001, context.currentTime + profile[1]);
  oscillator.connect(gain).connect(context.destination);
  oscillator.start();
  oscillator.stop(context.currentTime + profile[1]);
}

function prepareUnoAudio() {
  if (appState.unoAudio) return appState.unoAudio;
  const audio = new Audio(UNO_SOUND_URL);
  audio.preload = 'auto';
  audio.volume = appState.volume;
  audio.load();
  appState.unoAudio = audio;
  return audio;
}

function unlockUnoAudioPlayback() {
  const audio = prepareUnoAudio();
  if (appState.unoAudioUnlocked) return Promise.resolve(true);
  if (appState.unoAudioUnlockPromise) return appState.unoAudioUnlockPromise;
  audio.muted = true;
  appState.unoAudioUnlockPromise = audio.play().then(() => {
    appState.unoAudioUnlocked = true;
    if (!appState.unoAudioActive) {
      audio.pause();
      audio.currentTime = 0;
    }
    audio.muted = false;
    return true;
  }).catch(error => {
    appState.unoAudioLastError = `${error.name}: ${error.message}`;
    audio.muted = false;
    return false;
  }).finally(() => {
    appState.unoAudioUnlockPromise = null;
  });
  return appState.unoAudioUnlockPromise;
}

function removeAudioUnlockListeners() {
  document.removeEventListener('pointerdown', handleAudioUnlockGesture);
  document.removeEventListener('touchstart', handleAudioUnlockGesture);
  document.removeEventListener('click', handleAudioUnlockGesture);
  document.removeEventListener('keydown', handleAudioUnlockGesture);
}

function handleAudioUnlockGesture() {
  getAudioContext();
  unlockUnoAudioPlayback().then(unlocked => {
    if (unlocked) removeAudioUnlockListeners();
  });
}

function installAudioUnlockListeners() {
  document.addEventListener('pointerdown', handleAudioUnlockGesture, { passive: true });
  document.addEventListener('touchstart', handleAudioUnlockGesture, { passive: true });
  document.addEventListener('click', handleAudioUnlockGesture, { passive: true });
  document.addEventListener('keydown', handleAudioUnlockGesture);
}

function unoEffectTiming(room, synchronizeWithTurn) {
  const duration = Math.max(
    1,
    Number(room?.game?.unoAnnouncementMilliseconds || UNO_FALLBACK_DURATION_MS));
  const turnStartsAt = new Date(room?.game?.turnStartsUtc).getTime();
  const scheduledStart = synchronizeWithTurn && Number.isFinite(turnStartsAt)
    ? turnStartsAt - duration
    : serverNow();
  const elapsed = Math.min(duration, Math.max(0, serverNow() - scheduledStart));
  return { duration, scheduledStart, elapsed, remaining: duration - elapsed };
}

function playUnoSound(timing) {
  const token = ++appState.unoAudioPlayToken;
  if (appState.volume <= 0 || timing.remaining <= 0) return;
  const audio = prepareUnoAudio();
  audio.pause();
  audio.muted = false;
  appState.unoAudioActive = true;
  audio.onended = () => { appState.unoAudioActive = false; };

  const startPlayback = () => {
    if (token !== appState.unoAudioPlayToken) return;
    const elapsed = Math.min(timing.duration, Math.max(0, serverNow() - timing.scheduledStart));
    if (elapsed >= timing.duration) return;
    try {
      audio.currentTime = elapsed / 1000;
      audio.volume = appState.volume;
      audio.play().then(() => {
        appState.unoAudioUnlocked = true;
      }).catch(error => {
        appState.unoAudioLastError = `${error.name}: ${error.message}`;
        appState.unoAudioActive = false;
      });
    } catch {
      // Some browsers need one more metadata/canplay cycle before seeking.
    }
  };

  if (audio.readyState >= HTMLMediaElement.HAVE_METADATA) {
    startPlayback();
  } else {
    audio.addEventListener('loadedmetadata', startPlayback, { once: true });
  }
}

function avatarUrl(avatarId) {
  const safeId = AVATARS.some(([id]) => id === avatarId) ? avatarId : 'cat';
  return `/assets/avatars/${safeId}.png`;
}

function buildAvatarPicker(containerId, inputName, selectedId) {
  const container = $(`#${containerId}`);
  container.replaceChildren();
  AVATARS.forEach(([id, label]) => {
    const option = document.createElement('label');
    option.className = 'avatar-option';
    option.title = label;
    option.innerHTML = `
      <input type="radio" name="${inputName}" value="${id}"${id === selectedId ? ' checked' : ''}>
      <img src="${avatarUrl(id)}" alt="${label}">`;
    container.append(option);
  });
}

function selectedAvatar(inputName) {
  return $(`input[name="${inputName}"]:checked`)?.value || 'cat';
}

function selectAvatar(inputName, avatarId) {
  const input = $(`input[name="${inputName}"][value="${avatarId}"]`);
  if (input) input.checked = true;
}

function updateProfile() {
  const name = appState.guest?.name || '游客';
  const avatarId = appState.guest?.avatarId || 'cat';
  $('#profileName').textContent = name;
  $('#profileAvatar').src = avatarUrl(avatarId);
  $('#renameInput').value = name;
  selectAvatar('profileAvatar', avatarId);
}

async function authenticate(name, avatarId, forceNew = false) {
  if (forceNew && appState.socket) {
    appState.socket.close(1000, 'Switching identity');
    appState.socket = null;
  }
  const token = forceNew ? null : localStorage.getItem('boardGameToken');
  const response = await fetch('/api/guest', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ token, name, avatarId })
  });
  if (!response.ok) throw new Error('无法创建玩家身份。');
  appState.guest = await response.json();
  localStorage.setItem('boardGameToken', appState.guest.token);
  localStorage.setItem('boardGameName', appState.guest.name);
  localStorage.setItem('boardGameAvatar', appState.guest.avatarId);
  updateProfile();
  appState.shouldReconnect = true;
  connectSocket();
  if (!appState.room && !views.boot.hidden) showView('home');
}

function connectSocket() {
  clearTimeout(appState.reconnectTimer);
  clearTimeout(appState.connectionTimer);
  if (!appState.guest) return;
  if (appState.socket && [WebSocket.OPEN, WebSocket.CONNECTING].includes(appState.socket.readyState)) return;

  setConnection(appState.reconnectAttempt ? 'reconnecting' : 'offline', appState.reconnectAttempt ? '重连中' : '连接中');
  const protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
  const socket = new WebSocket(`${protocol}//${location.host}/ws?token=${encodeURIComponent(appState.guest.token)}`);
  appState.socket = socket;
  appState.connectionTimer = window.setTimeout(() => {
    if (appState.socket === socket && socket.readyState === WebSocket.CONNECTING) {
      socket.close();
    }
  }, 8000);

  socket.addEventListener('open', () => {
    clearTimeout(appState.connectionTimer);
    appState.reconnectAttempt = 0;
    setConnection('online', '已连接');
  });

  socket.addEventListener('message', event => handleServerMessage(JSON.parse(event.data)));
  socket.addEventListener('close', event => {
    clearTimeout(appState.connectionTimer);
    if (appState.socket !== socket) return;
    setConnection('offline', '已离线');
    if (event.code === 1008) {
      appState.shouldReconnect = false;
      toast('此页面的连接已被新的游戏页面替代。', true);
      return;
    }
    if (appState.shouldReconnect) scheduleReconnect();
  });
  socket.addEventListener('error', () => socket.close());
}

function scheduleReconnect() {
  clearTimeout(appState.reconnectTimer);
  const delay = Math.min(1000 * (2 ** appState.reconnectAttempt), 10000);
  appState.reconnectAttempt += 1;
  appState.reconnectTimer = setTimeout(connectSocket, delay);
}

function createRequestId() {
  if (typeof globalThis.crypto?.randomUUID === 'function') {
    return globalThis.crypto.randomUUID();
  }

  if (typeof globalThis.crypto?.getRandomValues === 'function') {
    const bytes = globalThis.crypto.getRandomValues(new Uint8Array(16));
    bytes[6] = (bytes[6] & 0x0f) | 0x40;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    const hex = [...bytes].map(value => value.toString(16).padStart(2, '0')).join('');
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
  }

  return `${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

function send(type, payload = {}) {
  if (testAdapter) return testAdapter.send(type, payload);
  if (!appState.socket || appState.socket.readyState !== WebSocket.OPEN) {
    toast('服务器尚未连接，请稍后重试。', true);
    return null;
  }
  const requestId = createRequestId();
  appState.pending.set(requestId, type);
  appState.socket.send(JSON.stringify({ type, requestId, payload }));
  return requestId;
}

function handleServerMessage(message) {
  synchronizeServerClock(message.serverTimeUtc);
  if (message.webClientVersion && message.webClientVersion !== WEB_CLIENT_VERSION) {
    location.reload();
    return;
  }

  if (message.type === 'connection.ready') {
    showView(appState.room ? (appState.room.status === 'waiting' ? 'room' : 'game') : 'home');
    send('state.sync');
    return;
  }

  if (message.type === 'game.socialInteraction') {
    showSocialInteraction(message.payload);
    return;
  }

  if (message.type === 'room.snapshot') {
    cancelCardDrag();
    const previousRoom = appState.room;
    const events = message.events || [];
    const cardGains = detectCardGains(previousRoom, message.payload, events);
    const drawIncludedShuffle = Boolean(previousRoom?.game && message.payload.game) &&
      previousRoom.game.matchId === message.payload.game.matchId &&
      message.payload.game.shuffleCount > previousRoom.game.shuffleCount;
    appState.room = message.payload;
    const handIds = new Set(appState.room.game?.myHand.map(card => card.id) || []);
    if (!handIds.has(appState.selectedCardId)) appState.selectedCardId = null;
    appState.deferShuffleAnimation = drawIncludedShuffle && cardGains.length > 0;
    try {
      renderRoomState();
    } finally {
      appState.deferShuffleAnimation = false;
    }
    events.forEach(eventName => {
      const eventMessage = eventName === 'uno_declared'
        ? unoDeclarationMessage(appState.room)
        : eventMessages[eventName];
      if (eventMessage) toast(eventMessage);
      playGameSound(eventName);
      if (eventName === 'direction_reversed') animateDirectionChange();
      if (eventName === 'uno_declared') animateUnoDeclaration(appState.room);
    });
    cardGains.forEach((gain, index) => {
      window.setTimeout(
        () => animateCardGainSequence(
          message.payload,
          gain,
          previousRoom?.game?.drawPileCount ?? 0,
          drawIncludedShuffle && index === 0),
        index * 120);
    });
    if (events.includes('end_vote_started') &&
        appState.room?.game?.endVote &&
        !appState.room.game.endVote.approvedPlayerIds.includes(appState.room.myPlayerId) &&
        !document.querySelector('dialog[open]')) {
      $('#gameSettingsDialog').showModal();
    }
    return;
  }

  if (message.type === 'room.closed') {
    appState.room = null;
    appState.selectedCardId = null;
    appState.pendingWildId = null;
    showView('home');
    toast(message.payload?.message || '房间已自动关闭。');
    return;
  }

  if (message.type === 'command.ack' || message.type === 'pong') {
    const command = appState.pending.get(message.requestId);
    appState.pending.delete(message.requestId);
    if (command === 'room.leave') {
      appState.room = null;
      appState.selectedCardId = null;
      showView('home');
    }
    return;
  }

  if (message.type === 'command.error') {
    const command = appState.pending.get(message.requestId);
    appState.pending.delete(message.requestId);
    if (command === 'state.sync' && message.payload?.code === 'not_in_room') {
      appState.room = null;
      showView('home');
      return;
    }
    toast(message.payload?.message || '操作失败。', true);
  }
}

function renderRoomState() {
  const room = appState.room;
  if (!room) {
    showView('home');
    return;
  }
  if (room.status === 'waiting') {
    showView('room');
    renderWaitingRoom(room);
  } else {
    showView('game');
    renderGame(room);
    scheduleHandLayout();
  }
}

function renderWaitingRoom(room) {
  $('#waitingRoomCode').textContent = room.code;
  $('#seatCount').textContent = `${room.players.length} / ${room.maxPlayers}`;
  const seatList = $('#seatList');
  seatList.replaceChildren();
  seatList.classList.toggle('is-crowded', room.maxPlayers > 6);
  seatList.dataset.count = String(room.maxPlayers);

  const me = room.players.find(player => player.playerId === room.myPlayerId);
  const mySeat = me?.seatIndex ?? 0;
  const bySeat = new Map(room.players.map(player => [player.seatIndex, player]));

  for (let index = 0; index < room.maxPlayers; index += 1) {
    const player = bySeat.get(index);
    const relative = (index - mySeat + room.maxPlayers) % room.maxPlayers;
    const seat = document.createElement('article');
    seat.className = 'seat ring-positioned';
    setRingPosition(
      seat,
      relative,
      room.maxPlayers,
      47,
      room.maxPlayers > 6 ? 43 : 42,
      room.maxPlayers > 6 ? 39 : 25,
      room.maxPlayers > 6 ? 42 : 38);
    if (!player) {
      seat.classList.add('is-empty');
      seat.innerHTML = `<span class="seat-avatar is-empty">+</span><div class="seat-copy"><strong>空座位</strong><small>${seatRelation(relative, room.maxPlayers)}</small></div>`;
    } else {
      const stateClass = !player.connected ? ' is-offline' : player.ready ? ' is-ready' : '';
      const stateText = !player.connected ? '离线' : player.ready ? '已准备' : '未准备';
      seat.innerHTML = `
        <img class="seat-avatar" src="${avatarUrl(player.avatarId)}" alt="${escapeHtml(player.name)}的头像">
        <div class="seat-copy">
          <strong>${escapeHtml(player.name)}${player.playerId === room.myPlayerId ? '（我）' : ''}</strong>
          <small>${seatRelation(relative, room.maxPlayers)} · ${player.isHost ? '房主' : `座位 ${index + 1}`}</small>
        </div>
        <span class="seat-state${stateClass}">${stateText}</span>`;
    }
    const canMove = !me?.ready && player?.ready !== true && index !== mySeat;
    seat.classList.toggle('is-movable', canMove);
    if (canMove) {
      seat.tabIndex = 0;
      seat.setAttribute('role', 'button');
      seat.title = player ? `与 ${player.name} 换座` : '移动到这个座位';
      const move = () => send('room.changeSeat', { seatIndex: index });
      seat.addEventListener('click', move);
      seat.addEventListener('keydown', event => {
        if (event.key === 'Enter' || event.key === ' ') move();
      });
    }
    seatList.append(seat);
  }
  scheduleRingLayout(seatList);

  const isHost = room.hostPlayerId === room.myPlayerId;
  const allReady = room.players.length >= 2 && room.players.every(player => player.ready);
  $('#readyButton').textContent = me?.ready ? '取消准备' : '准备';
  $('#readyButton').onclick = () => send('room.ready', { ready: !me?.ready });
  $('#startButton').hidden = !isHost;
  $('#startButton').disabled = !allReady;
  $('#roomNotice').textContent = room.players.length < 2
    ? '至少还需要一名玩家加入。'
    : allReady
      ? (isHost ? '所有人已准备，可以开始游戏。' : '所有人已准备，等待房主开始。')
      : '等待所有玩家点击准备。';
}

function setRingPosition(element, relative, count, radiusX = 47, radiusY = 44, mobileRadiusX = 31, mobileRadiusY = 40) {
  const angle = Math.PI / 2 - (Math.PI * 2 * relative / count);
  const x = 50 + Math.cos(angle) * radiusX;
  const y = 50 + Math.sin(angle) * radiusY;
  const mobileX = 50 + Math.cos(angle) * mobileRadiusX;
  const mobileY = 50 + Math.sin(angle) * mobileRadiusY;
  element.style.setProperty('--ring-x', `${x.toFixed(2)}%`);
  element.style.setProperty('--ring-y', `${y.toFixed(2)}%`);
  element.style.setProperty('--ring-mobile-x', `${mobileX.toFixed(2)}%`);
  element.style.setProperty('--ring-mobile-y', `${mobileY.toFixed(2)}%`);
  element.dataset.ringRelative = String(relative);
  element.dataset.ringCount = String(count);
}

function scheduleRingLayout(container) {
  requestAnimationFrame(() => layoutRingElements(container));
}

function layoutRingElements(container) {
  if (!container || container.hidden || container.getClientRects().length === 0) return;
  const elements = [...container.querySelectorAll('.ring-positioned')];
  if (!elements.length) return;
  const width = container.clientWidth;
  const height = container.clientHeight;
  const maxWidth = Math.max(...elements.map(element => element.getBoundingClientRect().width));
  const maxHeight = Math.max(...elements.map(element => element.getBoundingClientRect().height));
  const radiusX = Math.max(0, (width - maxWidth) / 2 - 4);
  const radiusY = Math.max(0, (height - maxHeight) / 2 - 4);
  elements.forEach(element => {
    const relative = Number(element.dataset.ringRelative || 0);
    const count = Math.max(1, Number(element.dataset.ringCount || elements.length));
    const angle = Math.PI / 2 - Math.PI * 2 * relative / count;
    element.style.setProperty('--ring-px-x', `${(width / 2 + Math.cos(angle) * radiusX).toFixed(1)}px`);
    element.style.setProperty('--ring-px-y', `${(height / 2 + Math.sin(angle) * radiusY).toFixed(1)}px`);
  });
}

function seatRelation(relative, count, direction = 'clockwise') {
  if (relative === 0) return '我的座位';
  if (count === 2) return '上家 / 下家';
  const nextOffset = direction === 'clockwise' ? 1 : count - 1;
  if (relative === nextOffset) return '下家';
  if (relative === count - nextOffset) return '上家';
  return '对家';
}

function updateDirectionIndicator(direction) {
  const indicator = $('#directionLabel');
  const movesRight = direction === 'clockwise';
  indicator.textContent = movesRight ? '↺' : '↻';
  indicator.dataset.flow = movesRight ? 'right' : 'left';
  const label = `出牌方向：向${movesRight ? '右' : '左'}侧玩家推进`;
  indicator.setAttribute('aria-label', label);
  indicator.title = label;
}

function millisecondsUntilTurnStarts(game) {
  if (!game?.turnStartsUtc) return 0;
  return Math.max(0, new Date(game.turnStartsUtc).getTime() - serverNow());
}

function scheduleTurnStart(room) {
  clearTimeout(appState.turnStartTimer);
  appState.turnStartTimer = null;
  const delay = millisecondsUntilTurnStarts(room?.game);
  if (delay <= 0) return;
  const matchId = room.game.matchId;
  const turnSequence = room.game.turnSequence;
  appState.turnStartTimer = window.setTimeout(() => {
    const latest = appState.room;
    if (latest?.game?.matchId !== matchId || latest.game.turnSequence !== turnSequence) return;
    renderGame(latest);
  }, delay + 30);
}

function renderGame(room) {
  const game = room.game;
  if (!game) return;
  const matchChanged = appState.animationMatchId !== game.matchId;
  const previousTopCard = appState.observedTopCard;
  const topCardChanged = !matchChanged && previousTopCard?.id !== game.topCard?.id;
  const shuffleChanged = !matchChanged && game.shuffleCount > appState.observedShuffleCount;
  const turnAnnouncementPending = matchChanged || game.turnSequence !== appState.announcedTurnSequence;
  const turnWaiting = game.status === 'playing' && millisecondsUntilTurnStarts(game) > 0;
  const isMyTurn = game.currentPlayerId === room.myPlayerId && game.status === 'playing' && !turnWaiting;
  $('#gameTable').dataset.activeColor = game.activeColor;
  $('#gameRoomCode').textContent = `房间 ${room.code}`;
  updateDirectionIndicator(game.direction);
  $('#drawCount').textContent = game.drawPileCount;
  renderPendingDrawIndicator(game.pendingDrawCount, matchChanged);
  $('#turnBadge').textContent = turnWaiting
    ? `${game.currentPlayerName} 即将开始`
    : isMyTurn ? '你的回合' : `${game.currentPlayerName} 的回合`;
  $('#turnBadge').classList.toggle('is-mine', isMyTurn);
  $('#actionHint').textContent = game.status === 'finished'
    ? '本局已经结束'
    : turnWaiting
      ? `${unoDeclarationPlayer(room)?.name || '玩家'} 喊出 UNO，特效结束后开始下一回合`
    : isMyTurn && game.pendingDrawCount > 0
      ? `只能叠加 +2/+4，或摸取累计的 ${game.pendingDrawCount} 张牌`
      : isMyTurn && game.mustPlayAfterPenalty
        ? '可以出一张合法牌；不出则点击牌堆进行普通摸牌'
        : isMyTurn && game.hasDrawnThisTurn
          ? '已摸牌，可以打出任意一张合法手牌，或点击“过”结束回合'
        : isMyTurn
          ? '可以出一张合法牌，也可以主动点击牌堆摸牌'
          : `等待 ${game.currentPlayerName} 操作`;

  $('#discardPile').replaceWith(createCard(game.topCard, 'discardPile', 'card discard-card'));
  if (matchChanged) appState.discardHistory = [];
  if (topCardChanged && previousTopCard) {
    appState.discardHistory.unshift(previousTopCard);
    appState.discardHistory = appState.discardHistory.slice(0, 2);
  }
  renderDiscardHistory();
  $('#drawPile').disabled = !isMyTurn || game.hasDrawnThisTurn;
  $('#drawPile').title = game.pendingDrawCount > 0
    ? `摸取累计的 ${game.pendingDrawCount} 张牌`
    : game.hasDrawnThisTurn ? '已经摸过牌' : game.mustPlayAfterPenalty ? '放弃直接出牌并普通摸牌' : '摸一张牌';
  $('#passTurnButton').hidden = !isMyTurn || !game.hasDrawnThisTurn;
  $('#passTurnButton').disabled = !isMyTurn || !game.hasDrawnThisTurn;
  $('#declareUno').disabled = !isMyTurn || game.myHand.length !== 2;
  if ($('#declareUno').disabled) $('#declareUno').checked = false;

  renderOpponents(room);
  renderHand(room, isMyTurn);
  updatePlayButton(isMyTurn);
  renderGameSettings(room);
  $('#timerValue').textContent = String(updateTurnUrgency());
  scheduleTurnStart(room);

  if (turnAnnouncementPending && game.status === 'playing' && !turnWaiting) {
    showTurnAnnouncement(room);
    appState.announcedTurnSequence = game.turnSequence;
  }
  if (topCardChanged) animatePlayedCard(room);
  if (shuffleChanged && !appState.deferShuffleAnimation) {
    window.setTimeout(animateShuffle, topCardChanged ? 260 : 0);
  }
  appState.animationMatchId = game.matchId;
  appState.observedTopCard = game.topCard ? { ...game.topCard } : null;
  appState.observedShuffleCount = game.shuffleCount;
  appState.observedTurnSequence = game.turnSequence;

  if (game.status === 'finished') {
    renderResultActions(room);
    if (appState.shownResultMatchId !== game.matchId) {
      appState.shownResultMatchId = game.matchId;
      const winner = game.players.find(player => player.playerId === game.winnerId);
      const didWin = game.winnerId === room.myPlayerId;
      const endedByVote = game.endReason === 'vote';
      const endedByAdmin = game.endReason === 'admin';
      $('#resultMark').textContent = endedByVote || endedByAdmin ? '×' : didWin ? '1' : '✓';
      $('#resultTitle').textContent = endedByAdmin
        ? '管理员已终止本局'
        : endedByVote ? '本局提前结束' : didWin ? '你赢了' : `${winner?.name || '玩家'} 获胜`;
      $('#resultText').textContent = endedByAdmin
        ? '本局由管理员终止，没有获胜者。你可以退出房间或准备下一局。'
        : endedByVote
          ? '所有在线玩家同意结束，本局没有获胜者。'
          : didWin ? '手牌清空，漂亮的一局。' : '本局已经结束，请退出房间或准备下一局。';
      $$('dialog[open]').forEach(dialog => dialog.close());
      $('#resultDialog').showModal();
    }
  } else if ($('#resultDialog').open) {
    $('#resultDialog').close();
  }
}

function renderPendingDrawIndicator(count, matchChanged) {
  const indicator = $('#pendingDrawIndicator');
  const value = $('#pendingDrawValue');
  const changed = count > 0 && (matchChanged || count !== appState.observedPendingDrawCount);
  indicator.hidden = count <= 0;
  value.textContent = `+${count}`;
  indicator.setAttribute('aria-label', count > 0 ? `当前累计罚牌 ${count} 张` : '当前没有累计罚牌');
  indicator.classList.remove('is-updating');
  if (changed) {
    void indicator.offsetWidth;
    indicator.classList.add('is-updating');
  }
  appState.observedPendingDrawCount = count;
}

function renderResultActions(room) {
  const players = room.players || [];
  const me = players.find(player => player.playerId === room.myPlayerId);
  const readyCount = players.filter(player => player.ready).length;
  const allReady = players.length >= 2 && players.every(player => player.ready);
  const isHost = room.hostPlayerId === room.myPlayerId;

  $('#resultReadyState').textContent = `${readyCount} / ${players.length} 已准备`;
  $('#resultReadyButton').textContent = me?.ready ? '取消准备' : '准备';
  $('#resultReadyButton').disabled = !me;
  $('#resultDialog').classList.toggle('is-host', isHost);
  $('#resultStartButton').hidden = !isHost;
  $('#resultStartButton').disabled = !allReady;
  $('#resultStartButton').title = allReady ? '开始下一局' : '至少两名玩家且所有人准备后才能开始';
}

function renderGameSettings(room) {
  const game = room?.game;
  if (!game) return;
  const vote = game.endVote;
  const requestButton = $('#requestEndButton');
  const actions = $('#endVoteActions');
  const playerList = $('#endVotePlayers');
  const settingsButton = $('#gameSettingsButton');
  const now = serverNow();
  const cooldownRemaining = game.endRequestCooldownUntilUtc
    ? Math.max(0, Math.ceil((new Date(game.endRequestCooldownUntilUtc).getTime() - now) / 1000))
    : 0;

  settingsButton.hidden = game.status !== 'playing';
  settingsButton.classList.toggle(
    'has-vote',
    Boolean(vote && !vote.approvedPlayerIds.includes(room.myPlayerId)));
  playerList.replaceChildren();

  if (vote) {
    const remaining = Math.max(0, Math.ceil((new Date(vote.deadlineUtc).getTime() - now) / 1000));
    $('#endVoteCountdown').textContent = `${remaining}s`;
    const approved = new Set(vote.approvedPlayerIds);
    $('#endVoteStatus').textContent = `${vote.initiatorName} 请求提前结束本局。`;
    game.players.forEach(player => {
      const row = document.createElement('div');
      row.className = `end-vote-player${approved.has(player.playerId) ? ' is-approved' : ''}`;
      const name = document.createElement('span');
      name.textContent = player.name;
      const state = document.createElement('strong');
      state.textContent = approved.has(player.playerId)
        ? '已同意'
        : player.connected
          ? '等待投票'
          : '离线，无需投票';
      row.append(name, state);
      playerList.append(row);
    });
    requestButton.hidden = true;
    actions.hidden = approved.has(room.myPlayerId) || game.status !== 'playing';
    return;
  }

  $('#endVoteCountdown').textContent = '';
  $('#endVoteStatus').textContent = '当前没有结束投票。';
  actions.hidden = true;
  requestButton.hidden = game.status !== 'playing';
  requestButton.disabled = cooldownRemaining > 0;
  requestButton.textContent = cooldownRemaining > 0
    ? `${cooldownRemaining} 秒后可再次请求`
    : '请求结束本局';
}

function renderOpponents(room) {
  const game = room.game;
  const container = $('#opponents');
  closeSocialMenu();
  container.replaceChildren();
  container.classList.toggle('is-crowded', game.players.length > 6);
  container.dataset.count = String(game.players.length);
  const challengeTargets = new Set(game.unoChallengeTargetPlayerIds || []);
  const ordered = [...game.players].sort((a, b) => a.seatIndex - b.seatIndex);
  const myIndex = ordered.findIndex(player => player.playerId === room.myPlayerId);
  ordered.forEach((player, index) => {
    const isSelf = player.playerId === room.myPlayerId;
    const canChallenge = !isSelf && challengeTargets.has(player.playerId) && game.status === 'playing';
    const canInteract = !isSelf && player.connected && game.status === 'playing';
    const relative = (index - myIndex + ordered.length) % ordered.length;
    const element = document.createElement('article');
    element.className = `opponent ring-positioned${isSelf ? ' is-self' : ''}${player.isCurrent ? ' is-current' : ''}${canChallenge ? ' is-challengeable' : ''}${canInteract ? ' is-social-available' : ''}${player.connected ? '' : ' is-offline'}`;
    element.dataset.playerId = player.playerId;
    setRingPosition(
      element,
      relative,
      ordered.length,
      46,
      ordered.length > 6 ? 42 : 45,
      ordered.length > 6 ? 39 : 31,
      ordered.length > 6 ? 40 : 39);
    const avatar = `<img class="opponent-avatar" src="${avatarUrl(player.avatarId)}" alt="${escapeHtml(player.name)}的头像">`;
    element.innerHTML = `
      ${isSelf ? avatar : `<button class="opponent-avatar-button" type="button" title="与 ${escapeHtml(player.name)} 互动" aria-label="与 ${escapeHtml(player.name)} 互动"${canInteract ? '' : ' disabled'}>${avatar}</button>`}
      <div><strong>${escapeHtml(player.name)}${isSelf ? '（我）' : ''}</strong><small>${seatRelation(relative, ordered.length, game.direction)} · ${player.connected ? `${player.handCount} 张牌` : '暂时离线'}</small></div>`;
    if (canInteract) {
      element.querySelector('.opponent-avatar-button').addEventListener('click', event => {
        event.stopPropagation();
        openSocialMenu(player, event.currentTarget);
      });
    }
    if (canChallenge) {
      const challenge = document.createElement('button');
      challenge.className = 'challenge-button';
      challenge.type = 'button';
      challenge.textContent = '质疑';
      challenge.title = `质疑 ${player.name} 没有声明 UNO`;
      challenge.addEventListener('click', () => send('game.challengeUno', {
        targetPlayerId: player.playerId,
        expectedVersion: game.version
      }));
      element.append(challenge);
    }
    container.append(element);
  });
  scheduleRingLayout(container);
}

function closeSocialMenu() {
  const menu = $('#socialMenu');
  if (!menu) return;
  menu.hidden = true;
  menu.removeAttribute('style');
  menu.removeAttribute('data-target-player-id');
  appState.socialMenuTargetPlayerId = null;
}

function openSocialMenu(player, anchor) {
  const menu = $('#socialMenu');
  if (!menu || !player?.playerId || !anchor) return;
  appState.socialMenuTargetPlayerId = player.playerId;
  menu.dataset.targetPlayerId = player.playerId;
  $('#socialMenuTitle').textContent = `与 ${player.name} 互动`;
  menu.hidden = false;
  menu.style.visibility = 'hidden';
  const anchorRect = anchor.getBoundingClientRect();
  const menuRect = menu.getBoundingClientRect();
  const margin = 8;
  const left = Math.min(
    window.innerWidth - menuRect.width - margin,
    Math.max(margin, anchorRect.left + anchorRect.width / 2 - menuRect.width / 2));
  let top = anchorRect.bottom + margin;
  if (top + menuRect.height > window.innerHeight - margin) {
    top = Math.max(margin, anchorRect.top - menuRect.height - margin);
  }
  menu.style.left = `${left}px`;
  menu.style.top = `${top}px`;
  menu.style.visibility = '';
  menu.querySelector('[data-social-kind]')?.focus({ preventScroll: true });
}

function showSocialInteraction(interaction) {
  const profile = SOCIAL_INTERACTIONS[interaction?.kind];
  if (!profile || !interaction?.senderPlayerId || !interaction?.targetPlayerId) return;
  playGameSound(`social_${interaction.kind}`);
  animateSocialInteraction(interaction, profile);
}

function animateSocialInteraction(interaction, profile) {
  const players = $$('.opponent');
  const source = players.find(element => element.dataset.playerId === interaction.senderPlayerId);
  const target = players.find(element => element.dataset.playerId === interaction.targetPlayerId);
  if (!source || !target) return;
  const sourceRect = (source.querySelector('.opponent-avatar') || source).getBoundingClientRect();
  const targetRect = (target.querySelector('.opponent-avatar') || target).getBoundingClientRect();
  const startX = sourceRect.left + sourceRect.width / 2;
  const startY = sourceRect.top + sourceRect.height / 2;
  const endX = targetRect.left + targetRect.width / 2;
  const endY = targetRect.top + targetRect.height / 2;
  const flight = document.createElement('span');
  flight.className = `social-flight is-${interaction.kind}`;
  flight.textContent = profile.icon;
  flight.setAttribute('aria-hidden', 'true');
  flight.style.left = `${startX}px`;
  flight.style.top = `${startY}px`;
  document.body.append(flight);
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const duration = reducedMotion ? 1 : interaction.kind === 'rose' ? 820 : 620;
  const curveY = Math.min(-70, -(Math.abs(endX - startX) * 0.12 + 38));
  const animation = flight.animate([
    { transform: 'translate(-50%, -50%) translate3d(0, 0, 0) rotate(-12deg) scale(.72)', opacity: .25 },
    { transform: `translate(-50%, -50%) translate3d(${(endX - startX) * .5}px, ${(endY - startY) * .5 + curveY}px, 0) rotate(16deg) scale(1.18)`, opacity: 1, offset: .52 },
    { transform: `translate(-50%, -50%) translate3d(${endX - startX}px, ${endY - startY}px, 0) rotate(${interaction.kind === 'rose' ? 8 : 32}deg) scale(1)`, opacity: 1 }
  ], { duration, easing: 'cubic-bezier(.2,.72,.22,1)' });
  animation.finished.then(() => {
    flight.remove();
    showSocialImpact(interaction.kind, interaction.targetPlayerId, endX, endY);
  }).catch(() => flight.remove());
}

function showSocialImpact(kind, targetPlayerId, x, y) {
  const impact = document.createElement('span');
  impact.className = `social-impact is-${kind}`;
  impact.textContent = kind === 'rose' ? '🌹 ✨' : kind === 'tomato' ? '🍅 💥' : '🥚 💥';
  impact.setAttribute('aria-hidden', 'true');
  impact.style.left = `${x}px`;
  impact.style.top = `${y}px`;
  document.body.append(impact);
  const target = $$('.opponent').find(element => element.dataset.playerId === targetPlayerId);
  target?.classList.add('is-social-hit', `is-social-${kind}`);
  window.setTimeout(() => {
    impact.remove();
    target?.classList.remove('is-social-hit', `is-social-${kind}`);
  }, kind === 'rose' ? 1050 : 720);
}

function renderDiscardHistory() {
  const container = $('#discardHistory');
  container.replaceChildren();
  appState.discardHistory.forEach((card, index) => {
    const element = createCard(card, null, 'card');
    element.type = 'button';
    element.disabled = true;
    element.tabIndex = -1;
    element.style.setProperty('--history-x', `${-7 - index * 6}px`);
    element.style.setProperty('--history-y', `${5 + index * 4}px`);
    element.style.setProperty('--history-angle', `${-4 - index * 5}deg`);
    element.style.setProperty('--history-opacity', String(.72 - index * .22));
    container.append(element);
  });
}

function showTurnAnnouncement(room) {
  const banner = $('#turnAnnouncement');
  const mine = room.game.currentPlayerId === room.myPlayerId;
  banner.textContent = mine ? '轮到你了' : `轮到 ${room.game.currentPlayerName}`;
  banner.classList.remove('is-visible', 'is-mine');
  void banner.offsetWidth;
  banner.classList.toggle('is-mine', mine);
  banner.classList.add('is-visible');
  clearTimeout(appState.turnAnnouncementTimer);
  appState.turnAnnouncementTimer = window.setTimeout(() => banner.classList.remove('is-visible'), 1300);
}

function animateDirectionChange() {
  const indicator = $('#directionLabel');
  if (!indicator || !$('#gameEffects')) return;
  $$('.direction-reverse-effect').forEach(effect => effect.remove());
  indicator.classList.remove('is-reversing');
  void indicator.offsetWidth;
  indicator.classList.add('is-reversing');
  window.setTimeout(() => indicator.classList.remove('is-reversing'), 760);

  const effect = document.createElement('div');
  effect.className = 'direction-reverse-effect';
  effect.textContent = indicator.textContent;
  $('#gameEffects').append(effect);
  window.setTimeout(() => effect.remove(), 980);
}

function unoDeclarationPlayer(room, playerId = room?.game?.lastPlayedByPlayerId) {
  return room?.game?.players?.find(player => player.playerId === playerId) || null;
}

function unoDeclarationMessage(room, playerId) {
  const player = unoDeclarationPlayer(room, playerId);
  return player ? `${player.name} 喊出了 UNO！` : eventMessages.uno_declared;
}

function animateUnoDeclaration(
  room,
  playerId = room?.game?.lastPlayedByPlayerId,
  synchronizeWithTurn = true) {
  const effects = $('#gameEffects');
  if (!effects || !room?.game) return;
  const timing = unoEffectTiming(room, synchronizeWithTurn);
  if (timing.remaining <= 0) return;
  playUnoSound(timing);

  const player = unoDeclarationPlayer(room, playerId);
  const source = $$('.opponent').find(element => element.dataset.playerId === playerId);
  const effectsRect = effects.getBoundingClientRect();
  const sourceRect = (source?.querySelector('.opponent-avatar') || source)?.getBoundingClientRect();
  const originX = sourceRect
    ? sourceRect.left + sourceRect.width / 2 - effectsRect.left
    : effectsRect.width / 2;
  const originY = sourceRect
    ? sourceRect.top + sourceRect.height / 2 - effectsRect.top
    : effectsRect.height * .68;
  const burstX = effectsRect.width / 2;
  const burstY = effectsRect.height * .42;

  $$('.uno-comic-effect').forEach(effect => effect.remove());
  const effect = document.createElement('div');
  effect.className = 'uno-comic-effect';
  effect.style.setProperty('--uno-origin-x', `${originX.toFixed(1)}px`);
  effect.style.setProperty('--uno-origin-y', `${originY.toFixed(1)}px`);
  effect.style.setProperty('--uno-from-x', `${(originX - burstX).toFixed(1)}px`);
  effect.style.setProperty('--uno-from-y', `${(originY - burstY).toFixed(1)}px`);
  effect.style.setProperty('--uno-effect-duration', `${timing.duration}ms`);
  effect.style.setProperty('--uno-effect-delay', `${-timing.elapsed}ms`);
  const rays = Array.from({ length: 12 }, (_, index) =>
    `<i style="--uno-ray-angle:${index * 30}deg;--uno-ray-delay:${index * 12}ms"></i>`).join('');
  effect.innerHTML = `
    <div class="uno-comic-origin"></div>
    <div class="uno-comic-rays">${rays}</div>
    <div class="uno-comic-burst">
      <div class="uno-comic-burst-inner">
        <small>${escapeHtml(player?.name || '玩家')} 喊出了</small>
        <strong>UNO!</strong>
      </div>
    </div>`;
  effects.append(effect);
  window.setTimeout(() => effect.remove(), timing.remaining + 80);
}

function detectCardGains(previousRoom, nextRoom, events) {
  if (!events.some(eventName => CARD_GAIN_EVENTS.has(eventName)) ||
      !previousRoom?.game || !nextRoom?.game ||
      previousRoom.game.matchId !== nextRoom.game.matchId) {
    return [];
  }

  const previousCounts = new Map(
    previousRoom.game.players.map(player => [player.playerId, player.handCount]));
  const isPenalty = events.includes('draw_penalty_taken') ||
    events.includes('uno_challenge_succeeded') ||
    events.includes('uno_challenge_failed');
  return nextRoom.game.players
    .map(player => ({
      playerId: player.playerId,
      count: player.handCount - (previousCounts.get(player.playerId) ?? player.handCount),
      isPenalty
    }))
    .filter(gain => gain.count > 0);
}

function animateCardDraw(room, playerId, count, isPenalty = false) {
  const drawPile = $('#drawPile');
  const target = $$('.opponent').find(element => element.dataset.playerId === playerId);
  const targetAnchor = target?.querySelector('.opponent-avatar') || target;
  if (!drawPile || !targetAnchor || count <= 0) return 0;

  const sourceRect = drawPile.getBoundingClientRect();
  const targetRect = targetAnchor.getBoundingClientRect();
  const startX = sourceRect.left + sourceRect.width / 2;
  const startY = sourceRect.top + sourceRect.height / 2;
  const endX = targetRect.left + targetRect.width / 2;
  const endY = targetRect.top + targetRect.height / 2;
  const visibleCount = Math.min(Math.max(1, count), 12);
  const interval = Math.max(36, Math.min(78, 520 / visibleCount));
  const flightDuration = 610;
  const totalDuration = flightDuration + (visibleCount - 1) * interval;
  const effectDuration = Math.max(920, totalDuration + 280);
  const cardWidth = Math.min(56, Math.max(40, sourceRect.width * .54));
  const cardHeight = cardWidth * 1.4;
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches &&
    !document.body.classList.contains('test-force-motion');

  const popup = document.createElement('div');
  popup.className = `draw-count-effect${isPenalty ? ' is-penalty' : ''}`;
  popup.style.left = `${Math.max(62, Math.min(window.innerWidth - 62, endX))}px`;
  popup.style.top = `${Math.max(94, Math.min(window.innerHeight - 72, targetRect.top - 7))}px`;
  popup.style.setProperty('--draw-effect-duration', `${effectDuration - 20}ms`);
  popup.innerHTML = `<small>${isPenalty ? '罚牌' : '摸牌'}</small><strong>+${count}</strong>`;
  document.body.append(popup);

  if (!reducedMotion) {
    for (let index = 0; index < visibleCount; index += 1) {
      const flight = document.createElement('div');
      flight.className = `draw-card-flight${isPenalty ? ' is-penalty' : ''}`;
      flight.style.width = `${cardWidth}px`;
      document.body.append(flight);
      const spread = (index - (visibleCount - 1) / 2) * Math.min(5, 32 / visibleCount);
      const midX = (startX + endX) / 2 + spread * 2.5;
      const midY = Math.min(startY, endY) - 72 - Math.min(index, 6) * 5;
      const startRotation = -8 + index * 3;
      const endRotation = spread * 1.8;
      flight.animate([
        {
          transform: `translate3d(${startX - cardWidth / 2}px, ${startY - cardHeight / 2}px, 0) rotate(${startRotation}deg) scale(.72)`,
          opacity: 0
        },
        {
          transform: `translate3d(${midX - cardWidth / 2}px, ${midY - cardHeight / 2}px, 0) rotate(${-startRotation * .7}deg) scale(1.08)`,
          opacity: 1,
          offset: .5
        },
        {
          transform: `translate3d(${endX - cardWidth / 2 + spread}px, ${endY - cardHeight / 2}px, 0) rotate(${endRotation}deg) scale(.42)`,
          opacity: .12
        }
      ], {
        duration: flightDuration,
        delay: index * interval,
        easing: 'cubic-bezier(.18,.72,.2,1)',
        fill: 'both'
      }).finished.finally(() => flight.remove());
    }
  }

  window.setTimeout(() => {
    target.classList.add('is-receiving-draw');
    window.setTimeout(() => target.classList.remove('is-receiving-draw'), 620);
  }, reducedMotion ? 80 : Math.max(120, totalDuration - 170));
  window.setTimeout(() => popup.remove(), effectDuration);
  return effectDuration;
}

function animateSplitCardDraw(
  room,
  playerId,
  beforeShuffleCount,
  afterShuffleCount,
  isPenalty = false
) {
  let delay = 0;
  if (beforeShuffleCount > 0) {
    delay = animateCardDraw(room, playerId, beforeShuffleCount, isPenalty) + DRAW_SEQUENCE_GAP_MS;
  }

  window.setTimeout(animateShuffle, delay);
  delay += SHUFFLE_EFFECT_DURATION_MS;
  if (afterShuffleCount > 0) {
    window.setTimeout(
      () => animateCardDraw(room, playerId, afterShuffleCount, isPenalty),
      delay);
  }
}

function animateCardGainSequence(room, gain, drawPileCountBefore, includedShuffle) {
  const plan = createCardGainSequencePlan(gain.count, drawPileCountBefore, includedShuffle);
  if (!plan.includesShuffle) {
    animateCardDraw(room, gain.playerId, gain.count, gain.isPenalty);
    return;
  }

  animateSplitCardDraw(
    room,
    gain.playerId,
    plan.beforeShuffleCount,
    plan.afterShuffleCount,
    gain.isPenalty);
}

function createCardGainSequencePlan(gainCount, drawPileCountBefore, includedShuffle) {
  if (!includedShuffle) {
    return { includesShuffle: false, beforeShuffleCount: gainCount, afterShuffleCount: 0 };
  }

  const beforeShuffleCount = Math.min(gainCount, Math.max(0, drawPileCountBefore));
  return {
    includesShuffle: true,
    beforeShuffleCount,
    afterShuffleCount: gainCount - beforeShuffleCount
  };
}

function animatePlayedCard(room) {
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const target = $('#discardPile')?.getBoundingClientRect();
  if (!target) return;
  const sourceElement = $$('.opponent').find(element => element.dataset.playerId === room.game.lastPlayedByPlayerId);
  const source = sourceElement?.getBoundingClientRect();
  const startX = source ? source.left + source.width / 2 : window.innerWidth / 2;
  const startY = source ? source.top + source.height / 2 : window.innerHeight - 120;
  const endX = target.left + target.width / 2;
  const endY = target.top + target.height / 2;
  const flight = createCard(room.game.topCard, null, 'card played-card-flight');
  flight.disabled = true;
  flight.style.width = `${target.width}px`;
  document.body.append(flight);
  flight.animate([
    { transform: `translate3d(${startX - target.width / 2}px, ${startY - target.height / 2}px, 0) rotate(-12deg) scale(.72)`, opacity: .2 },
    { transform: `translate3d(${(startX + endX) / 2 - target.width / 2}px, ${Math.min(startY, endY) - 85 - target.height / 2}px, 0) rotate(10deg) scale(1.12)`, opacity: 1, offset: .55 },
    { transform: `translate3d(${target.left}px, ${target.top}px, 0) rotate(4deg) scale(1)`, opacity: 1 }
  ], { duration: 460, easing: 'cubic-bezier(.2,.75,.2,1)' }).finished.finally(() => flight.remove());
  $('#discardPile').classList.add('is-receiving');
  window.setTimeout(() => $('#discardPile')?.classList.remove('is-receiving'), 470);
}

function animateShuffle() {
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const source = $('#discardPile')?.getBoundingClientRect();
  const target = $('#drawPile')?.getBoundingClientRect();
  if (!source || !target) return;
  const banner = document.createElement('div');
  banner.className = 'shuffle-banner';
  banner.textContent = '牌堆已重新洗牌';
  document.body.append(banner);
  window.setTimeout(() => banner.remove(), 950);
  for (let index = 0; index < 7; index += 1) {
    const card = document.createElement('div');
    card.className = 'shuffle-card';
    document.body.append(card);
    const startX = source.left + (index - 3) * 3;
    const startY = source.top + Math.abs(index - 3) * 2;
    card.animate([
      { transform: `translate3d(${startX}px, ${startY}px, 0) rotate(${index * 7 - 20}deg) scale(.78)`, opacity: 0 },
      { transform: `translate3d(${startX + (index - 3) * 20}px, ${startY - 70 - index * 4}px, 0) rotate(${index * 17}deg) scale(1)`, opacity: 1, offset: .42 },
      { transform: `translate3d(${target.left + 16}px, ${target.top + 20}px, 0) rotate(-3deg) scale(.72)`, opacity: .15 }
    ], { duration: 620, delay: index * 38, easing: 'cubic-bezier(.2,.75,.2,1)', fill: 'both' }).finished.finally(() => card.remove());
  }
}

function renderHand(room, isMyTurn) {
  const game = room.game;
  const hand = $('#hand');
  hand.replaceChildren();
  const handCount = game.myHand.length;
  const center = (handCount - 1) / 2;
  const totalArc = handCount <= 18
    ? Math.min(24, Math.max(0, (handCount - 1) * 2.4))
    : Math.min(32, 24 + (handCount - 18) * 0.35);
  game.myHand.forEach((card, index) => {
    const playable = isMyTurn && canPlay(card, game, game.myHand);
    const element = createCard(card, null, `card${playable ? '' : ' is-unplayable'}${card.id === appState.selectedCardId ? ' is-selected' : ''}`);
    element.dataset.cardId = card.id;
    element.type = 'button';
    element.disabled = !isMyTurn;
    element.setAttribute('aria-label', cardAccessibleName(card));
    element.setAttribute('aria-pressed', String(card.id === appState.selectedCardId));
    const normalized = center === 0 ? 0 : (index - center) / center;
    const angle = game.myHand.length <= 1 ? 0 : (index / (game.myHand.length - 1) - 0.5) * totalArc;
    element.style.setProperty('--fan-angle', `${angle.toFixed(2)}deg`);
    element.style.setProperty('--fan-y', `${(normalized * normalized * 15).toFixed(2)}px`);
    element.style.setProperty('--card-order', String(index + 1));
    element.addEventListener('pointerdown', event => beginCardDrag(event, card, element));
    element.addEventListener('click', event => {
      if (event.detail !== 0) return;
      selectCard(card.id, isMyTurn);
    });
    hand.append(element);
  });
  layoutHand();
}

let handLayoutFrame = 0;

function scheduleHandLayout() {
  cancelAnimationFrame(handLayoutFrame);
  handLayoutFrame = requestAnimationFrame(() => {
    handLayoutFrame = 0;
    layoutHand();
  });
}

function layoutHand() {
  const hand = $('#hand');
  if (!hand) return;
  const cards = $$('#hand .card');
  if (!window.matchMedia('(min-width: 761px)').matches || cards.length === 0) {
    hand.style.removeProperty('--hand-card-width');
    hand.style.removeProperty('--hand-card-overlap');
    hand.style.removeProperty('--hand-card-step');
    delete hand.dataset.density;
    return;
  }

  const count = cards.length;
  if (hand.clientWidth <= 80) return;
  const cardWidth = count <= 18
    ? 100
    : count <= 36
      ? 100 - (count - 18) * 0.65
      : count <= 56
        ? 88.3 - (count - 36) * 0.215
        : Math.max(78, 84 - (count - 56) * 0.25);
  let naturalStep;
  if (count <= 18) {
    naturalStep = cardWidth + 10;
  } else {
    const gentleOverlap = Math.min(cardWidth * 0.28, (count - 18) * 1.1);
    naturalStep = cardWidth + 10 - gentleOverlap;
  }
  const usableWidth = Math.max(320, hand.clientWidth - 80);
  const fittedStep = count === 1 ? cardWidth : (usableWidth - cardWidth) / (count - 1);
  const cardStep = Math.max(8, Math.min(naturalStep, fittedStep));

  hand.style.setProperty('--hand-card-width', `${cardWidth}px`);
  hand.style.setProperty('--hand-card-step', `${cardStep.toFixed(2)}px`);
  hand.style.setProperty('--hand-card-overlap', `${(cardStep - cardWidth).toFixed(2)}px`);
  hand.dataset.density = count <= 18 ? 'spacious' : count <= 36 ? 'compact' : 'dense';
}

function selectCard(cardId, isMyTurn = true) {
  appState.selectedCardId = appState.selectedCardId === cardId ? null : cardId;
  $$('#hand .card').forEach(element => {
    const selected = element.dataset.cardId === appState.selectedCardId;
    element.classList.toggle('is-selected', selected);
    element.setAttribute('aria-pressed', String(selected));
  });
  updatePlayButton(isMyTurn);
}

function beginCardDrag(event, card, element) {
  if (event.button !== undefined && event.button !== 0) return;
  cancelCardDrag();
  event.preventDefault();

  const origin = element.getBoundingClientRect();
  const ghost = element.cloneNode(true);
  ghost.removeAttribute('id');
  ghost.removeAttribute('disabled');
  ghost.classList.remove('is-selected', 'is-drag-origin');
  ghost.classList.add('card-drag-ghost');
  ghost.style.width = `${origin.width}px`;
  ghost.style.height = `${origin.height}px`;
  ghost.style.setProperty('--drag-x', `${event.clientX}px`);
  ghost.style.setProperty('--drag-y', `${event.clientY}px`);
  document.body.append(ghost);
  element.classList.add('is-drag-origin');
  element.setPointerCapture?.(event.pointerId);

  const drag = { card, element, ghost, origin, pointerId: event.pointerId, x: event.clientX, y: event.clientY, frame: 0 };
  appState.cardDrag = drag;

  const move = pointerEvent => {
    if (appState.cardDrag !== drag || pointerEvent.pointerId !== drag.pointerId) return;
    drag.x = pointerEvent.clientX;
    drag.y = pointerEvent.clientY;
    if (drag.frame) return;
    drag.frame = requestAnimationFrame(() => {
      drag.frame = 0;
      if (appState.cardDrag !== drag) return;
      ghost.style.setProperty('--drag-x', `${drag.x}px`);
      ghost.style.setProperty('--drag-y', `${drag.y}px`);
    });
  };

  const finish = pointerEvent => {
    if (appState.cardDrag !== drag || pointerEvent.pointerId !== drag.pointerId) return;
    if (drag.frame) cancelAnimationFrame(drag.frame);
    element.releasePointerCapture?.(pointerEvent.pointerId);
    element.removeEventListener('pointermove', move);
    element.removeEventListener('pointerup', finish);
    element.removeEventListener('pointercancel', cancel);
    element.classList.remove('is-drag-origin');
    appState.cardDrag = null;

    appState.selectedCardId = card.id;
    $$('#hand .card').forEach(candidate => candidate.classList.toggle('is-selected', candidate === element));
    updatePlayButton(true);
    returnCardGhost(ghost, element);
  };

  const cancel = pointerEvent => {
    if (appState.cardDrag !== drag) return;
    finish({ pointerId: drag.pointerId, clientX: -1, clientY: -1 });
  };

  element.addEventListener('pointermove', move);
  element.addEventListener('pointerup', finish);
  element.addEventListener('pointercancel', cancel);
}

function returnCardGhost(ghost, originElement) {
  const target = originElement.getBoundingClientRect();
  ghost.style.setProperty('--return-angle', originElement.style.getPropertyValue('--fan-angle') || '0deg');
  requestAnimationFrame(() => {
    ghost.classList.add('is-returning');
    ghost.style.setProperty('--drag-x', `${target.left + target.width / 2}px`);
    ghost.style.setProperty('--drag-y', `${target.top + target.height / 2}px`);
  });
  window.setTimeout(() => ghost.remove(), 190);
}

function cancelCardDrag() {
  const drag = appState.cardDrag;
  if (!drag) return;
  if (drag.frame) cancelAnimationFrame(drag.frame);
  drag.element?.classList.remove('is-drag-origin');
  drag.ghost?.remove();
  appState.cardDrag = null;
}

function createCard(card, id = null, className = 'card') {
  const element = document.createElement(id === 'discardPile' ? 'div' : 'button');
  if (id) element.id = id;
  const colorClass = card.color || 'wild';
  const symbol = cardSymbol(card);
  element.className = `${className} ${colorClass}`;
  element.innerHTML = `<span class="card-corner">${symbol}</span><span class="card-symbol">${symbol}</span><span class="card-corner bottom">${symbol}</span>`;
  return element;
}

function cardSymbol(card) {
  switch (card.kind) {
    case 'number': return String(card.number);
    case 'skip': return '⊘';
    case 'reverse': return '↻';
    case 'drawTwo': return '+2';
    case 'wildDrawFour': return '+4';
    default: return 'W';
  }
}

function cardAccessibleName(card) {
  const kind = {
    number: card.number,
    skip: '跳过',
    reverse: '反转',
    drawTwo: '加二',
    wild: '万能牌',
    wildDrawFour: '万能加四'
  }[card.kind];
  return `${card.color ? colorName(card.color) : ''}${kind}`;
}

function canPlay(card, game) {
  return (game.playableCardIds || []).includes(card.id);
}

function updatePlayButton(isMyTurn) {
  const game = appState.room?.game;
  const selected = game?.myHand.find(card => card.id === appState.selectedCardId);
  $('#playCardButton').disabled = !isMyTurn || !selected || !canPlay(selected, game, game.myHand);
}

function requestPlaySelectedCard() {
  const card = appState.room?.game?.myHand.find(candidate => candidate.id === appState.selectedCardId);
  if (!card) return;
  if (card.kind === 'wild' || card.kind === 'wildDrawFour') {
    appState.pendingWildId = card.id;
    $('#colorDialog').showModal();
  } else {
    playSelectedCard();
  }
}

function playSelectedCard(chosenColor = null) {
  const game = appState.room?.game;
  const cardId = appState.pendingWildId || appState.selectedCardId;
  if (!game || !cardId) return;
  send('game.play', {
    cardId,
    chosenColor,
    declareUno: $('#declareUno').checked,
    expectedVersion: game.version
  });
  appState.pendingWildId = null;
  appState.selectedCardId = null;
  $('#declareUno').checked = false;
}

function colorName(color) {
  return { red: '红色', yellow: '黄色', green: '绿色', blue: '蓝色' }[color] || color;
}

function escapeHtml(value) {
  return String(value)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#039;');
}

$('#identityForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    await authenticate($('#nameInput').value.trim(), selectedAvatar('identityAvatar'));
    $('#identityDialog').close();
  } catch (error) {
    toast(error.message, true);
  }
});

$('#profileButton').addEventListener('click', () => $('#profileDialog').showModal());
$('#gameSettingsButton').addEventListener('click', () => {
  renderGameSettings(appState.room);
  $('#gameSettingsDialog').showModal();
});
$('#volumeSlider').addEventListener('input', event => {
  getAudioContext();
  setGameVolume(Number(event.target.value) / 100);
});
installAudioUnlockListeners();
$('#requestEndButton').addEventListener('click', () => {
  const game = appState.room?.game;
  if (game) send('game.requestEnd', { expectedVersion: game.version });
});
$('#approveEndButton').addEventListener('click', () => {
  const game = appState.room?.game;
  if (game) send('game.voteEnd', { approve: true, expectedVersion: game.version });
});
$('#rejectEndButton').addEventListener('click', () => {
  const game = appState.room?.game;
  if (game) send('game.voteEnd', { approve: false, expectedVersion: game.version });
});
$$('[data-close-dialog]').forEach(button => button.addEventListener('click', () => {
  const dialog = button.closest('dialog');
  if (dialog.id === 'colorDialog') appState.pendingWildId = null;
  dialog.close();
}));

$('#renameForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    await authenticate($('#renameInput').value.trim(), selectedAvatar('profileAvatar'));
    $('#profileDialog').close();
    toast('玩家资料已更新。');
  } catch (error) {
    toast(error.message, true);
  }
});

$('#newIdentityButton').addEventListener('click', async () => {
  if (appState.room) {
    toast('请先离开当前房间。', true);
    return;
  }
  try {
    await authenticate($('#renameInput').value.trim(), selectedAvatar('profileAvatar'), true);
    $('#profileDialog').close();
    toast('已创建新的游客身份。');
  } catch (error) {
    toast(error.message, true);
  }
});

function setMaxPlayers(value) {
  appState.maxPlayers = Math.max(2, Math.min(10, Number(value)));
  $('#maxPlayersValue').textContent = `${appState.maxPlayers} 人`;
  $('#decreasePlayers').disabled = appState.maxPlayers <= 2;
  $('#increasePlayers').disabled = appState.maxPlayers >= 10;
}

$('#decreasePlayers').addEventListener('click', () => setMaxPlayers(appState.maxPlayers - 1));
$('#increasePlayers').addEventListener('click', () => setMaxPlayers(appState.maxPlayers + 1));

$('#createRoomButton').addEventListener('click', () => send('room.create', { maxPlayers: appState.maxPlayers }));
$('#joinForm').addEventListener('submit', event => {
  event.preventDefault();
  send('room.join', { code: $('#roomCode').value.trim().toUpperCase() });
});
$('#roomCode').addEventListener('input', event => { event.target.value = event.target.value.replace(/[^a-z0-9]/gi, '').toUpperCase(); });
$('#startButton').addEventListener('click', () => send('room.start'));
$('#leaveRoomButton').addEventListener('click', () => send('room.leave'));
$('#copyRoomCode').addEventListener('click', () => copyRoomCode(appState.room?.code));
$('#copyGameRoomCode').addEventListener('click', () => copyRoomCode(appState.room?.code));
$('#closeSocialMenu').addEventListener('click', closeSocialMenu);
$$('#socialMenu [data-social-kind]').forEach(button => button.addEventListener('click', () => {
  const targetPlayerId = appState.socialMenuTargetPlayerId;
  if (targetPlayerId) {
    send('game.socialInteraction', { targetPlayerId, kind: button.dataset.socialKind });
  }
}));
document.addEventListener('pointerdown', event => {
  if ($('#socialMenu').hidden || event.target.closest('#socialMenu, .opponent-avatar-button')) return;
  closeSocialMenu();
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && !$('#socialMenu').hidden) closeSocialMenu();
});

$('#drawPile').addEventListener('click', () => {
  const game = appState.room?.game;
  if (game && !game.hasDrawnThisTurn) send('game.draw', { expectedVersion: game.version });
});

$('#passTurnButton').addEventListener('click', () => {
  const game = appState.room?.game;
  if (game?.hasDrawnThisTurn) send('game.pass', { expectedVersion: game.version });
});

$('#playCardButton').addEventListener('click', requestPlaySelectedCard);

$$('.color-options button').forEach(button => button.addEventListener('click', () => {
  $('#colorDialog').close();
  playSelectedCard(button.dataset.color);
}));

$('#resultLeaveButton').addEventListener('click', () => {
  $('#resultDialog').close();
  send('room.leave');
});
$('#resultReadyButton').addEventListener('click', () => {
  const room = appState.room;
  const me = room?.players?.find(player => player.playerId === room.myPlayerId);
  if (me) send('room.ready', { ready: !me.ready });
});
$('#resultStartButton').addEventListener('click', () => send('room.start'));
$('#resultDialog').addEventListener('cancel', event => event.preventDefault());

$('#brandButton').addEventListener('click', () => {
  if (!appState.room) showView('home');
  else toast('你已经在当前房间中。');
});

function updateTurnUrgency() {
  const game = appState.room?.game;
  const table = $('#gameTable');
  const timer = $('.timer');
  if (!game || game.status !== 'playing') {
    table.classList.remove('is-my-turn', 'is-turn-critical');
    timer.classList.remove('is-critical', 'is-paused');
    return 0;
  }
  const turnWaiting = millisecondsUntilTurnStarts(game) > 0;
  const remaining = turnWaiting
    ? Number(game.turnSeconds || 45)
    : Math.max(0, Math.ceil((new Date(game.turnDeadlineUtc).getTime() - serverNow()) / 1000));
  const isMyTurn = game.currentPlayerId === appState.room.myPlayerId && !turnWaiting;
  const isCritical = isMyTurn && remaining <= 3;
  table.classList.toggle('is-my-turn', isMyTurn);
  table.classList.toggle('is-turn-critical', isCritical);
  timer.classList.toggle('is-critical', isCritical);
  timer.classList.toggle('is-paused', turnWaiting);
  return remaining;
}

setInterval(() => {
  const game = appState.room?.game;
  const remaining = updateTurnUrgency();
  $('#timerValue').textContent = String(remaining);
  if ($('#gameSettingsDialog').open) renderGameSettings(appState.room);
}, 250);

document.addEventListener('visibilitychange', () => {
  if (document.visibilityState !== 'visible') return;
  if (testAdapter || appState.socket?.readyState === WebSocket.OPEN) send('state.sync');
});

window.addEventListener('resize', () => {
  closeSocialMenu();
  scheduleRingLayout($('#seatList'));
  scheduleRingLayout($('#opponents'));
  scheduleHandLayout();
});

async function bootstrap() {
  const savedVolumeValue = localStorage.getItem('boardGameVolume');
  const volumeWasSetByUser = localStorage.getItem('boardGameVolumeUserSet') === '1';
  const savedVolume = savedVolumeValue === null || (savedVolumeValue === '0' && !volumeWasSetByUser)
    ? Number.NaN
    : Number(savedVolumeValue);
  setGameVolume(Number.isFinite(savedVolume) ? savedVolume : 0.7, false);
  prepareUnoAudio();
  const savedAvatar = localStorage.getItem('boardGameAvatar') || 'cat';
  buildAvatarPicker('identityAvatarPicker', 'identityAvatar', savedAvatar);
  buildAvatarPicker('profileAvatarPicker', 'profileAvatar', savedAvatar);
  setMaxPlayers(4);
  if (testAdapter) {
    appState.guest = {
      playerId: 'test-controller',
      token: 'local-test-room',
      name: '测试控制台',
      avatarId: 'cat'
    };
    updateProfile();
    setConnection('online', '本地测试');
    await testAdapter.start({
      deliver: handleServerMessage,
      notify: toast,
      describeEvent: eventName => eventMessages[eventName] || eventName,
      previewDirectionChange: animateDirectionChange,
      previewUnoDeclaration: playerId => {
        if (appState.volume <= 0) toast('当前游戏音量为 0%，请先在对局设置中调高音量。', true);
        animateUnoDeclaration(appState.room, playerId, false);
      },
      previewCardDraw: (playerId, count, isPenalty) =>
        animateCardDraw(appState.room, playerId, count, isPenalty),
      previewSplitCardDraw: (playerId, beforeCount, afterCount, isPenalty) =>
        animateSplitCardDraw(appState.room, playerId, beforeCount, afterCount, isPenalty)
    });
    return;
  }
  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('/service-worker.js', { updateViaCache: 'none' })
      .then(registration => registration.update())
      .catch(() => {});
  }
  const name = localStorage.getItem('boardGameName');
  if (!name) {
    $('#identityDialog').showModal();
    return;
  }
  try {
    await authenticate(name, savedAvatar);
  } catch (error) {
    toast(error.message, true);
    showView('home');
  }
}

bootstrap();
