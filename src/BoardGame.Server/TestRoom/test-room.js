'use strict';

(() => {
  const controller = {
    state: null,
    viewerPlayerId: null,
    deliver: null,
    notify: null,
    describeEvent: null,
    previewDirectionChange: null,
    previewUnoDeclaration: null,
    previewCardDraw: null,
    previewSplitCardDraw: null,
    followTurn: true,
    globalMessages: [],
    playerMessages: {}
  };

  const cardLabels = {
    number: '数字牌',
    skip: '禁止',
    reverse: '反转',
    drawTwo: '+2',
    wild: '万能牌',
    wildDrawFour: '+4'
  };
  const colorLabels = { red: '红', yellow: '黄', green: '绿', blue: '蓝' };

  function cardName(card) {
    const color = card.color ? colorLabels[card.color] : '';
    const value = card.kind === 'number' ? card.number : cardLabels[card.kind];
    return `${color}${value}`;
  }

  async function request(path, body = null, followTurn = true, deliverState = true) {
    const previousCurrentPlayerId = controller.state?.currentPlayerId;
    const viewingPlayerId = controller.viewerPlayerId;
    const response = await fetch(`/test_room/api/${path}`, {
      method: body === null ? 'GET' : 'POST',
      headers: body === null ? undefined : { 'Content-Type': 'application/json' },
      body: body === null ? undefined : JSON.stringify(body),
      cache: 'no-store'
    });
    if (!response.ok) throw new Error(`测试接口返回 ${response.status}`);
    const result = await response.json();
    const publicEvents = (result.publicEvents || []).filter(eventName => !eventName.startsWith('test_'));
    const privateEvents = Object.fromEntries(
      Object.entries(result.privateEvents || {})
        .map(([playerId, events]) => [playerId, events.filter(eventName => !eventName.startsWith('test_'))])
        .filter(([, events]) => events.length));
    const actingPlayerId = body?.playerId || body?.challengerPlayerId || body?.senderPlayerId || viewingPlayerId;
    if (path === 'reset') {
      controller.globalMessages = [];
      controller.playerMessages = {};
    } else {
      recordMessages(result.state.players, actingPlayerId, publicEvents, privateEvents);
    }
    controller.state = result.state;
    if (!controller.viewerPlayerId || !controller.state.players.some(player => player.playerId === controller.viewerPlayerId)) {
      controller.viewerPlayerId = controller.state.currentPlayerId;
    } else if (followTurn && controller.followTurn && controller.viewerPlayerId === previousCurrentPlayerId) {
      controller.viewerPlayerId = controller.state.currentPlayerId;
    }
    renderController();
    const visiblePlayerId = viewingPlayerId || controller.viewerPlayerId;
    const visibleEvents = [...publicEvents, ...(privateEvents[visiblePlayerId] || [])];
    if (deliverState) deliverSnapshot(visibleEvents);
    if (!result.success) controller.notify?.(result.message || '测试操作失败。', true);
    return result;
  }

  function selectedViewer() {
    return controller.state.players.find(player => player.playerId === controller.viewerPlayerId)
      || controller.state.players.find(player => player.playerId === controller.state.currentPlayerId)
      || controller.state.players[0];
  }

  function roomSnapshot() {
    const state = controller.state;
    const viewer = selectedViewer();
    const hostPlayerId = state.players[0].playerId;
    return {
      code: 'TEST',
      status: state.status,
      maxPlayers: state.players.length,
      hostPlayerId,
      myPlayerId: viewer.playerId,
      players: state.players.map(player => ({
        playerId: player.playerId,
        name: player.name,
        avatarId: player.avatarId,
        ready: false,
        connected: true,
        isHost: player.playerId === hostPlayerId,
        seatIndex: player.seatIndex
      })),
      game: {
        matchId: state.matchId,
        version: state.version,
        turnSequence: state.turnSequence,
        shuffleCount: state.shuffleCount,
        lastPlayedByPlayerId: state.lastPlayedByPlayerId,
        status: state.status,
        currentPlayerId: state.currentPlayerId,
        currentPlayerName: state.currentPlayerName,
        direction: state.direction,
        activeColor: state.activeColor,
        topCard: state.topCard,
        drawPileCount: state.drawPileCount,
        pendingDrawCount: state.pendingDrawCount,
        mustPlayAfterPenalty: state.mustPlayAfterPenalty,
        hasDrawnThisTurn: state.hasDrawnThisTurn,
        playableCardIds: viewer.playerId === state.currentPlayerId ? state.playableCardIds : [],
        unoChallengeTargetPlayerIds: state.unoChallengeTargetPlayerIds,
        unoAnnouncementMilliseconds: state.unoAnnouncementMilliseconds,
        turnSeconds: state.turnSeconds,
        turnStartsUtc: state.turnStartsUtc,
        turnDeadlineUtc: state.turnDeadlineUtc,
        winnerId: state.winnerId,
        endReason: state.endReason,
        endVote: state.endVote,
        endRequestCooldownUntilUtc: state.endRequestCooldownUntilUtc?.[viewer.playerId] || null,
        players: state.players.map(player => ({
          playerId: player.playerId,
          name: player.name,
          avatarId: player.avatarId,
          handCount: player.hand.length,
          connected: true,
          isCurrent: player.playerId === state.currentPlayerId,
          seatIndex: player.seatIndex
        })),
        myHand: viewer.hand
      }
    };
  }

  function deliverSnapshot(events = []) {
    if (!controller.state || !controller.deliver) return;
    controller.deliver({ type: 'room.snapshot', payload: roomSnapshot(), events });
  }

  function cardSpec() {
    const kind = document.querySelector('#testCardKind').value;
    return {
      kind,
      color: kind === 'wild' || kind === 'wildDrawFour'
        ? null
        : document.querySelector('#testCardColor').value,
      number: kind === 'number' ? Number(document.querySelector('#testCardNumber').value) : null
    };
  }

  function playerOptions(select, preferredValue) {
    const previous = select.value;
    select.replaceChildren();
    controller.state.players.forEach(player => {
      const option = document.createElement('option');
      option.value = player.playerId;
      option.textContent = `${player.name} · ${player.hand.length} 张`;
      select.append(option);
    });
    const desired = preferredValue || previous;
    select.value = controller.state.players.some(player => player.playerId === desired)
      ? desired
      : controller.state.players[0].playerId;
  }

  function renderController() {
    if (!controller.state || !document.querySelector('#testConsolePanel')) return;
    document.querySelector('#testPlayerCount').value = String(controller.state.players.length);
    document.querySelector('#testMatchState').textContent =
      `${controller.state.players.length} 人 · 版本 ${controller.state.version}`;
    playerOptions(document.querySelector('#testViewerPlayer'), controller.viewerPlayerId);
    playerOptions(document.querySelector('#testTargetPlayer'));
    playerOptions(document.querySelector('#testTurnPlayer'), controller.state.currentPlayerId);
    playerOptions(document.querySelector('#testDrawEffectPlayer'), controller.state.currentPlayerId);
    document.querySelector('#testFollowTurn').checked = controller.followTurn;

    const targetId = document.querySelector('#testTargetPlayer').value;
    const target = controller.state.players.find(player => player.playerId === targetId);
    const removeSelect = document.querySelector('#testRemoveCard');
    const previousCard = removeSelect.value;
    removeSelect.replaceChildren();
    (target?.hand || []).forEach(card => {
      const option = document.createElement('option');
      option.value = card.id;
      option.textContent = cardName(card);
      removeSelect.append(option);
    });
    if ([...removeSelect.options].some(option => option.value === previousCard)) removeSelect.value = previousCard;
    document.querySelector('#testRemoveButton').disabled = removeSelect.options.length === 0;

    const queue = document.querySelector('#testDrawQueue');
    queue.replaceChildren();
    if (!controller.state.queuedDrawCards.length) {
      queue.textContent = '后续使用随机牌堆';
    } else {
      controller.state.queuedDrawCards.forEach((card, index) => {
        const item = document.createElement('span');
        item.textContent = `${index + 1}. ${cardName(card)}`;
        queue.append(item);
      });
    }
    renderMessageLogs();
  }

  function eventText(eventName) {
    return controller.describeEvent?.(eventName) || eventName;
  }

  function playerName(playerId) {
    return controller.state.players.find(player => player.playerId === playerId)?.name || playerId || '系统';
  }

  function messageEntries(events, actingPlayerId, scope, occurredAt) {
    return events.map(eventName => ({ eventName, actingPlayerId, scope, occurredAt }));
  }

  function recordMessages(players, actingPlayerId, publicEvents, privateEvents) {
    const occurredAt = new Date();
    const globalEntries = messageEntries(publicEvents, actingPlayerId, 'global', occurredAt);
    controller.globalMessages = [...globalEntries, ...controller.globalMessages].slice(0, 100);
    players.forEach(player => {
      const personalEntries = messageEntries(
        privateEvents[player.playerId] || [],
        actingPlayerId,
        'private',
        occurredAt);
      const existing = controller.playerMessages[player.playerId] || [];
      controller.playerMessages[player.playerId] = [
        ...globalEntries,
        ...personalEntries,
        ...existing
      ].slice(0, 100);
    });
  }

  function recordSocialInteraction(interaction) {
    const action = {
      egg: '砸了一个鸡蛋',
      tomato: '扔了一个番茄',
      rose: '献上了一朵玫瑰'
    }[interaction.kind] || '发起了互动';
    const entry = {
      eventName: `social_${interaction.kind}`,
      actingPlayerId: interaction.senderPlayerId,
      scope: 'global',
      occurredAt: new Date(),
      messageText: `向 ${interaction.targetName}${action}。`
    };
    controller.globalMessages = [entry, ...controller.globalMessages].slice(0, 100);
    controller.state.players.forEach(player => {
      controller.playerMessages[player.playerId] = [
        entry,
        ...(controller.playerMessages[player.playerId] || [])
      ].slice(0, 100);
    });
    renderMessageLogs();
  }

  function renderMessageList(container, messages, showScope) {
    container.replaceChildren();
    if (!messages.length) {
      const empty = document.createElement('p');
      empty.className = 'test-message-empty';
      empty.textContent = '暂无消息记录';
      container.append(empty);
      return;
    }

    messages.forEach(entry => {
      const item = document.createElement('article');
      item.className = `test-message-item is-${entry.scope}`;
      const heading = document.createElement('header');
      const meta = document.createElement('span');
      meta.textContent = `${entry.occurredAt.toLocaleTimeString('zh-CN', { hour12: false })} · ${playerName(entry.actingPlayerId)}`;
      heading.append(meta);
      if (showScope) {
        const scope = document.createElement('strong');
        scope.textContent = entry.scope === 'private' ? '仅此玩家' : '全局';
        heading.append(scope);
      }
      const message = document.createElement('p');
      message.textContent = entry.messageText || eventText(entry.eventName);
      item.append(heading, message);
      container.append(item);
    });
  }

  function renderMessageLogs() {
    const viewerId = controller.viewerPlayerId;
    const playerTitle = document.querySelector('#testCurrentMessagesTitle');
    const playerLog = document.querySelector('#testCurrentMessageLog');
    const globalLog = document.querySelector('#testGlobalMessageLog');
    if (!playerTitle || !playerLog || !globalLog) return;
    playerTitle.textContent = `当前玩家收到的消息 · ${playerName(viewerId)}`;
    renderMessageList(playerLog, controller.playerMessages[viewerId] || [], true);
    renderMessageList(globalLog, controller.globalMessages, false);
  }

  function createController() {
    const toggle = document.createElement('button');
    toggle.id = 'testConsoleToggle';
    toggle.className = 'test-console-toggle';
    toggle.type = 'button';
    toggle.textContent = '测试控制';

    const panel = document.createElement('aside');
    panel.id = 'testConsolePanel';
    panel.className = 'test-console-panel';
    panel.setAttribute('aria-label', '本地测试控制台');
    panel.innerHTML = `
      <header class="test-console-header">
        <div><small>LOCAL TEST HARNESS</small><strong>牌局控制台</strong></div>
        <button id="testConsoleClose" type="button" title="收起控制台" aria-label="收起控制台">×</button>
      </header>
      <section>
        <div class="test-section-title"><strong>牌桌</strong><span id="testMatchState"></span></div>
        <label><span>玩家人数</span><select id="testPlayerCount"></select></label>
        <button id="testResetButton" class="test-primary" type="button">重新发牌</button>
        <label><span>查看与控制玩家</span><select id="testViewerPlayer"></select></label>
        <label class="test-check"><input id="testFollowTurn" type="checkbox" checked><span>出牌后自动跟随当前回合</span></label>
      </section>
      <section>
        <div class="test-section-title"><strong>造牌器</strong><span>只修改测试牌局</span></div>
        <div class="test-grid">
          <label><span>牌型</span><select id="testCardKind"><option value="number">数字牌</option><option value="skip">禁止</option><option value="reverse">反转</option><option value="drawTwo">+2</option><option value="wild">万能牌</option><option value="wildDrawFour">+4</option></select></label>
          <label><span>颜色</span><select id="testCardColor"><option value="red">红</option><option value="yellow">黄</option><option value="green">绿</option><option value="blue">蓝</option></select></label>
          <label><span>数字</span><input id="testCardNumber" type="number" min="0" max="9" value="5"></label>
          <label><span>数量</span><input id="testCardCount" type="number" min="1" max="20" value="1"></label>
        </div>
        <label><span>目标玩家</span><select id="testTargetPlayer"></select></label>
        <div class="test-command-grid">
          <button id="testQueueButton" class="test-primary" type="button">安排后续摸牌</button>
          <button id="testAddButton" type="button">加入目标手牌</button>
          <button id="testTopButton" type="button">设为弃牌顶牌</button>
          <button id="testClearQueueButton" type="button">清空摸牌队列</button>
        </div>
        <label><span>移除目标手牌</span><select id="testRemoveCard"></select></label>
        <button id="testRemoveButton" class="test-danger" type="button">移除所选手牌</button>
        <div id="testDrawQueue" class="test-draw-queue"></div>
      </section>
      <section>
        <div class="test-section-title"><strong>回合</strong><span>强制切换会清除待处理状态</span></div>
        <label><span>当前回合玩家</span><select id="testTurnPlayer"></select></label>
        <button id="testTurnButton" type="button">切换回合</button>
        <div class="test-command-grid">
          <button id="testNormalCountdown" type="button">预览普通呼吸</button>
          <button id="testCriticalCountdown" class="test-danger" type="button">预览最后 3 秒</button>
          <button id="testReversePreview" type="button">预览反转动画</button>
          <button id="testUnoPreview" type="button">预览喊 UNO</button>
        </div>
        <label><span>摸牌特效玩家</span><select id="testDrawEffectPlayer"></select></label>
        <label><span>获得牌数</span><input id="testDrawEffectCount" type="number" min="1" max="40" value="4"></label>
        <div class="test-command-grid">
          <button id="testDrawPreview" type="button">预览普通摸牌</button>
          <button id="testPenaltyDrawPreview" class="test-danger" type="button">预览罚牌</button>
        </div>
        <div class="test-grid">
          <label><span>洗牌前摸牌</span><input id="testBeforeShuffleDrawCount" type="number" min="0" max="40" value="4"></label>
          <label><span>洗牌后摸牌</span><input id="testAfterShuffleDrawCount" type="number" min="0" max="40" value="8"></label>
        </div>
        <button id="testSplitDrawPreview" class="test-danger" type="button">预览分段罚牌与洗牌</button>
      </section>
      <section>
        <div class="test-section-title"><strong id="testCurrentMessagesTitle">当前玩家收到的消息</strong><button id="testClearCurrentMessages" class="test-inline-button" type="button">清空</button></div>
        <div id="testCurrentMessageLog" class="test-message-log"></div>
      </section>
      <section>
        <div class="test-section-title"><strong>全局玩家收到的消息</strong><button id="testClearGlobalMessages" class="test-inline-button" type="button">清空</button></div>
        <div id="testGlobalMessageLog" class="test-message-log"></div>
      </section>`;

    document.body.append(toggle, panel);
    for (let count = 2; count <= 10; count += 1) {
      const option = document.createElement('option');
      option.value = String(count);
      option.textContent = `${count} 人`;
      document.querySelector('#testPlayerCount').append(option);
    }

    const setPanelOpen = open => {
      panel.classList.toggle('is-open', open);
      toggle.classList.toggle('is-hidden', open);
      document.body.classList.toggle('test-console-open', open);
    };
    toggle.addEventListener('click', () => setPanelOpen(true));
    document.querySelector('#testConsoleClose').addEventListener('click', () => setPanelOpen(false));
    document.querySelector('#testResetButton').addEventListener('click', () => request('reset', {
      playerCount: Number(document.querySelector('#testPlayerCount').value)
    }));
    document.querySelector('#testViewerPlayer').addEventListener('change', event => {
      controller.viewerPlayerId = event.target.value;
      controller.followTurn = false;
      renderController();
      deliverSnapshot();
    });
    document.querySelector('#testFollowTurn').addEventListener('change', event => {
      controller.followTurn = event.target.checked;
      if (controller.followTurn) controller.viewerPlayerId = controller.state.currentPlayerId;
      renderController();
      deliverSnapshot();
    });
    document.querySelector('#testTargetPlayer').addEventListener('change', renderController);
    document.querySelector('#testCardKind').addEventListener('change', event => {
      const kind = event.target.value;
      document.querySelector('#testCardColor').disabled = kind === 'wild' || kind === 'wildDrawFour';
      document.querySelector('#testCardNumber').disabled = kind !== 'number';
    });
    document.querySelector('#testQueueButton').addEventListener('click', () => request('queue', {
      card: cardSpec(), count: Number(document.querySelector('#testCardCount').value)
    }, false));
    document.querySelector('#testAddButton').addEventListener('click', () => request('cards/add', {
      playerId: document.querySelector('#testTargetPlayer').value,
      card: cardSpec(),
      count: Number(document.querySelector('#testCardCount').value)
    }, false));
    document.querySelector('#testTopButton').addEventListener('click', () => request('top', {
      card: cardSpec(), activeColor: document.querySelector('#testCardColor').value
    }, false));
    document.querySelector('#testClearQueueButton').addEventListener('click', () => request('queue/clear', {}, false));
    document.querySelector('#testRemoveButton').addEventListener('click', () => request('cards/remove', {
      playerId: document.querySelector('#testTargetPlayer').value,
      cardId: document.querySelector('#testRemoveCard').value
    }, false));
    document.querySelector('#testTurnButton').addEventListener('click', () => request('turn', {
      playerId: document.querySelector('#testTurnPlayer').value
    }));
    const previewCountdown = seconds => {
      controller.viewerPlayerId = controller.state.currentPlayerId;
      controller.followTurn = true;
      document.querySelector('#testFollowTurn').checked = true;
      return request('turn/countdown', { seconds }, false);
    };
    document.querySelector('#testNormalCountdown').addEventListener('click', () => previewCountdown(30));
    document.querySelector('#testCriticalCountdown').addEventListener('click', () => previewCountdown(3));
    document.querySelector('#testReversePreview').addEventListener('click', () => controller.previewDirectionChange?.());
    document.querySelector('#testUnoPreview').addEventListener('click', () =>
      controller.previewUnoDeclaration?.(controller.state.currentPlayerId));
    const previewCardDraw = isPenalty => controller.previewCardDraw?.(
      document.querySelector('#testDrawEffectPlayer').value,
      Math.max(1, Math.min(40, Number(document.querySelector('#testDrawEffectCount').value) || 1)),
      isPenalty);
    document.querySelector('#testDrawPreview').addEventListener('click', () => previewCardDraw(false));
    document.querySelector('#testPenaltyDrawPreview').addEventListener('click', () => previewCardDraw(true));
    document.querySelector('#testSplitDrawPreview').addEventListener('click', () =>
      controller.previewSplitCardDraw?.(
        document.querySelector('#testDrawEffectPlayer').value,
        Math.max(0, Math.min(40, Number(document.querySelector('#testBeforeShuffleDrawCount').value) || 0)),
        Math.max(0, Math.min(40, Number(document.querySelector('#testAfterShuffleDrawCount').value) || 0)),
        true));
    document.querySelector('#testClearCurrentMessages').addEventListener('click', () => {
      controller.playerMessages[controller.viewerPlayerId] = [];
      renderMessageLogs();
    });
    document.querySelector('#testClearGlobalMessages').addEventListener('click', () => {
      controller.globalMessages = [];
      renderMessageLogs();
    });
  }

  async function dispatch(type, payload) {
    const viewerId = selectedViewer()?.playerId;
    switch (type) {
      case 'state.sync': return request('state', null, false);
      case 'game.play': return request('play', {
        playerId: viewerId,
        cardId: payload.cardId,
        chosenColor: payload.chosenColor,
        declareUno: payload.declareUno
      });
      case 'game.draw': return request('draw', { playerId: viewerId });
      case 'game.pass': return request('pass', { playerId: viewerId });
      case 'game.challengeUno': return request('challenge', {
        challengerPlayerId: viewerId,
        targetPlayerId: payload.targetPlayerId
      }, false);
      case 'game.socialInteraction': {
        const sender = selectedViewer();
        const target = controller.state.players.find(player => player.playerId === payload.targetPlayerId);
        if (!sender || !target || sender.playerId === target.playerId) {
          controller.notify?.('请选择另一名测试玩家进行互动。', true);
          return null;
        }
        const result = await request('social', {
          senderPlayerId: sender.playerId,
          targetPlayerId: target.playerId,
          kind: payload.kind
        }, false, false);
        if (!result.success) return null;
        const interaction = {
          interactionId: `test-social-${Date.now()}`,
          kind: payload.kind,
          senderPlayerId: sender.playerId,
          senderName: sender.name,
          targetPlayerId: target.playerId,
          targetName: target.name,
          sentAtUtc: new Date().toISOString()
        };
        recordSocialInteraction(interaction);
        controller.deliver?.({ type: 'game.socialInteraction', payload: interaction });
        return null;
      }
      case 'game.requestEnd': return request('request-end', { playerId: viewerId }, false);
      case 'game.voteEnd': return request('vote-end', { playerId: viewerId, approve: payload.approve }, false);
      case 'room.create': return request('reset', { playerCount: payload.maxPlayers || 4 });
      case 'room.start':
      case 'room.leave': return request('reset', { playerCount: controller.state.players.length });
      case 'room.ready':
        controller.notify?.('测试牌桌无需准备，可使用控制台重新发牌。');
        return null;
      default:
        controller.notify?.(`测试适配器尚未映射操作：${type}`, true);
        return null;
    }
  }

  globalThis.boardGameTestAdapter = {
    async start(callbacks) {
      controller.deliver = callbacks.deliver;
      controller.notify = callbacks.notify;
      controller.describeEvent = callbacks.describeEvent;
      controller.previewDirectionChange = callbacks.previewDirectionChange;
      controller.previewUnoDeclaration = callbacks.previewUnoDeclaration;
      controller.previewCardDraw = callbacks.previewCardDraw;
      controller.previewSplitCardDraw = callbacks.previewSplitCardDraw;
      document.body.classList.add('test-force-motion');
      createController();
      await request('state', null, false);
    },
    send(type, payload = {}) {
      dispatch(type, payload).catch(error => controller.notify?.(error.message, true));
      return `test-${Date.now()}`;
    }
  };
})();
