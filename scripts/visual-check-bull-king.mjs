import { createRequire } from 'node:module';
import path from 'node:path';

const require = createRequire(import.meta.url);
const playwrightRoot = process.env.BOARDGAME_PLAYWRIGHT_CORE || 'H:/Board_game_download/edge-boardgame-check/node_modules/playwright-core';
const { chromium } = require(playwrightRoot);
const serverUrl = process.env.BOARDGAME_VISUAL_URL || 'http://127.0.0.1:5091';
const executablePath = process.env.BOARDGAME_BROWSER || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const output = path.resolve('deploy/visual-check');

async function createIdentity(request, name, avatarId) {
  const response = await request.post(`${serverUrl}/api/guest`, { data: { name, avatarId } });
  if (!response.ok()) throw new Error(`Identity request failed: ${response.status()}`);
  return response.json();
}

async function playRound(hostPage, guestPage, round) {
  for (const currentPage of [hostPage, guestPage]) {
    await currentPage.locator('#handCards .hand-card').first().click();
    await currentPage.locator('#confirmPlayButton').click();
  }

  const deadline = Date.now() + 15000;
  while (Date.now() < deadline) {
    if (round === 10) {
      if (await hostPage.locator('#resultScreen:not(.hidden)').isVisible()) return;
    } else if ((await hostPage.locator('#roundLabel').textContent())?.includes(`第 ${round + 1} /`)) {
      return;
    }

    for (const currentPage of [hostPage, guestPage]) {
      const selectableRow = currentPage.locator('.card-row.selectable').first();
      if (await selectableRow.isVisible()) {
        await currentPage.locator('#interactionLock').waitFor({ state: 'hidden', timeout: 15000 });
        const readyRow = currentPage.locator('.card-row.selectable').first();
        if (await readyRow.isVisible()) await readyRow.click();
      }
    }
    await hostPage.waitForTimeout(100);
  }
  throw new Error(`Round ${round} did not finish in time.`);
}

