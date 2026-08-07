'use strict';

const $ = selector => document.querySelector(selector);
const accessKey = location.pathname.split('/').filter(Boolean).at(-1);
let snapshot = null;

const statusLabels = { waiting: '等待中', playing: '对局中', finished: '已结束' };

function avatarUrl(avatarId) {
  return `/assets/avatars/${encodeURIComponent(avatarId || 'cat')}.png`;
}

function formatTime(value) {
  if (!value) return '--';
  return new Intl.DateTimeFormat('zh-CN', {
    month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false
  }).format(new Date(value));
}

function relativeTime(value, now = Date.now()) {
  if (!value) return '未知';
  const seconds = Math.max(0, Math.floor((now - new Date(value).getTime()) / 1000));
  if (seconds < 60) return `${seconds} 秒前`;
  if (seconds < 3600) return `${Math.floor(seconds / 60)} 分钟前`;
  if (seconds < 86400) return `${Math.floor(seconds / 3600)} 小时前`;
  return `${Math.floor(seconds / 86400)} 天前`;
}

function shortPlayerId(value) {
  return value?.startsWith('player-') ? value.slice(7, 19) : value || '--';
}

function isStaleGuest(guest) {
  return !guest.roomCode && Date.now() - new Date(guest.lastSeenUtc).getTime() >= 30 * 86400000;
}

function setStatus(mode, text) {
  const status = $('#connectionStatus');
  status.className = `connection-status is-${mode}`;
  status.querySelector('span').textContent = text;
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

async function copyRoomCode(code, button) {
  let copied = false;
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(code);
      copied = true;
    }
  } catch {
    // The monitor can be served over HTTP, where Clipboard API access is restricted.
  }
  if (!copied) copied = fallbackCopyText(code);
  const originalLabel = button.getAttribute('aria-label');
  button.classList.toggle('is-copied', copied);
  button.setAttribute('aria-label', copied ? '房间号已复制' : '复制失败');
  button.textContent = copied ? '✓' : '⧉';
  window.setTimeout(() => {
    button.classList.remove('is-copied');
    button.setAttribute('aria-label', originalLabel);
    button.textContent = '⧉';
  }, 1200);
}

async function terminateRoom(room, button) {
  const confirmed = window.confirm(
    `确定要终止房间 ${room.code} 当前正在进行的对局吗？\n\n本局将没有获胜者，房间和成员会继续保留。`);
  if (!confirmed) return;

  button.disabled = true;
  button.textContent = '终止中...';
  try {
    const response = await fetch(
      `/api/monitor/${encodeURIComponent(accessKey)}/rooms/${encodeURIComponent(room.code)}/terminate`,
      { method: 'POST', headers: { Accept: 'application/json' } });
    const payload = await response.json().catch(() => ({}));
    if (!response.ok) throw new Error(payload.message || `HTTP ${response.status}`);
    await refresh();
  } catch (error) {
    window.alert(`终止房间失败：${error.message}`);
    button.disabled = false;
    button.textContent = '终止对局';
  }
}

function renderOverview(data) {
  const counts = { waiting: 0, playing: 0, finished: 0 };
  data.rooms.forEach(room => { counts[room.status] = (counts[room.status] || 0) + 1; });
  $('#roomCount').textContent = data.roomCount;
  $('#guestCount').textContent = data.guestCount;
  $('#connectedCount').textContent = data.connectedPlayerCount;
  $('#staleGuestCount').textContent = data.guests.filter(isStaleGuest).length;
  $('#updatedAt').textContent = `服务器时间 ${formatTime(data.serverTimeUtc)}`;
  const maximum = Math.max(1, data.roomCount);
  Object.entries(counts).forEach(([status, count]) => {
    $(`#${status}Count`).textContent = count;
    $(`#${status}Bar`).style.width = `${count / maximum * 100}%`;
  });
}

function playerElement(player) {
  const element = document.createElement('div');
  element.className = `room-player${player.connected ? '' : ' is-offline'}`;
  const image = document.createElement('img');
  image.src = avatarUrl(player.avatarId);
  image.alt = '';
  const copy = document.createElement('div');
  const name = document.createElement('strong');
  name.textContent = player.name;
  const detail = document.createElement('small');
  detail.textContent = `座位 ${player.seatIndex + 1} · ${player.connected ? '在线' : '离线'} · ${player.ready ? '已准备' : '未准备'} · ${shortPlayerId(player.playerId)}`;
  copy.append(name, detail);
  element.append(image, copy);
  return element;
}

