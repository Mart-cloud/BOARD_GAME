'use strict';

const realtime = globalThis.BoardGameRealtime;
const clock = realtime?.createServerClock();
const reconnectBackoff = realtime?.createReconnectBackoff(10000);
const pendingJoinCode = (new URLSearchParams(location.search).get('join') || '')
  .replace(/[^a-z0-9]/gi, '').toUpperCase().slice(0, 6);

const state = {
  socket: null,
  guest: null,
  config: null,
  snapshot: null,
  reconnectTimer: null,
  shouldReconnect: true,
  lastMessageAt: Number.NaN,
  promptKey: '',
  promptSelections: new Set(),
  action: null,
  resultShownFor: ''
};

const elements = Object.fromEntries([
  'connectionBadge', 'profileAvatar', 'profileName', 'landingScreen', 'createRoomButton',
  'maxPlayersSelect', 'roomScreen', 'roomPlayerGrid', 'copyRoomCode', 'roomHint', 'readyButton',
  'startButton', 'exitRoomButton', 'gameScreen', 'gameRoomCode', 'semesterLabel', 'phaseLabel',
  'countdownLabel', 'playerRing', 'drawPileCount', 'discardPileCount', 'turnNotice', 'openBookPool',
  'selfIdentity', 'equipmentZones', 'delayedZone', 'skillBar', 'studyButton', 'endActionButton',
  'handCards', 'handCountLabel', 'toastRegion', 'characterDialog', 'characterOptions', 'characterTimer',
  'actionDialog', 'actionDialogBody', 'promptDialog', 'promptDialogBody', 'rulesDialog', 'rulesButton',
  'logDialog', 'logButton', 'gameLog', 'endGameButton', 'resultDialog', 'resultDialogBody',
  'profileButton'
].map(id => [id, document.querySelector(`#${id}`)]));

const phaseNames = {
  characterSelection: '选择角色', preparation: '准备阶段', judgment: '判定阶段',
  draw: '摸牌阶段', action: '出牌阶段', discard: '弃牌阶段', finished: '毕业结算'
};
const slotNames = {
  dormitory: '宿舍', book: '书本', teachingBuilding: '教学楼', clothing: '衣服', transport: '交通工具'
};
const factionNames = { school: '校方阵营', truant: '逃课生阵营', grinder: '卷王' };
const activeSkills = {
  binbin: [{ id: 'help', name: '帮忙', hint: '令至多两名角色各摸1张牌' }],
  tutu: [{ id: 'dagiao', name: '打胶', hint: '红牌当胶丸，黑牌当点名' }],
  laozhuo: [{ id: 'hearthstone', name: '炉石', hint: '摸绩点上限张牌，再弃等量牌' }],
  xiaomei: [{ id: 'warmth', name: '送温暖', hint: '弃牌令一人摸牌或回复绩点' }],
  dage: [{ id: 'note', name: '传纸条', hint: '与一名角色交换手牌' }],
  laoban: [{ id: 'inspection', name: '查岗', hint: '展示目标随机手牌，黑色则弃置' }],
  baoan: [{ id: 'lock-door', name: '锁门', hint: '弃牌令一人跳过下次出牌阶段' }]
};

function escapeHtml(value) {
  return String(value ?? '')
    .replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;').replaceAll("'", '&#039;');
}

function avatarUrl(avatarId) {
  return `/assets/avatars/${encodeURIComponent(avatarId || 'cat')}.png`;
}

function toast(message, isError = false) {
  const item = document.createElement('div');
  item.className = `toast${isError ? ' is-error' : ''}`;
  item.textContent = message;
  elements.toastRegion.append(item);
  window.setTimeout(() => item.remove(), 3800);
}

function setConnected(connected, label = connected ? '已连接' : '连接中') {
  elements.connectionBadge.classList.toggle('is-online', connected);
  elements.connectionBadge.classList.toggle('is-offline', !connected);
  elements.connectionBadge.querySelector('span').textContent = label;
}

async function ensureIdentity() {
  const savedName = localStorage.getItem('boardGameName');
  if (!savedName) {
    location.replace('/?profile=1');
    return false;
  }
  const response = await fetch('/api/guest', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      token: localStorage.getItem('boardGameToken'),
      name: savedName,
      avatarId: localStorage.getItem('boardGameAvatar') || 'cat'
    })
  });
  if (!response.ok) throw new Error('无法读取玩家资料，请返回大厅重试。');
  state.guest = await response.json();
  localStorage.setItem('boardGameToken', state.guest.token);
  localStorage.setItem('boardGameName', state.guest.name);
  localStorage.setItem('boardGameAvatar', state.guest.avatarId);
  elements.profileName.textContent = state.guest.name;
  elements.profileAvatar.src = avatarUrl(state.guest.avatarId);
  return true;
}

function scheduleReconnect() {
  if (!state.shouldReconnect || state.reconnectTimer) return;
  const delay = reconnectBackoff?.nextDelay() ?? 1500;
  setConnected(false, `${Math.ceil(delay / 1000)} 秒后重连`);
  state.reconnectTimer = window.setTimeout(() => {
    state.reconnectTimer = null;
    connect();
  }, delay);
}