const browser = await chromium.launch({ executablePath, headless: true });
try {
  const api = await browser.newContext();
  const hostIdentity = await createIdentity(api.request, '牛头房主', 'penguin');
  const host = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  await host.addInitScript(identity => {
    localStorage.setItem('boardGameToken', identity.token);
    localStorage.setItem('boardGameName', identity.name);
    localStorage.setItem('boardGameAvatar', identity.avatarId);
    localStorage.setItem('personalSettings', JSON.stringify({ soundEnabled: false, volume: 0, enableParticles: false, handSort: 'asc', animationSpeed: 'fast', theme: 'classic' }));
  }, hostIdentity);
  const page = await host.newPage();
  const errors = [];
  page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
  await page.goto(`${serverUrl}/who-is-bull-king`, { waitUntil: 'networkidle' });
  await page.locator('#createForm').waitFor({ state: 'visible' });
  const home = await page.evaluate(() => ({
    hasJoinForm: Boolean(document.querySelector('#joinForm')),
    hasNicknameInput: Boolean(document.querySelector('#createNickname:not([type="hidden"])')?.closest('label:not([hidden])')),
    hasVisibleAvatarPicker: Boolean(document.querySelector('.avatar-picker-wrap:not([hidden])')),
    hasBackToLobby: Boolean(document.querySelector('#backToLobbyButton[href="/"]')),
    roomSettingCount: document.querySelectorAll('#createForm .setting-row').length,
    rulebookMovedFromPersonalSettings: !document.querySelector('#personalSettingsPanel #rulebookButton'),
    title: document.querySelector('.home-title')?.textContent,
    overflow: document.documentElement.scrollWidth > innerWidth
  }));
  if (home.hasJoinForm || home.hasNicknameInput || home.hasVisibleAvatarPicker || !home.hasBackToLobby ||
      home.roomSettingCount !== 6 || !home.rulebookMovedFromPersonalSettings || home.overflow) {
    throw new Error(`Game home still exposes platform-owned controls: ${JSON.stringify(home)}`);
  }
  const initialProfile = {
    name: await page.locator('#gameProfileName').textContent(),
    avatar: await page.locator('#gameProfileAvatar').getAttribute('src')
  };
  if (initialProfile.name !== '牛头房主' || !initialProfile.avatar?.endsWith('/penguin.png')) {
    throw new Error(`Game profile does not match the lobby identity: ${JSON.stringify(initialProfile)}`);
  }
  await page.locator('#gameProfileButton').click();
  await page.locator('#profileModal:not(.hidden)').waitFor();
  await page.locator('#profileNameInput').fill('牛头房主改');
  await page.locator('.profile-avatar-option').filter({ has: page.locator('input[value="rabbit"]') }).click();
  await page.locator('#profileSaveButton').click();
  await page.locator('#profileModal').waitFor({ state: 'hidden' });
  await page.waitForFunction(() => document.querySelector('#gameProfileName')?.textContent === '牛头房主改' &&
    document.querySelector('#gameProfileAvatar')?.getAttribute('src')?.endsWith('/rabbit.png'));
  await page.locator('#homeRulebookButton').click();
  await page.locator('#rulebookModal:not(.hidden)').waitFor();
  await page.locator('#closeRulebookButton').click();
  await page.screenshot({ path: path.join(output, 'bull-king-home-desktop.png'), fullPage: true });
  await page.setViewportSize({ width: 390, height: 844 });
  if (await page.evaluate(() => document.documentElement.scrollWidth > innerWidth)) {
    throw new Error('Bull King create page overflows on mobile.');
  }
  await page.screenshot({ path: path.join(output, 'bull-king-home-mobile.png'), fullPage: true });
  await page.locator('#gameProfileButton').click();
  await page.locator('#profileModal:not(.hidden)').waitFor();
  const mobileProfileBounds = await page.locator('#profileModal .settings-dialog').boundingBox();
  if (!mobileProfileBounds || mobileProfileBounds.x < 0 || mobileProfileBounds.y < 0 ||
      mobileProfileBounds.x + mobileProfileBounds.width > 390 || mobileProfileBounds.y + mobileProfileBounds.height > 844) {
    throw new Error(`Mobile profile dialog is outside the viewport: ${JSON.stringify(mobileProfileBounds)}`);
  }
  await page.screenshot({ path: path.join(output, 'bull-king-profile-mobile.png'), fullPage: true });
  await page.locator('#profileCloseButton').click();
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.locator('#homeRowChoiceTime').selectOption('15');
  await page.locator('#homeAllowSpectators').check();
  await page.locator('#createForm button[type="submit"]').click();
  await page.locator('#lobbyScreen:not(.hidden)').waitFor();
  await page.waitForFunction(() => Array.from(document.querySelectorAll('#roomSettingsSummary span'))
    .some(element => element.textContent?.includes('15')));
  const roomActions = await page.evaluate(() => ({
    roomSettings: !document.querySelector('#roomSettingsButton')?.classList.contains('hidden'),
    personalSettings: Boolean(document.querySelector('#lobbyPersonalSettingsButton')),
    exit: Boolean(document.querySelector('#exitLobbyButton'))
  }));
  if (!Object.values(roomActions).every(Boolean)) throw new Error(`Room actions are incomplete: ${JSON.stringify(roomActions)}`);
  const lobbyHost = page.locator('#lobbyPlayers .lobby-player').filter({ hasText: '牛头房主改' });
  const lobbyHostAvatar = await lobbyHost.locator('.player-avatar img').getAttribute('src');
  if (!lobbyHostAvatar?.endsWith('/rabbit.png')) {
    throw new Error(`Room avatar does not use the lobby image: ${lobbyHostAvatar}`);
  }
  await page.locator('#roomSettingsButton').click();
  if (await page.locator('#roomRowChoiceTime').inputValue() !== '15') {
    throw new Error('Create-page room settings were not inherited by the room settings panel.');
  }
  await page.locator('#settingsCloseButton').click();
  await page.locator('#lobbyPersonalSettingsButton').click();
  await page.locator('#personalSettingsPanel:not(.hidden)').waitFor();
  if (await page.locator('#personalSettingsPanel #rulebookButton').count()) {
    throw new Error('Rulebook is still inside personal settings.');
  }
  await page.locator('#settingsCloseButton').click();
  const roomCode = (await page.locator('#lobbyCode').textContent())?.match(/[A-HJ-NP-Z2-9]{6}/)?.[0];
  if (!/^[A-HJ-NP-Z2-9]{6}$/.test(roomCode || '')) throw new Error(`Invalid room code: ${roomCode}`);
  const lookup = await host.request.get(`${serverUrl}/api/rooms/${roomCode}`);
  const room = await lookup.json();
  if (room.gameType !== 'who-is-bull-king' || room.gamePath !== '/who-is-bull-king') {
    throw new Error(`Global room lookup is wrong: ${JSON.stringify(room)}`);
  }
  await page.screenshot({ path: path.join(output, 'bull-king-lobby-desktop.png'), fullPage: true });

  const guestIdentity = await createIdentity(api.request, '牛头客人', 'cat');
  const guest = await browser.newContext({ viewport: { width: 390, height: 844 } });
  await guest.addInitScript(identity => {
    localStorage.setItem('boardGameToken', identity.token);
    localStorage.setItem('boardGameName', identity.name);
    localStorage.setItem('boardGameAvatar', identity.avatarId);
    localStorage.setItem('personalSettings', JSON.stringify({ soundEnabled: false, volume: 0, enableParticles: false, handSort: 'asc', animationSpeed: 'fast', theme: 'classic' }));
  }, guestIdentity);
  const guestPage = await guest.newPage();
  await guestPage.goto(`${serverUrl}/who-is-bull-king?join=${roomCode}`, { waitUntil: 'networkidle' });
  await guestPage.locator('#lobbyScreen:not(.hidden)').waitFor();
  await page.locator('#lobbyPlayers .lobby-player').nth(1).waitFor();
  const players = await page.locator('#lobbyPlayers .player-name').allTextContents();
  if (!players.some(name => name.includes('牛头房主改')) || !players.some(name => name.includes('牛头客人'))) {
    throw new Error(`Lobby identities were not inherited: ${JSON.stringify(players)}`);
  }
  const lobbyConnectionStates = await page.locator('#lobbyPlayers .ready-state').allTextContents();
  if (lobbyConnectionStates.length !== 2 || lobbyConnectionStates.some(text => !text.includes('已连接'))) {
    throw new Error(`Lobby connection states are not visible: ${JSON.stringify(lobbyConnectionStates)}`);
  }
  await guestPage.screenshot({ path: path.join(output, 'bull-king-lobby-mobile.png'), fullPage: true });

  await guestPage.locator('#readyButton').click();
  await page.locator('#readyButton').click();
  await page.locator('#startButton:not([disabled])').waitFor();
  await page.locator('#startButton').click();
  await page.locator('#gameScreen:not(.hidden)').waitFor();
  await guestPage.locator('#gameScreen:not(.hidden)').waitFor();
  await page.evaluate(() => {
    window.__bullKingScoreSteps = [];
    const original = window.applyEatenCardScore;
    window.applyEatenCardScore = (playerId, bulls) => {
      original(playerId, bulls);
      window.__bullKingScoreSteps.push({ playerId, bulls });
    };
  });
  const initialHands = [await page.locator('#handCards .hand-card').count(), await guestPage.locator('#handCards .hand-card').count()];
  if (initialHands.some(count => count !== 10)) throw new Error(`Initial hands are invalid: ${JSON.stringify(initialHands)}`);
  await page.locator('#gameProfileButton').click();
  await page.locator('#profileNameInput').fill('牌局房主');
  await page.locator('.profile-avatar-option').filter({ has: page.locator('input[value="cow"]') }).click();
  await page.locator('#profileSaveButton').click();
  await guestPage.waitForFunction(() => document.querySelector('#scoreboard')?.textContent?.includes('牌局房主') &&
    Array.from(document.querySelectorAll('#scoreboard .player-avatar img')).some(image => image.getAttribute('src')?.endsWith('/cow.png')));
  const liveProfileSync = true;
  await page.locator('#handCards .hand-card').first().click();
  await page.locator('#confirmPlayButton').click();
  await page.locator('#pendingPlayCard.has-card').waitFor();
  await page.locator('#confirmPlayButton').click();
  await page.locator('#pendingPlayCard:not(.has-card)').waitFor();
  if (await page.locator('#handCards .hand-card').count() !== 10) throw new Error('Retracted card did not return to the hand.');
  await page.locator('#requestEndGameButton').click();
  await page.locator('#endVoteModal:not(.hidden)').waitFor();
  await guestPage.locator('#endVoteModal:not(.hidden)').waitFor();
  if ((await guestPage.locator('#endVoteList .end-vote-player').count()) !== 2) {
    throw new Error('End vote did not include both online players.');
  }
  await guestPage.locator('#agreeEndVoteButton').click();
  await page.locator('#resultScreen:not(.hidden)').waitFor();
  await guestPage.locator('#resultScreen:not(.hidden)').waitFor();
  if (!(await page.locator('#resultSubtitle').textContent())?.includes('提前结束')) {
    throw new Error('Unanimous end vote did not produce an early-finish result.');
  }
  await page.locator('#returnLobbyButton').click();
  await page.locator('#lobbyScreen:not(.hidden)').waitFor();
  await guestPage.locator('#lobbyScreen:not(.hidden)').waitFor();
  await guestPage.locator('#readyButton').click();
  await page.locator('#readyButton').click();
  await page.locator('#startButton:not([disabled])').waitFor();
  await page.locator('#startButton').click();
  await page.locator('#gameScreen:not(.hidden)').waitFor();
  await guestPage.locator('#gameScreen:not(.hidden)').waitFor();
  await page.locator('#handCards .hand-card').first().click();
  await page.locator('#confirmPlayButton').click();
  await guestPage.locator('#handCards .hand-card').first().click();
  await guestPage.locator('#confirmPlayButton').click();
  const chooseRow = page.locator('.card-row.selectable').first();
  const guestChooseRow = guestPage.locator('.card-row.selectable').first();
  await Promise.race([
    chooseRow.waitFor({ timeout: 3000 }).then(() => chooseRow.click()),
    guestChooseRow.waitFor({ timeout: 3000 }).then(() => guestChooseRow.click()),
    page.waitForFunction(() => document.querySelector('#roundLabel')?.textContent?.includes('第 2 /'), null, { timeout: 3000 })
  ]).catch(() => {});
  await page.waitForFunction(() => document.querySelector('#roundLabel')?.textContent?.includes('第 2 /'));
  const secondRoundRemainingSeconds = await page.evaluate(() =>
    Math.ceil(Math.max(0, state.turnDeadline - serverNow()) / 1000));
  if (secondRoundRemainingSeconds < 58) {
    throw new Error(`Round timer started before resolution animations completed: ${secondRoundRemainingSeconds}s remaining.`);
  }
  await page.screenshot({ path: path.join(output, 'bull-king-game-desktop.png'), fullPage: true });
  await guestPage.screenshot({ path: path.join(output, 'bull-king-game-mobile.png'), fullPage: true });
  for (let round = 2; round <= 10; round += 1) await playRound(page, guestPage, round);
  const scoreSteps = await page.evaluate(() => window.__bullKingScoreSteps || []);
  if (scoreSteps.length < 2 || scoreSteps.some(step => ![1, 2, 3, 5, 7].includes(step.bulls))) {
    throw new Error(`Scores were not applied one eaten card at a time: ${JSON.stringify(scoreSteps)}`);
  }
  await page.locator('#resultScreen:not(.hidden)').waitFor();
  await guestPage.locator('#resultScreen:not(.hidden)').waitFor();
  await page.locator('#rematchButton').click();
  await guestPage.locator('#rematchConfirmModal:not(.hidden)').waitFor();
  await guestPage.locator('#agreeRematchButton').click();
  await page.locator('#lobbyScreen:not(.hidden)').waitFor();
  await guestPage.locator('#lobbyScreen:not(.hidden)').waitFor();
  await guestPage.locator('#readyButton').click();
  await page.locator('#readyButton').click();
  await page.locator('#startButton:not([disabled])').waitFor();
  await page.locator('#startButton').click();
  await page.locator('#gameScreen:not(.hidden)').waitFor();
  const rematchVerified = await page.locator('#viewLastScoreButton:not(.hidden)').isVisible();
  if (!rematchVerified) throw new Error('Rematch did not preserve the previous score for the next game.');
  if (errors.length) throw new Error(`Browser errors: ${JSON.stringify(errors)}`);
  console.log(JSON.stringify({ roomCode, players, lobbyConnectionStates, home, initialProfile, lobbyHostAvatar, liveProfileSync, roomActions, roomChoiceTime: 15, retractVerified: true, initialHands, secondRoundRemainingSeconds, scoreStepCount: scoreSteps.length, completedRounds: 10, rematchVerified, screenshots: output }, null, 2));
  await guest.close();
  await host.close();
  await api.close();
} finally {
  await browser.close();
}
