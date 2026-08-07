import { createRequire } from 'node:module';
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';

const require = createRequire(import.meta.url);
const playwrightRoot = process.env.BOARDGAME_PLAYWRIGHT_CORE || 'H:/Board_game_download/edge-boardgame-check/node_modules/playwright-core';
const { chromium } = require(playwrightRoot);
const projectRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/(?:[A-Za-z]:)/, value => value.slice(1))), '..');
const output = path.join(projectRoot, 'deploy', 'visual-check');
const serverUrl = process.env.BOARDGAME_VISUAL_URL || 'http://127.0.0.1:5082';
const executablePath = process.env.BOARDGAME_BROWSER || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const avatars = ['cat', 'shark', 'snake', 'crab', 'horse', 'donkey', 'camel', 'crocodile', 'dog', 'tiger'];

await fs.mkdir(output, { recursive: true });
const server = spawn('dotnet', [
  'run', '--project', 'src/BoardGame.Server/BoardGame.Server.csproj', '-c', 'Release', '--no-build',
  '--urls', serverUrl
], { cwd: projectRoot, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });

async function waitForServer() {
  for (let attempt = 0; attempt < 40; attempt += 1) {
    try {
      const response = await fetch(`${serverUrl}/api/health`);
      if (response.ok) return;
    } catch {}
    await new Promise(resolve => setTimeout(resolve, 250));
  }
  throw new Error('Visual-check server did not start.');
}

async function enter(page, index) {
  await page.goto(serverUrl, { waitUntil: 'networkidle' });
  if (index === 0) await page.screenshot({ path: path.join(output, 'identity-desktop.png'), fullPage: true });
  await page.locator('#lobbyNameInput').fill(`视觉玩家${index + 1}`);
  await page.locator(`input[name="lobbyAvatar"][value="${avatars[index]}"]`).check({ force: true });
  await page.locator('#lobbyIdentityForm button[type="submit"]').click();
  await page.locator('#lobbyIdentityDialog').waitFor({ state: 'hidden' });
  await page.locator('.game-card-link').click();
  await page.locator('#homeView').waitFor({ state: 'visible' });
  try {
    await page.waitForFunction(
      () => document.querySelector('#connectionState')?.classList.contains('is-online'),
      undefined,
      { timeout: 10000 });
  } catch {
    const diagnostics = await page.evaluate(() => ({
      url: location.href,
      connectionClass: document.querySelector('#connectionState')?.className,
      connectionText: document.querySelector('#connectionState')?.textContent?.trim(),
      hasToken: Boolean(localStorage.getItem('boardGameToken')),
      hasName: Boolean(localStorage.getItem('boardGameName')),
      toasts: [...document.querySelectorAll('.toast')].map(element => element.textContent),
      guest: eval('appState.guest'),
      socketState: eval('appState.socket?.readyState'),
      shouldReconnect: eval('appState.shouldReconnect'),
      resources: performance.getEntriesByType('resource').map(entry => entry.name)
    }));
    throw new Error(`UNO client did not connect: ${JSON.stringify(diagnostics)}`);
  }
}

function overlapReport(selector) {
  const elements = [...document.querySelectorAll(selector)].filter(element => {
    const style = getComputedStyle(element);
    return style.display !== 'none' && style.visibility !== 'hidden';
  });
  const boxes = elements.map(element => {
    const rect = element.getBoundingClientRect();
    return { name: element.textContent.trim().slice(0, 20), left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom, area: rect.width * rect.height };
  });
  const overlaps = [];
  boxes.forEach(box => {
    if (box.left < -1 || box.right > window.innerWidth + 1) {
      overlaps.push({ outOfBounds: box.name, left: Number(box.left.toFixed(1)), right: Number(box.right.toFixed(1)), viewport: window.innerWidth });
    }
  });
  for (let leftIndex = 0; leftIndex < boxes.length; leftIndex += 1) {
    for (let rightIndex = leftIndex + 1; rightIndex < boxes.length; rightIndex += 1) {
      const left = boxes[leftIndex];
      const right = boxes[rightIndex];
      const width = Math.max(0, Math.min(left.right, right.right) - Math.max(left.left, right.left));
      const height = Math.max(0, Math.min(left.bottom, right.bottom) - Math.max(left.top, right.top));
      const ratio = width * height / Math.min(left.area, right.area);
      if (ratio > 0.08) overlaps.push({
        left: left.name,
        right: right.name,
        ratio: Number(ratio.toFixed(3)),
        boxes: [left, right].map(box => ({ left: Number(box.left.toFixed(1)), top: Number(box.top.toFixed(1)), right: Number(box.right.toFixed(1)), bottom: Number(box.bottom.toFixed(1)) }))
      });
    }
  }
  return overlaps;
}