function connect() {
  if (!state.guest || [WebSocket.OPEN, WebSocket.CONNECTING].includes(state.socket?.readyState)) return;
  const protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
  const socket = new WebSocket(`${protocol}//${location.host}/games/jiji-kill/ws?token=${encodeURIComponent(state.guest.token)}`);
  state.socket = socket;
  setConnected(false);
  const connectTimeout = window.setTimeout(() => {
    if (state.socket === socket && socket.readyState === WebSocket.CONNECTING) socket.close();
  }, 8000);

  socket.addEventListener('open', () => {
    window.clearTimeout(connectTimeout);
    reconnectBackoff?.reset();
    setConnected(true);
    if (pendingJoinCode) send('join_room', { roomCode: pendingJoinCode });
  });
  socket.addEventListener('message', event => {
    state.lastMessageAt = performance.now();
    let message;
    try { message = JSON.parse(event.data); } catch { return; }
    clock?.synchronize(message.serverTimeUtc);
    handleMessage(message);
  });
  socket.addEventListener('close', () => {
    window.clearTimeout(connectTimeout);
    if (state.socket === socket) state.socket = null;
    setConnected(false, '已断开');
    scheduleReconnect();
  });
  socket.addEventListener('error', () => socket.close());
}

function send(type, payload = {}) {
  if (state.socket?.readyState !== WebSocket.OPEN) {
    toast('连接正在恢复，请稍后再试。', true);
    return false;
  }
  state.socket.send(JSON.stringify({ type, ...payload }));
  return true;
}

function handleMessage(message) {
  switch (message.type) {
    case 'hello':
      state.config = message.config;
      break;
    case 'room_created':
    case 'room_joined': {
      const code = message.roomCode;
      if (code) {
        localStorage.setItem('jijiKillLastRoom', code);
        history.replaceState(null, '', `/jiji-kill?join=${encodeURIComponent(code)}`);
      }
      break;
    }
    case 'room_exited':
      state.snapshot = null;
      history.replaceState(null, '', '/jiji-kill');
      render();
      break;
    case 'state':
      state.snapshot = message.state;
      if (message.notice) toast(message.notice);
      render();
      break;
    case 'error':
      toast(message.message || '操作未成功。', true);
      break;
  }
}

function showScreen(name) {
  elements.landingScreen.hidden = name !== 'landing';
  elements.roomScreen.hidden = name !== 'room';
  elements.gameScreen.hidden = name !== 'game';
}

function render() {
  const snapshot = state.snapshot;
  if (!snapshot?.room) {
    showScreen('landing');
    closeDialog(elements.characterDialog);
    closeDialog(elements.promptDialog);
    closeDialog(elements.resultDialog);
    return;
  }
  const { room, game } = snapshot;
  if (room.status !== 'playing') {
    showScreen('room');
    renderRoom(room, game);
    closeDialog(elements.characterDialog);
    closeDialog(elements.promptDialog);
    if (room.status === 'finished' && game) renderResult(room, game);
    else closeDialog(elements.resultDialog);
    return;
  }
  showScreen('game');
  closeDialog(elements.resultDialog);
  renderGame(room, game);
}

function renderRoom(room, game) {
  elements.copyRoomCode.textContent = room.code;
  const me = room.players.find(player => player.playerId === room.myPlayerId);
  elements.readyButton.textContent = me?.ready ? '取消准备' : room.status === 'finished' ? '准备下一局' : '准备';
  elements.readyButton.classList.toggle('primary-button', !me?.ready);
  elements.readyButton.classList.toggle('secondary-button', Boolean(me?.ready));
  elements.startButton.hidden = room.hostPlayerId !== room.myPlayerId;
  elements.startButton.disabled = !room.canStart;
  elements.startButton.textContent = room.status === 'finished' ? '开始下一局' : '开始分配身份';
  elements.roomHint.textContent = room.status === 'finished'
    ? '本局已经结束。全员重新准备后，房主可以开启一局全新的身份局。'
    : '邀请好友进入教室，全员准备后由房主开始。';

  const playersBySeat = new Map(room.players.map(player => [player.seatIndex, player]));
  elements.roomPlayerGrid.innerHTML = Array.from({ length: room.maxPlayers }, (_, seatIndex) => {
    const player = playersBySeat.get(seatIndex);
    if (!player) return `<article class="room-player is-empty"><span>空座位 ${seatIndex + 1}</span></article>`;
    return `<article class="room-player${player.playerId === room.myPlayerId ? ' is-me' : ''}">
      <div class="room-player-head">
        <img src="${avatarUrl(player.avatarId)}" alt="">
        <div><strong>${escapeHtml(player.name)}</strong><small>${player.isHost ? '房主 · ' : ''}${player.connected ? '在线' : '离线'}</small></div>
      </div>
      <span class="ready-state${player.ready ? ' is-ready' : ''}">${player.ready ? '已准备' : '未准备'}</span>
    </article>`;
  }).join('');
  if (game?.recentLog) renderLog(game.recentLog);
}

function renderGame(room, game) {
  if (!game) return;
  elements.gameRoomCode.textContent = room.code;
  elements.semesterLabel.textContent = `第 ${game.semester} 学期 · 第 ${game.week} 周`;
  elements.phaseLabel.textContent = phaseNames[game.phase] || game.phase;
  elements.drawPileCount.textContent = game.drawPileCount;
  elements.discardPileCount.textContent = game.discardPileCount;
  renderPlayers(room, game);
  renderCenter(room, game);
  renderSelf(room, game);
  renderHand(room, game);
  renderLog(game.recentLog || []);
  renderCharacterSelection(room, game);
  renderPrompt(room, game);
}