function renderRooms(data) {
  const list = $('#roomList');
  list.replaceChildren();
  $('#roomSummary').textContent = `${data.rooms.length} 个房间`;
  $('#emptyRooms').hidden = data.rooms.length > 0;
  data.rooms.forEach(room => {
    const fragment = $('#roomTemplate').content.cloneNode(true);
    const item = fragment.querySelector('.room-item');
    item.querySelector('.room-code').textContent = room.code;
    const copyButton = item.querySelector('.copy-room-code');
    copyButton.addEventListener('click', () => copyRoomCode(room.code, copyButton));
    const status = item.querySelector('.room-status');
    status.textContent = statusLabels[room.status] || room.status;
    status.classList.add(`is-${room.status}`);
    item.querySelector('.room-activity').textContent = `活动于 ${relativeTime(room.lastPlayerActivityUtc)}`;
    const terminateButton = item.querySelector('.terminate-room-button');
    terminateButton.hidden = room.status !== 'playing';
    terminateButton.addEventListener('click', () => terminateRoom(room, terminateButton));
    item.querySelector('.room-player-count').textContent = `${room.players.length} / ${room.maxPlayers}`;
    item.querySelector('.room-created').textContent = formatTime(room.createdUtc);
    item.querySelector('.room-updated').textContent = formatTime(room.updatedUtc);
    const players = item.querySelector('.room-players');
    room.players.forEach(player => players.append(playerElement(player)));
    list.append(fragment);
  });
}

function renderGuests(data) {
  const query = $('#guestSearch').value.trim().toLocaleLowerCase('zh-CN');
  const guests = data.guests.filter(guest =>
    !query || [guest.name, guest.playerId, guest.roomCode].some(value => value?.toLocaleLowerCase('zh-CN').includes(query)));
  const rows = $('#guestRows');
  rows.replaceChildren();
  $('#emptyGuests').hidden = guests.length > 0;
  guests.forEach(guest => {
    const row = document.createElement('tr');
    const identity = document.createElement('td');
    const guestCell = document.createElement('div');
    guestCell.className = 'guest-cell';
    const image = document.createElement('img');
    image.src = avatarUrl(guest.avatarId);
    image.alt = '';
    const identityCopy = document.createElement('div');
    const name = document.createElement('strong');
    name.textContent = guest.name;
    const avatar = document.createElement('small');
    avatar.textContent = guest.avatarId;
    identityCopy.append(name, avatar);
    guestCell.append(image, identityCopy);
    identity.append(guestCell);

    const playerId = document.createElement('td');
    playerId.className = 'mono';
    playerId.textContent = guest.playerId;
    const room = document.createElement('td');
    room.className = guest.roomCode ? 'mono' : 'muted';
    if (guest.roomCode) {
      const code = document.createElement('span');
      code.textContent = guest.roomCode;
      const copyButton = document.createElement('button');
      copyButton.className = 'copy-room-code is-compact';
      copyButton.type = 'button';
      copyButton.title = '复制房间号';
      copyButton.setAttribute('aria-label', '复制房间号');
      copyButton.textContent = '⧉';
      copyButton.addEventListener('click', () => copyRoomCode(guest.roomCode, copyButton));
      const value = document.createElement('div');
      value.className = 'guest-room-code';
      value.append(code, copyButton);
      room.append(value);
    } else {
      room.textContent = '未加入房间';
    }
    const seen = document.createElement('td');
    seen.textContent = `${relativeTime(guest.lastSeenUtc)} · ${formatTime(guest.lastSeenUtc)}`;
    const state = document.createElement('td');
    const tag = document.createElement('span');
    const stale = isStaleGuest(guest);
    tag.className = `status-tag ${guest.roomCode ? 'is-active' : stale ? 'is-stale' : ''}`;
    tag.textContent = guest.roomCode ? '房间成员' : stale ? '可清理' : '已保存';
    state.append(tag);
    row.append(identity, playerId, room, seen, state);
    rows.append(row);
  });
}

async function refresh() {
  try {
    const response = await fetch(`/api/monitor/${encodeURIComponent(accessKey)}`, { cache: 'no-store' });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    snapshot = await response.json();
    renderOverview(snapshot);
    renderRooms(snapshot);
    renderGuests(snapshot);
    setStatus('online', '数据正常');
  } catch {
    setStatus('error', '读取失败');
  }
}

$('#guestSearch').addEventListener('input', () => { if (snapshot) renderGuests(snapshot); });
refresh();
window.setInterval(refresh, 10000);