async function verifyMockRing(page, kind, count, viewport) {
  await page.setViewportSize(viewport);
  await page.evaluate(({ kind, count }) => {
    const room = eval('appState.room');
    const players = room.players.slice(0, count).map((player, seatIndex) => ({ ...player, seatIndex }));
    if (kind === 'waiting') {
      renderWaitingRoom({ ...room, maxPlayers: count, players });
    } else {
      const gamePlayers = room.game.players.slice(0, count).map((player, seatIndex) => ({
        ...player,
        seatIndex,
        isCurrent: seatIndex === 0
      }));
      renderGame({
        ...room,
        game: {
          ...room.game,
          players: gamePlayers,
          currentPlayerId: gamePlayers[0].playerId,
          currentPlayerName: gamePlayers[0].name
        }
      });
    }
  }, { kind, count });
  await page.waitForTimeout(80);
  return page.evaluate(overlapReport, kind === 'waiting' ? '#seatList .seat' : '#opponents .opponent');
}

let browser;
try {
  await waitForServer();
  browser = await chromium.launch({ executablePath, headless: true });
  const contexts = [];
  const pages = [];
  for (let index = 0; index < 10; index += 1) {
    const context = await browser.newContext({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 1 });
    contexts.push(context);
    const page = await context.newPage();
    page.on('console', message => {
      if (message.type() === 'error') console.error(`page ${index + 1}: ${message.text()}`);
    });
    page.on('pageerror', error => console.error(`page ${index + 1}: ${error.stack || error.message}`));
    pages.push(page);
    await enter(page, index);
    if (index === 0) {
      for (let click = 0; click < 6; click += 1) await page.locator('#increasePlayers').click();
      await page.locator('#createRoomButton').click();
      await page.locator('#roomView').waitFor({ state: 'visible' });
    } else {
      const roomCode = (await pages[0].locator('#waitingRoomCode').textContent()).trim();
      await page.goto(serverUrl, { waitUntil: 'networkidle' });
      await page.locator('#lobbyRoomCode').fill(roomCode);
      await page.locator('#lobbyJoinForm button[type="submit"]').click();
      await page.locator('#roomView').waitFor({ state: 'visible' });
    }
  }

  const waitingCopy = await pages[0].evaluate(() => {
    const code = document.querySelector('#waitingRoomCode').getBoundingClientRect();
    const button = document.querySelector('#copyRoomCode').getBoundingClientRect();
    return {
      sameRow: Math.abs((code.top + code.bottom) / 2 - (button.top + button.bottom) / 2) < 2,
      gap: button.left - code.right
    };
  });
  if (!waitingCopy.sameRow || waitingCopy.gap < 4 || waitingCopy.gap > 16) {
    throw new Error(`Waiting-room copy button is misplaced: ${JSON.stringify(waitingCopy)}`);
  }
  await pages[0].locator('#copyRoomCode').click();
  await pages[0].waitForFunction(() => [...document.querySelectorAll('.toast')].some(element => element.textContent.includes('已复制')));

  await pages[0].waitForFunction(() => document.querySelectorAll('#seatList .seat:not(.is-empty)').length === 10);
  const waitingByCount = {};
  for (let count = 3; count <= 9; count += 1) {
    waitingByCount[`${count}-desktop`] = await verifyMockRing(pages[0], 'waiting', count, { width: 1280, height: 800 });
    waitingByCount[`${count}-mobile`] = await verifyMockRing(pages[0], 'waiting', count, { width: 390, height: 844 });
  }
  await pages[0].setViewportSize({ width: 1280, height: 800 });
  await pages[0].evaluate(() => renderWaitingRoom(eval('appState.room')));
  await pages[0].waitForTimeout(80);
  const waitingOverlaps = await pages[0].evaluate(overlapReport, '#seatList .seat');
  await pages[0].screenshot({ path: path.join(output, 'waiting-10-desktop.png'), fullPage: true });
  await pages[0].setViewportSize({ width: 390, height: 844 });
  await pages[0].waitForTimeout(80);
  const waitingMobileOverlaps = await pages[0].evaluate(overlapReport, '#seatList .seat');
  await pages[0].screenshot({ path: path.join(output, 'waiting-10-mobile.png'), fullPage: true });
  await pages[0].setViewportSize({ width: 1280, height: 800 });

  await Promise.all(pages.map(page => page.locator('#readyButton').click()));
  await pages[0].waitForFunction(() => !document.querySelector('#startButton').disabled);
  await pages[0].locator('#startButton').click();
  await Promise.all(pages.map(page => page.locator('#gameView').waitFor({ state: 'visible' })));
  const gameCopy = await pages[0].evaluate(() => {
    const code = document.querySelector('#gameRoomCode').getBoundingClientRect();
    const button = document.querySelector('#copyGameRoomCode').getBoundingClientRect();
    return {
      sameRow: Math.abs((code.top + code.bottom) / 2 - (button.top + button.bottom) / 2) < 2,
      gap: button.left - code.right
    };
  });
  if (!gameCopy.sameRow || gameCopy.gap < 3 || gameCopy.gap > 12) {
    throw new Error(`In-game copy button is misplaced: ${JSON.stringify(gameCopy)}`);
  }
  await pages[0].locator('#copyGameRoomCode').click();
  await pages[0].waitForFunction(() => [...document.querySelectorAll('.toast')].some(element => element.textContent.includes('已复制')));
  await pages[0].locator('.opponent-avatar-button:not(:disabled)').first().click();
  await pages[0].locator('#socialMenu').waitFor({ state: 'visible' });
  const socialMenuDesktop = await pages[0].evaluate(() => {
    const rect = document.querySelector('#socialMenu').getBoundingClientRect();
    return {
      left: rect.left,
      top: rect.top,
      right: rect.right,
      bottom: rect.bottom,
      inside: rect.left >= 0 && rect.top >= 0 && rect.right <= innerWidth && rect.bottom <= innerHeight
    };
  });
  if (!socialMenuDesktop.inside) throw new Error(`Desktop social menu is out of bounds: ${JSON.stringify(socialMenuDesktop)}`);
  await pages[0].screenshot({ path: path.join(output, 'social-menu-desktop.png') });
  await pages[0].locator('#socialMenu [data-social-kind="tomato"]').click();
  if (!(await pages[0].locator('#socialMenu').isVisible())) {
    throw new Error('Social menu closed after the first interaction, preventing repeated sends.');
  }
  await Promise.all([
    pages[0].locator('.social-flight, .social-impact').first().waitFor({ state: 'visible' }),
    pages[1].locator('.social-flight, .social-impact').first().waitFor({ state: 'visible' })
  ]);
  await pages[1].screenshot({ path: path.join(output, 'social-tomato-desktop.png') });
  const gameByCount = {};
  for (let count = 3; count <= 9; count += 1) {
    gameByCount[`${count}-desktop`] = await verifyMockRing(pages[0], 'game', count, { width: 1280, height: 800 });
    gameByCount[`${count}-mobile`] = await verifyMockRing(pages[0], 'game', count, { width: 390, height: 844 });
  }
  await pages[0].setViewportSize({ width: 1280, height: 800 });
  await pages[0].evaluate(() => renderGame(eval('appState.room')));
  await pages[0].waitForTimeout(80);
  const gameOverlaps = await pages[0].evaluate(overlapReport, '#opponents .opponent');
  await pages[0].screenshot({ path: path.join(output, 'game-10-desktop.png') });
  await pages[0].setViewportSize({ width: 390, height: 844 });
  await pages[0].waitForTimeout(80);
  const gameMobileOverlaps = await pages[0].evaluate(overlapReport, '#opponents .opponent');
  await pages[0].locator('.opponent-avatar-button:not(:disabled)').first().click();
  await pages[0].locator('#socialMenu').waitFor({ state: 'visible' });
  const socialMenuMobile = await pages[0].evaluate(() => {
    const rect = document.querySelector('#socialMenu').getBoundingClientRect();
    return {
      left: rect.left,
      top: rect.top,
      right: rect.right,
      bottom: rect.bottom,
      inside: rect.left >= 0 && rect.top >= 0 && rect.right <= innerWidth && rect.bottom <= innerHeight
    };
  });
  if (!socialMenuMobile.inside) throw new Error(`Mobile social menu is out of bounds: ${JSON.stringify(socialMenuMobile)}`);
  await pages[0].screenshot({ path: path.join(output, 'social-menu-mobile.png') });
  await pages[0].locator('#closeSocialMenu').click();
  await pages[0].screenshot({ path: path.join(output, 'game-10-mobile.png') });
  await pages[0].setViewportSize({ width: 1280, height: 800 });

  const currentPage = await (async () => {
    for (const page of pages) {
      if ((await page.locator('#turnBadge').textContent()).includes('你的回合')) return page;
    }
    throw new Error('Could not find the current player page.');
  })();
  const firstCard = currentPage.locator('#hand .card').first();
  await firstCard.hover();
  await currentPage.screenshot({ path: path.join(output, 'card-hover-desktop.png') });
  const cardBox = await firstCard.boundingBox();
  const handCountBeforeDrag = await currentPage.locator('#hand .card').count();
  const topCardBeforeDrag = await currentPage.locator('#discardPile').getAttribute('class');
  const discardBox = await currentPage.locator('#discardPile').boundingBox();
  await currentPage.mouse.move(cardBox.x + cardBox.width / 2, cardBox.y + cardBox.height / 2);
  await currentPage.mouse.down();
  await currentPage.mouse.move(discardBox.x + discardBox.width / 2, discardBox.y + discardBox.height / 2, { steps: 6 });
  await currentPage.mouse.up();
  await currentPage.waitForTimeout(250);
  if (await currentPage.locator('.card-drag-ghost').count()) throw new Error('Card drag ghost did not return cleanly.');
  if (!(await currentPage.locator('#hand .card.is-selected').count())) throw new Error('Returned card was not selected.');
  if (await currentPage.locator('#hand .card').count() !== handCountBeforeDrag || await currentPage.locator('#discardPile').getAttribute('class') !== topCardBeforeDrag) {
    throw new Error('Dragging a card played it without the Play button.');
  }
  await currentPage.screenshot({ path: path.join(output, 'card-return-desktop.png') });

  await Promise.all([
    currentPage.locator('.draw-count-effect').waitFor({ state: 'visible' }),
    currentPage.locator('#drawPile').click()
  ]);
  const liveDrawEffect = await currentPage.evaluate(() => ({
    label: document.querySelector('.draw-count-effect')?.textContent.trim() || '',
    flightCount: document.querySelectorAll('.draw-card-flight').length
  }));
  if (!liveDrawEffect.label.includes('+1') || liveDrawEffect.flightCount !== 1) {
    throw new Error(`Live normal draw effect is invalid: ${JSON.stringify(liveDrawEffect)}`);
  }
  await currentPage.screenshot({ path: path.join(output, 'draw-normal-live-desktop.png') });
  await currentPage.locator('#passTurnButton').waitFor({ state: 'visible' });
  if (!(await currentPage.locator('#drawPile').isDisabled())) throw new Error('Draw pile stayed active after drawing.');

  const mobile = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 1 });
  const mobilePage = await mobile.newPage();
  await mobilePage.goto(serverUrl, { waitUntil: 'networkidle' });
  await mobilePage.screenshot({ path: path.join(output, 'identity-mobile.png'), fullPage: true });
  await mobile.close();

  const testRoomContext = await browser.newContext({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 1 });
  const testRoomPage = await testRoomContext.newPage();
  await testRoomPage.goto(`${serverUrl}/test_room`, { waitUntil: 'networkidle' });
  await testRoomPage.locator('#gameView').waitFor({ state: 'visible' });
  const postDrawFixture = await testRoomPage.evaluate(async () => {
    const post = async (path, body) => {
      const response = await fetch(`/test_room/api/${path}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      if (!response.ok) throw new Error(`Test fixture request failed: ${path}`);
      return response.json();
    };
    let result = await post('reset', { playerCount: 4 });
    const playerId = result.state.currentPlayerId;
    const beforeIds = result.state.players.find(player => player.playerId === playerId).hand.map(card => card.id);
    result = await post('cards/add', {
      playerId,
      card: { kind: 'number', color: 'red', number: 7 },
      count: 1
    });
    const existingCard = result.state.players.find(player => player.playerId === playerId).hand
      .find(card => !beforeIds.includes(card.id) && card.kind === 'number' && card.color === 'red' && card.number === 7);
    await post('top', { card: { kind: 'number', color: 'red', number: 5 }, activeColor: 'red' });
    await post('queue', { card: { kind: 'number', color: 'blue', number: 3 }, count: 1 });
    send('state.sync');
    return { existingCardId: existingCard.id };
  });
  await testRoomPage.waitForFunction(cardId =>
    document.querySelector(`#hand .card[data-card-id="${cardId}"]`), postDrawFixture.existingCardId);
  await testRoomPage.locator('#drawPile').click();
  await testRoomPage.waitForFunction(() => eval('appState.room.game.hasDrawnThisTurn') === true);
  const existingCard = testRoomPage.locator(`#hand .card[data-card-id="${postDrawFixture.existingCardId}"]`);
  if (await existingCard.evaluate(element => element.classList.contains('is-unplayable'))) {
    throw new Error('An existing legal hand card became unplayable after a normal draw.');
  }
  await existingCard.focus();
  await testRoomPage.keyboard.press('Enter');
  if (await testRoomPage.locator('#playCardButton').isDisabled()) {
    throw new Error('The Play button stayed disabled for an existing legal card after drawing.');
  }
  await testRoomPage.locator('#passTurnButton').waitFor({ state: 'visible' });
  await testRoomPage.screenshot({ path: path.join(output, 'post-draw-any-card-desktop.png') });
  await testRoomPage.locator('#passTurnButton').click();
  await testRoomPage.locator('.opponent-avatar-button:not(:disabled)').first().click();
  await testRoomPage.locator('#socialMenu [data-social-kind="rose"]').click();
  await testRoomPage.locator('.social-flight, .social-impact').first().waitFor({ state: 'visible' });
  for (let click = 0; click < 10; click += 1) {
    await testRoomPage.locator('#socialMenu [data-social-kind="egg"]').click();
  }
  await testRoomPage.waitForFunction(() =>
    [...document.querySelectorAll('.toast')].some(element => element.textContent.includes('操作过于频繁')));
  await testRoomPage.locator('#testConsoleToggle').click();
  await testRoomPage.waitForFunction(() =>
    document.querySelector('#testCurrentMessageLog')?.textContent.includes('献上了一朵玫瑰') &&
    document.querySelector('#testGlobalMessageLog')?.textContent.includes('献上了一朵玫瑰'));
  await testRoomPage.screenshot({ path: path.join(output, 'test-room-social-desktop.png') });
  await testRoomContext.close();

  const intermediateOverlaps = [...Object.values(waitingByCount), ...Object.values(gameByCount)].flat();
  if (waitingOverlaps.length || waitingMobileOverlaps.length || gameOverlaps.length || gameMobileOverlaps.length || intermediateOverlaps.length) {
    throw new Error(`Ring overlap detected: ${JSON.stringify({ waitingByCount, gameByCount, waitingOverlaps, waitingMobileOverlaps, gameOverlaps, gameMobileOverlaps })}`);
  }

  console.log(JSON.stringify({ waitingCopy, gameCopy, socialMenuDesktop, socialMenuMobile, liveDrawEffect, waitingByCount, gameByCount, waitingOverlaps, waitingMobileOverlaps, gameOverlaps, gameMobileOverlaps, screenshots: output }, null, 2));
  await Promise.all(contexts.map(context => context.close()));
} finally {
  if (browser) await browser.close();
  server.kill();
}