function renderPlayers(room, game) {
  const roomPlayers = new Map(room.players.map(player => [player.playerId, player]));
  const count = game.players.length;
  elements.playerRing.innerHTML = game.players.map((player, index) => {
    const platform = roomPlayers.get(player.playerId) || {};
    const points = Array.from({ length: Math.min(player.maxGpa, 8) }, (_, point) =>
      `<i class="gpa-point${point < player.gpa ? ' is-filled' : ''}"></i>`).join('');
    const equipmentCount = player.equipment?.length || 0;
    const delayedCount = player.delayedCards?.length || 0;
    const isPrompt = game.prompt?.playerId === player.playerId;
    return `<article class="table-player${player.playerId === game.currentPlayerId ? ' is-current' : ''}${isPrompt ? ' is-prompt' : ''}${!player.alive ? ' is-dead' : ''}" data-player-id="${escapeHtml(player.playerId)}" data-position="${index >= Math.ceil(count / 2) ? 'bottom' : 'top'}">
      <div class="player-avatar"><img src="${avatarUrl(platform.avatarId)}" alt=""><i class="online-dot${platform.connected ? '' : ' offline'}"></i></div>
      <div class="player-main">
        <div class="player-name-row"><strong>${escapeHtml(player.name)}</strong>${player.roleName ? `<span class="role-chip">${escapeHtml(player.roleName)}</span>` : ''}</div>
        <div class="character-name">${player.character ? `${escapeHtml(player.character.name)} · ${escapeHtml(player.character.archetype)}` : '选择角色中'}</div>
        <div class="gpa-track">${points}<span class="gpa-number">${player.gpa}/${player.maxGpa}</span></div>
      </div>
      <div class="player-stats"><span>手牌 ${player.handCount}</span><span>装备 ${equipmentCount}</span><span>待办 ${delayedCount}</span>${player.schoolBusCardCount ? `<span>校车 ${player.schoolBusCardCount}</span>` : ''}</div>
    </article>`;
  }).join('');
}

function renderCenter(room, game) {
  const current = game.players.find(player => player.playerId === game.currentPlayerId);
  const prompt = game.prompt;
  const vote = game.endVote;
  if (vote) {
    const approved = vote.approvedPlayerIds?.includes(room.myPlayerId);
    elements.turnNotice.innerHTML = `<p>结束投票进行中</p><strong>${approved ? '已同意，等待其他在线玩家' : '是否同意提前结束？'}</strong>
      ${approved ? '' : '<div class="vote-actions"><button data-vote="yes" class="small-button">同意</button><button data-vote="no" class="small-button danger">拒绝</button></div>'}`;
    elements.turnNotice.querySelector('[data-vote="yes"]')?.addEventListener('click', () => send('vote_end_game', { approve: true }));
    elements.turnNotice.querySelector('[data-vote="no"]')?.addEventListener('click', () => send('vote_end_game', { approve: false }));
  } else if (prompt) {
    const target = game.players.find(player => player.playerId === prompt.playerId);
    elements.turnNotice.innerHTML = `<p>${escapeHtml(target?.name || '玩家')}正在响应</p><strong>${escapeHtml(prompt.message)}</strong>`;
  } else {
    elements.turnNotice.innerHTML = `<p>${current ? `${escapeHtml(current.name)}的回合` : '牌局进行中'}</p><strong>${escapeHtml(phaseNames[game.phase] || game.phase)}</strong>`;
  }
  const pool = game.openBookPool || [];
  elements.openBookPool.hidden = pool.length === 0;
  elements.openBookPool.innerHTML = pool.map(card => cardHtml(card, true)).join('');
}

function renderSelf(room, game) {
  const me = game.players.find(player => player.playerId === room.myPlayerId);
  if (!me) return;
  elements.selfIdentity.innerHTML = `<span class="self-role">${escapeHtml(me.roleName || game.myRole || '隐藏身份')}</span>
    <h3>${escapeHtml(me.character?.name || '等待选择角色')}</h3>
    <p>${me.character ? `${escapeHtml(me.character.archetype)} · ${me.gpa}/${me.maxGpa} 绩点<br>${me.character.skills.map(escapeHtml).join('<br>')}` : '选择角色后获得初始绩点与专属技能。'}</p>`;

  const equipment = new Map((me.equipment || []).map(item => [item.slot, item.card]));
  elements.equipmentZones.innerHTML = Object.entries(slotNames).map(([slot, name]) => {
    const card = equipment.get(slot);
    return `<div class="equipment-slot" title="${escapeHtml(card?.description || '')}"><small>${name}</small><strong>${escapeHtml(card?.name || '空')}</strong></div>`;
  }).join('');
  elements.delayedZone.innerHTML = `<span>待办：</span>${(me.delayedCards || []).length
    ? me.delayedCards.map(card => `<span class="delayed-chip" title="${escapeHtml(card.description)}">${escapeHtml(card.name)}</span>`).join('')
    : '<span>暂无</span>'}`;

  const canAct = game.phase === 'action' && game.currentPlayerId === room.myPlayerId && !game.prompt;
  const skills = activeSkills[me.character?.id] || [];
  const hasSchoolBus = (me.equipment || []).some(item => item.card.kind === 'schoolBus');
  elements.skillBar.innerHTML = skills.map(skill => `<button class="skill-button" data-skill="${skill.id}" title="${escapeHtml(skill.hint)}"${canAct ? '' : ' disabled'}>${escapeHtml(skill.name)}</button>`).join('') +
    (hasSchoolBus ? `<button class="skill-button" data-school-bus title="暂存一张手牌"${canAct ? '' : ' disabled'}>校车存牌</button>` : '');
  elements.skillBar.querySelectorAll('[data-skill]').forEach(button => button.addEventListener('click', () => openSkillAction(button.dataset.skill)));
  elements.skillBar.querySelector('[data-school-bus]')?.addEventListener('click', openSchoolBusAction);
  elements.studyButton.disabled = !canAct || me.gpa <= 1;
  elements.endActionButton.disabled = !canAct;
}

function renderHand(room, game) {
  const canAct = game.phase === 'action' && game.currentPlayerId === room.myPlayerId && !game.prompt;
  elements.handCountLabel.textContent = `${game.myHand.length} 张`;
  elements.handCards.innerHTML = game.myHand.length
    ? game.myHand.map(card => cardHtml(card, false, canAct)).join('')
    : '<span class="empty-hand">没有手牌</span>';
  elements.handCards.querySelectorAll('[data-card-id]').forEach(button => button.addEventListener('click', () => {
    const card = game.myHand.find(candidate => candidate.id === button.dataset.cardId);
    if (card && canAct) openCardAction(card);
  }));
}

function cardHtml(card, mini = false, enabled = true) {
  const suitSymbols = { hearts: '♥', diamonds: '♦', clubs: '♣', spades: '♠' };
  return `<button type="button" class="game-card-item${mini ? ' mini-card' : ''}${card.isRed ? ' is-red' : ''}" data-card-id="${escapeHtml(card.id)}" data-category="${escapeHtml(card.category)}" title="${escapeHtml(card.description)}"${enabled ? '' : ' disabled'}>
    <span class="card-corner"><b>${escapeHtml(card.rank)}</b><b>${suitSymbols[card.suit] || ''}</b></span>
    <strong class="card-name">${escapeHtml(card.name)}</strong>
    <small class="card-description">${escapeHtml(card.description)}</small>
  </button>`;
}

function renderCharacterSelection(room, game) {
  if (game.phase !== 'characterSelection') {
    closeDialog(elements.characterDialog);
    return;
  }
  const me = game.players.find(player => player.playerId === room.myPlayerId);
  if (me?.character || !game.myCharacterOptions?.length) {
    closeDialog(elements.characterDialog);
    return;
  }
  elements.characterOptions.innerHTML = game.myCharacterOptions.map(character => `<button class="character-option" type="button" data-character-id="${escapeHtml(character.id)}">
    <span class="character-gpa">${character.initialGpa} 绩点</span><small>${escapeHtml(character.gender)} · ${escapeHtml(character.archetype)}</small>
    <h3>${escapeHtml(character.name)}</h3><ul>${character.skills.map(skill => `<li>${escapeHtml(skill)}</li>`).join('')}</ul>
  </button>`).join('');
  elements.characterOptions.querySelectorAll('[data-character-id]').forEach(button => button.addEventListener('click', () => {
    send('select_character', { characterId: button.dataset.characterId, expectedVersion: game.version });
    elements.characterOptions.querySelectorAll('button').forEach(item => { item.disabled = true; });
  }));
  showDialog(elements.characterDialog);
}

function renderPrompt(room, game) {
  const prompt = game.prompt;
  if (!prompt || prompt.playerId !== room.myPlayerId) {
    state.promptKey = '';
    state.promptSelections.clear();
    closeDialog(elements.promptDialog);
    return;
  }
  const key = `${game.version}:${prompt.kind}:${prompt.sourceCardId || ''}`;
  if (state.promptKey !== key) {
    state.promptKey = key;
    state.promptSelections.clear();
  }
  elements.promptDialogBody.innerHTML = promptBody(room, game, prompt);
  bindPromptActions(room, game, prompt);
  showDialog(elements.promptDialog);
}

function promptBody(room, game, prompt) {
  if (prompt.kind === 'drawChoice') {
    return `<p class="eyebrow">摸牌阶段</p><h2>要不要躺平？</h2><p class="prompt-message">${escapeHtml(prompt.message)}</p><div class="modal-actions"><button data-prompt-normal class="secondary-button">正常摸 2 张</button><button data-prompt-option="lying_flat" class="primary-button">发动躺平</button></div>`;
  }
  const candidates = promptCandidateCards(game, prompt);
  const cards = candidates.length ? `<div class="prompt-cards">${candidates.map(card => cardHtml(card, false, true)).join('')}</div>` : '<p class="modal-copy">你没有可用于本次响应的牌。</p>';
  const required = prompt.requiredCount || 1;
  let title = '需要你的响应';
  let actions = '';
  if (prompt.kind === 'attendance' || prompt.kind === 'duelAttendance') {
    title = '签到响应';
    actions = `<button data-prompt-pass class="ghost-button">放弃</button><button data-prompt-submit class="primary-button">打出 ${required} 张签到</button>`;
    if (prompt.kind === 'duelAttendance' && prompt.candidatePlayerIds?.length) {
      actions += '<button data-prompt-redirect class="secondary-button">发动玩粥转移</button>';
    }
  } else if (prompt.kind === 'rollCallAfterAttendance') {
    title = required === 2 ? '折叠椅强制命中' : '长杆晾衣架追刀';
    actions = `<button data-prompt-pass class="ghost-button">不发动</button><button data-prompt-submit class="primary-button">${required === 2 ? '弃 2 张强制命中' : '再次点名'}</button>`;
  } else if (prompt.kind === 'cheatSheetChoice') {
    title = '小抄';
    actions = '<button data-prompt-option="draw" class="ghost-button">令来源摸 1 张</button><button data-prompt-submit class="primary-button">弃 1 张手牌</button>';
  } else if (prompt.kind === 'confiscateChoice') {
    title = '学生会工作证';
    actions = '<button data-prompt-pass class="ghost-button">不发动</button><button data-prompt-submit class="primary-button">没收所选装备</button>';
  } else if (prompt.kind === 'comboChoice') {
    title = '阿强 · 连招';
    actions = '<button data-prompt-pass class="ghost-button">不发动</button><button data-prompt-submit class="primary-button">弃 1 张发动连招</button>';
  } else if (prompt.kind === 'dyingRescue') {
    title = '挂科边缘救援';
    actions = '<button data-prompt-pass class="ghost-button">放弃救援</button><button data-prompt-submit class="primary-button">使用所选牌救援</button>';
  } else if (prompt.kind === 'discard') {
    title = '选择弃牌';
    actions = `<button data-prompt-submit class="primary-button">弃置 ${required} 张</button>`;
  } else if (prompt.kind === 'openBookPick') {
    title = '开卷考选牌';
    actions = '<button data-prompt-submit class="primary-button">拿走所选牌</button>';
  } else if (prompt.kind === 'homeworkChoice') {
    title = '写作业';
    actions = '<button data-prompt-pass class="ghost-button">不写，损失绩点</button><button data-prompt-submit class="primary-button">弃 1 张完成作业</button>';
  } else if (prompt.kind === 'paperExchange') {
    title = '传纸条';
    actions = '<button data-prompt-submit class="primary-button">交换所选手牌</button>';
  }
  const redirectTargets = prompt.kind === 'duelAttendance' && prompt.candidatePlayerIds?.length
    ? `<div class="action-section"><h3>玩粥转移目标</h3><div class="target-list">${prompt.candidatePlayerIds.map(id => {
        const player = game.players.find(candidate => candidate.playerId === id);
        return `<button class="target-choice" data-redirect-target="${escapeHtml(id)}">${escapeHtml(player?.name || id)}</button>`;
      }).join('')}</div></div>` : '';
  return `<p class="eyebrow">RESPONSE REQUIRED</p><h2>${title}</h2><p class="prompt-message">${escapeHtml(prompt.message)}</p>${cards}${redirectTargets}<div class="modal-actions">${actions}</div>`;
}

function promptCandidateCards(game, prompt) {
  const ids = new Set(prompt.candidateCardIds || []);
  const me = game.players.find(player => player.playerId === prompt.playerId);
  const equipment = (me?.equipment || []).map(item => item.card);
  const target = game.players.find(player => player.playerId === prompt.targetPlayerId);
  const targetEquipment = prompt.kind === 'confiscateChoice' ? (target?.equipment || []).map(item => item.card) : [];
  return [...game.myHand, ...equipment, ...targetEquipment, ...(game.openBookPool || [])].filter(card => ids.has(card.id));
}

function bindPromptActions(room, game, prompt) {
  const body = elements.promptDialogBody;
  body.querySelectorAll('[data-card-id]').forEach(button => button.addEventListener('click', () => {
    const id = button.dataset.cardId;
    const max = prompt.kind === 'dyingRescue' ? Math.max(1, prompt.requiredCount || 1) : prompt.requiredCount || 1;
    if (state.promptSelections.has(id)) state.promptSelections.delete(id);
    else {
      if (state.promptSelections.size >= max) state.promptSelections.delete(state.promptSelections.values().next().value);
      state.promptSelections.add(id);
    }
    body.querySelectorAll('[data-card-id]').forEach(card => card.classList.toggle('is-selected', state.promptSelections.has(card.dataset.cardId)));
  }));
  let redirectTarget = '';
  body.querySelectorAll('[data-redirect-target]').forEach(button => button.addEventListener('click', () => {
    redirectTarget = button.dataset.redirectTarget;
    body.querySelectorAll('[data-redirect-target]').forEach(item => item.classList.toggle('is-selected', item === button));
  }));
  body.querySelector('[data-prompt-normal]')?.addEventListener('click', () => send('respond', { option: 'normal', expectedVersion: game.version }));
  body.querySelector('[data-prompt-option]')?.addEventListener('click', event => send('respond', { option: event.currentTarget.dataset.promptOption, expectedVersion: game.version }));
  body.querySelector('[data-prompt-pass]')?.addEventListener('click', () => send('respond', { option: 'pass', expectedVersion: game.version }));
  body.querySelector('[data-prompt-submit]')?.addEventListener('click', () => {
    const required = prompt.requiredCount || 1;
    if (state.promptSelections.size !== required && prompt.kind !== 'dyingRescue') {
      toast(`请选择 ${required} 张牌。`, true); return;
    }
    if (prompt.kind === 'dyingRescue' && state.promptSelections.size === 0) {
      toast('请选择胶丸或可用于校服自救的装备。', true); return;
    }
    const cardIds = [...state.promptSelections];
    const selected = promptCandidateCards(game, prompt).filter(card => state.promptSelections.has(card.id));
    const option = prompt.kind === 'homeworkChoice' ? 'complete'
      : prompt.kind === 'dyingRescue' && selected.some(card => card.category === 'equipment') ? 'uniform'
        : prompt.kind === 'cheatSheetChoice' ? 'discard'
          : prompt.kind === 'confiscateChoice' ? 'confiscate'
          : prompt.kind === 'comboChoice' ? 'combo'
            : prompt.kind === 'rollCallAfterAttendance' ? (required === 2 ? 'force_hit' : 'follow_up')
        : undefined;
    send('respond', { cardIds, option, expectedVersion: game.version });
  });
  body.querySelector('[data-prompt-redirect]')?.addEventListener('click', () => {
    if (!redirectTarget || state.promptSelections.size !== 1) {
      toast('请选择 1 张弃牌和新的上课目标。', true); return;
    }
    send('respond', { cardIds: [...state.promptSelections], option: 'redirect', targetPlayerId: redirectTarget, expectedVersion: game.version });
  });
}

function openCardAction(card) {
  if (card.kind === 'attendance') {
    toast('签到只能在点名、上课或检查响应时打出。', true);
    return;
  }
  const { room, game } = state.snapshot;
  const targeting = cardTargeting(card, room, game);
  state.action = { type: 'card', card, selectedTargets: new Set(), selectedCards: new Set(), targeting };
  const me = game.players.find(player => player.playerId === room.myPlayerId);
  const xueba = me?.character?.id === 'xueba' && card.kind === 'rollCall';
  const laohou = me?.character?.id === 'laohou' && ['knowledge', 'delayedKnowledge'].includes(card.category);
  elements.actionDialogBody.innerHTML = `<p class="eyebrow">PLAY CARD</p><h2>使用${escapeHtml(card.name)}</h2>
    <div class="action-card-preview">${cardHtml(card, false, false)}<p class="modal-copy">${escapeHtml(card.description)}</p></div>
    ${targeting.max ? `<div class="action-section"><h3>选择目标（${targeting.min === targeting.max ? targeting.min : `${targeting.min}–${targeting.max}`} 名）</h3><div class="target-list">${targeting.players.map(player => `<button class="target-choice" data-target-id="${escapeHtml(player.playerId)}">${escapeHtml(player.name)} · ${player.gpa}绩点</button>`).join('')}</div></div>` : ''}
    ${xueba ? `<div class="action-section"><label class="checkbox-row"><input id="unavoidableOption" type="checkbox">发动“刷题”，弃1张黑色手牌令点名不可被签到响应</label><div id="xuebaPayments" class="payment-list" hidden>${game.myHand.filter(candidate => candidate.id !== card.id && !candidate.isRed).map(candidate => `<button class="payment-choice" data-payment-id="${candidate.id}">${escapeHtml(candidate.name)} · ${escapeHtml(candidate.suitName)}${candidate.rank}</button>`).join('')}</div></div>` : ''}
    ${laohou ? '<div class="action-section"><h3>“骚气”收益</h3><label class="radio-row"><input type="radio" name="laohouOption" value="draw" checked>摸1张牌</label><label class="radio-row"><input type="radio" name="laohouOption" value="hand_limit">本回合手牌上限+1</label></div>' : ''}
    <div class="modal-actions"><button data-action-cancel class="ghost-button">取消</button><button data-action-confirm class="primary-button">确认使用</button></div>`;
  bindActionSelection(targeting.max, 1);
  const checkbox = elements.actionDialogBody.querySelector('#unavoidableOption');
  checkbox?.addEventListener('change', () => { elements.actionDialogBody.querySelector('#xuebaPayments').hidden = !checkbox.checked; });
  elements.actionDialogBody.querySelector('[data-action-cancel]').addEventListener('click', () => closeDialog(elements.actionDialog));
  elements.actionDialogBody.querySelector('[data-action-confirm]').addEventListener('click', () => {
    const action = state.action;
    if (action.selectedTargets.size < targeting.min || action.selectedTargets.size > targeting.max) {
      toast(`请选择 ${targeting.min === targeting.max ? targeting.min : `${targeting.min}–${targeting.max}`} 名目标。`, true); return;
    }
    const useUnavoidable = Boolean(checkbox?.checked);
    if (useUnavoidable && action.selectedCards.size !== 1) { toast('发动刷题需要选择1张黑色手牌。', true); return; }
    const laohouOption = elements.actionDialogBody.querySelector('input[name="laohouOption"]:checked')?.value;
    send('play_card', {
      cardId: card.id,
      targetPlayerIds: [...action.selectedTargets],
      paymentCardIds: [...action.selectedCards],
      option: useUnavoidable ? 'unavoidable' : laohouOption,
      expectedVersion: game.version
    });
    closeDialog(elements.actionDialog);
  });
  showDialog(elements.actionDialog);
}

function cardTargeting(card, room, game) {
  const me = game.players.find(player => player.playerId === room.myPlayerId);
  const alive = game.players.filter(player => player.alive);
  const others = alive.filter(player => player.playerId !== room.myPlayerId);
  if (card.kind === 'rollCall') {
    const balcony = me?.equipment?.some(item => item.card.kind === 'balcony');
    return { min: 1, max: balcony ? 3 : 1, players: others };
  }
  if (['class', 'surpriseInspection', 'broadcastExercise'].includes(card.kind))
    return { min: 1, max: 1, players: others };
  if (['earlyClass', 'finalExam', 'failureWarning', 'homework'].includes(card.kind))
    return { min: 1, max: 1, players: alive };
  return { min: 0, max: 0, players: [] };
}

function bindActionSelection(maxTargets, maxCards) {
  const body = elements.actionDialogBody;
  body.querySelectorAll('[data-target-id]').forEach(button => button.addEventListener('click', () => {
    const id = button.dataset.targetId;
    if (state.action.selectedTargets.has(id)) state.action.selectedTargets.delete(id);
    else {
      if (state.action.selectedTargets.size >= maxTargets) state.action.selectedTargets.delete(state.action.selectedTargets.values().next().value);
      state.action.selectedTargets.add(id);
    }
    body.querySelectorAll('[data-target-id]').forEach(item => item.classList.toggle('is-selected', state.action.selectedTargets.has(item.dataset.targetId)));
  }));
  body.querySelectorAll('[data-payment-id]').forEach(button => button.addEventListener('click', () => {
    const id = button.dataset.paymentId;
    if (state.action.selectedCards.has(id)) state.action.selectedCards.delete(id);
    else {
      if (state.action.selectedCards.size >= maxCards) state.action.selectedCards.delete(state.action.selectedCards.values().next().value);
      state.action.selectedCards.add(id);
    }
    body.querySelectorAll('[data-payment-id]').forEach(item => item.classList.toggle('is-selected', state.action.selectedCards.has(item.dataset.paymentId)));
  }));
}

function openSkillAction(skillId) {
  const { room, game } = state.snapshot;
  const me = game.players.find(player => player.playerId === room.myPlayerId);
  const others = game.players.filter(player => player.alive && player.playerId !== room.myPlayerId);
  const all = game.players.filter(player => player.alive);
  const skill = (activeSkills[me.character?.id] || []).find(candidate => candidate.id === skillId);
  const settings = {
    help: { targets: all, min: 1, max: 2, cards: 0 },
    dagiao: { targets: others, min: 0, max: 1, cards: 1, option: 'conversion' },
    hearthstone: { targets: [], min: 0, max: 0, cards: 0 },
    warmth: { targets: all, min: 1, max: 1, cards: 1, option: 'warmth' },
    note: { targets: others.filter(player => player.handCount > 0), min: 1, max: 1, cards: 1 },
    inspection: { targets: others.filter(player => player.handCount > 0), min: 1, max: 1, cards: 0 },
    'lock-door': { targets: others, min: 1, max: 1, cards: 1 }
  }[skillId];
  if (!settings) return;
  state.action = { type: 'skill', skillId, selectedTargets: new Set(), selectedCards: new Set() };
  elements.actionDialogBody.innerHTML = `<p class="eyebrow">CHARACTER SKILL</p><h2>${escapeHtml(skill?.name || skillId)}</h2><p class="modal-copy">${escapeHtml(skill?.hint || '')}</p>
    ${settings.max ? `<div class="action-section"><h3>选择目标</h3><div class="target-list">${settings.targets.map(player => `<button class="target-choice" data-target-id="${player.playerId}">${escapeHtml(player.name)}</button>`).join('')}</div></div>` : ''}
    ${settings.cards ? `<div class="action-section"><h3>选择 ${settings.cards} 张手牌</h3><div class="payment-list">${game.myHand.map(card => `<button class="payment-choice" data-payment-id="${card.id}">${escapeHtml(card.name)} · ${escapeHtml(card.suitName)}${card.rank}</button>`).join('')}</div></div>` : ''}
    ${settings.option === 'conversion' ? '<div class="action-section"><label class="radio-row"><input type="radio" name="skillOption" value="capsule" checked>红牌当胶丸</label><label class="radio-row"><input type="radio" name="skillOption" value="roll_call">黑牌当点名</label></div>' : ''}
    ${settings.option === 'warmth' ? '<div class="action-section"><label class="radio-row"><input type="radio" name="skillOption" value="draw" checked>目标摸2张</label><label class="radio-row"><input type="radio" name="skillOption" value="heal">目标回复1绩点</label></div>' : ''}
    <div class="modal-actions"><button data-action-cancel class="ghost-button">取消</button><button data-action-confirm class="primary-button">发动技能</button></div>`;
  bindActionSelection(settings.max, settings.cards);
  elements.actionDialogBody.querySelector('[data-action-cancel]').addEventListener('click', () => closeDialog(elements.actionDialog));
  elements.actionDialogBody.querySelector('[data-action-confirm]').addEventListener('click', () => {
    const action = state.action;
    if (action.selectedTargets.size < settings.min || action.selectedTargets.size > settings.max || action.selectedCards.size !== settings.cards) {
      toast('目标或手牌选择数量不正确。', true); return;
    }
    const option = elements.actionDialogBody.querySelector('input[name="skillOption"]:checked')?.value;
    if (skillId === 'dagiao') {
      const card = game.myHand.find(candidate => action.selectedCards.has(candidate.id));
      if (option === 'capsule' && card && !card.isRed) { toast('胶丸转化需要红色手牌。', true); return; }
      if (option === 'roll_call' && card?.isRed) { toast('点名转化需要黑色手牌。', true); return; }
      if (option === 'roll_call' && action.selectedTargets.size !== 1) { toast('转化点名需要选择1名目标。', true); return; }
      if (option === 'capsule') action.selectedTargets.clear();
    }
    send('activate_skill', { skillId, targetPlayerIds: [...action.selectedTargets], cardIds: [...action.selectedCards], option, expectedVersion: game.version });
    closeDialog(elements.actionDialog);
  });
  showDialog(elements.actionDialog);
}

function openSchoolBusAction() {
  const { game } = state.snapshot;
  if (!game.myHand.length) { toast('没有可存入校车的手牌。', true); return; }
  state.action = { selectedCards: new Set() };
  elements.actionDialogBody.innerHTML = `<p class="eyebrow">SCHOOL BUS</p><h2>校车暂存</h2><p class="modal-copy">选择1张手牌放在校车上，结束阶段移回手牌。</p><div class="payment-list">${game.myHand.map(card => `<button class="payment-choice" data-payment-id="${card.id}">${escapeHtml(card.name)} · ${escapeHtml(card.suitName)}${card.rank}</button>`).join('')}</div><div class="modal-actions"><button data-action-cancel class="ghost-button">取消</button><button data-action-confirm class="primary-button">存入校车</button></div>`;
  bindActionSelection(0, 1);
  elements.actionDialogBody.querySelector('[data-action-cancel]').addEventListener('click', () => closeDialog(elements.actionDialog));
  elements.actionDialogBody.querySelector('[data-action-confirm]').addEventListener('click', () => {
    if (state.action.selectedCards.size !== 1) { toast('请选择1张手牌。', true); return; }
    send('store_school_bus', { cardId: [...state.action.selectedCards][0], expectedVersion: game.version });
    closeDialog(elements.actionDialog);
  });
  showDialog(elements.actionDialog);
}

function renderLog(entries) {
  elements.gameLog.innerHTML = entries.length
    ? entries.slice().reverse().map(entry => `<li>${escapeHtml(entry)}</li>`).join('')
    : '<li>还没有牌局记录。</li>';
}

function renderResult(room, game) {
  if (elements.resultDialog.open || state.resultShownFor === game.matchId) return;
  state.resultShownFor = game.matchId;
  const faction = game.winner?.faction;
  const title = game.endedByVote ? '牌局提前结束' : `${factionNames[faction] || '毕业阵营'}获胜`;
  const reason = game.endedByVote ? '在线玩家一致同意结束本局。' : game.winner?.reason || '本局已经结算。';
  elements.resultDialogBody.innerHTML = `<div class="result-seal">毕业</div><p class="eyebrow">GAME FINISHED</p><h2>${escapeHtml(title)}</h2><p>${escapeHtml(reason)}</p><div class="modal-actions"><button data-result-close class="ghost-button">查看房间</button><button data-result-ready class="primary-button">准备下一局</button></div>`;
  elements.resultDialogBody.querySelector('[data-result-close]').addEventListener('click', () => closeDialog(elements.resultDialog));
  elements.resultDialogBody.querySelector('[data-result-ready]').addEventListener('click', () => {
    send('set_ready', { ready: true }); closeDialog(elements.resultDialog);
  });
  showDialog(elements.resultDialog);
}

function showDialog(dialog) {
  if (!dialog.open) dialog.showModal();
}

function closeDialog(dialog) {
  if (dialog.open) dialog.close();
}

function updateCountdown() {
  const game = state.snapshot?.game;
  const deadline = game?.actionDeadlineUtc ? new Date(game.actionDeadlineUtc).getTime() : Number.NaN;
  if (!Number.isFinite(deadline)) {
    elements.countdownLabel.textContent = '--';
    elements.characterTimer.textContent = '--';
    return;
  }
  const remaining = Math.max(0, Math.ceil((deadline - (clock?.now() ?? Date.now())) / 1000));
  elements.countdownLabel.textContent = remaining;
  elements.characterTimer.textContent = remaining;
  elements.countdownLabel.classList.toggle('is-urgent', remaining <= 10);
}

elements.createRoomButton.addEventListener('click', () => {
  elements.createRoomButton.disabled = true;
  if (!send('create_room', { maxPlayers: Number(elements.maxPlayersSelect.value) })) elements.createRoomButton.disabled = false;
  window.setTimeout(() => { elements.createRoomButton.disabled = false; }, 1500);
});
elements.readyButton.addEventListener('click', () => {
  const room = state.snapshot?.room;
  const me = room?.players.find(player => player.playerId === room.myPlayerId);
  if (me) send('set_ready', { ready: !me.ready });
});
elements.startButton.addEventListener('click', () => send('start_game'));
elements.exitRoomButton.addEventListener('click', () => send('exit_room'));
elements.copyRoomCode.addEventListener('click', copyRoomCode);
elements.gameRoomCode.addEventListener('click', copyRoomCode);
elements.studyButton.addEventListener('click', () => {
  const game = state.snapshot?.game;
  if (game && window.confirm('消耗 1 点绩点并摸 2 张牌？绩点为 1 时不能使用。'))
    send('study_overnight', { expectedVersion: game.version });
});
elements.endActionButton.addEventListener('click', () => {
  const game = state.snapshot?.game;
  if (game) send('end_action', { expectedVersion: game.version });
});
elements.endGameButton.addEventListener('click', () => {
  if (window.confirm('发起全员结束投票？所有当前在线玩家同意后牌局才会结束。')) send('request_end_game');
});
elements.rulesButton.addEventListener('click', () => showDialog(elements.rulesDialog));
elements.logButton.addEventListener('click', () => showDialog(elements.logDialog));
elements.profileButton.addEventListener('click', () => location.assign('/?profile=1'));
elements.characterDialog.addEventListener('cancel', event => event.preventDefault());
elements.promptDialog.addEventListener('cancel', event => event.preventDefault());
elements.resultDialog.addEventListener('cancel', event => event.preventDefault());

async function copyRoomCode() {
  const code = state.snapshot?.room?.code;
  if (!code) return;
  try { await navigator.clipboard.writeText(code); toast(`房间码 ${code} 已复制。`); }
  catch { toast(`房间码：${code}`); }
}

async function bootstrap() {
  try {
    if (!await ensureIdentity()) return;
    connect();
    realtime?.installConnectionRecovery({
      isConnected: () => state.socket?.readyState === WebSocket.OPEN,
      connect,
      synchronize: () => send('ping'),
      heartbeat: () => {
        if (realtime.isConnectionStale(state.lastMessageAt)) state.socket?.close();
        else send('ping');
      },
      heartbeatMilliseconds: 15000
    });
    window.setInterval(updateCountdown, 250);
  } catch (error) {
    toast(error.message, true);
  }
}

bootstrap();
