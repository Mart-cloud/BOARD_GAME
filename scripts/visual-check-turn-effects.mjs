import { createRequire } from 'node:module';
import fs from 'node:fs/promises';
import path from 'node:path';

const require = createRequire(import.meta.url);
const playwrightRoot = process.env.BOARDGAME_PLAYWRIGHT_CORE || 'H:/Board_game_download/edge-boardgame-check/node_modules/playwright-core';
const { chromium } = require(playwrightRoot);
const projectRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/(?:[A-Za-z]:)/, value => value.slice(1))), '..');
const output = path.join(projectRoot, 'deploy', 'visual-check');
const serverUrl = process.env.BOARDGAME_VISUAL_URL || 'http://127.0.0.1:5080';
const executablePath = process.env.BOARDGAME_BROWSER || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';

await fs.mkdir(output, { recursive: true });
const browser = await chromium.launch({ executablePath, headless: true });
try {
  const context = await browser.newContext({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 1 });
  await context.addInitScript(() => localStorage.setItem('boardGameVolume', '0'));
  const page = await context.newPage();
  await page.goto(`${serverUrl}/test_room`, { waitUntil: 'networkidle' });
  await page.locator('#gameView').waitFor({ state: 'visible' });
  await page.waitForTimeout(220);

  const assets = await page.evaluate(() => ({
    style: document.querySelector('link[href^="/styles.css"]').getAttribute('href'),
    script: document.querySelector('script[src^="/app.js"]').getAttribute('src')
  }));
  if (!assets.style.includes('?v=') || !assets.script.includes('?v=')) {
    throw new Error(`Test room assets are not versioned: ${JSON.stringify(assets)}`);
  }

  const avatarAssets = await page.evaluate(async () => {
    const expected = {
      capybara: '卡皮巴拉（水豚）',
      penguin: '企鹅',
      rabbit: '兔子',
      cockroach: '蟑螂'
    };
    const results = [];
    for (const [id, label] of Object.entries(expected)) {
      const inputs = [...document.querySelectorAll(`input[type="radio"][value="${id}"]`)];
      const images = inputs.map(input => input.closest('.avatar-option')?.querySelector('img'));
      await Promise.all(images.filter(Boolean).map(image => image.decode()));
      results.push({
        id,
        label,
        pickerCount: inputs.length,
        titleMatches: inputs.every(input => input.closest('.avatar-option')?.title === label),
        imagesValid: images.length === 2 && images.every(image =>
          image?.naturalWidth === 64 && image?.naturalHeight === 64 && image.alt === label)
      });
    }
    return results;
  });
  if (avatarAssets.some(avatar => avatar.pickerCount !== 2 || !avatar.titleMatches || !avatar.imagesValid)) {
    throw new Error(`New avatar assets are not wired into both pickers: ${JSON.stringify(avatarAssets)}`);
  }
  await page.locator('#identityDialog').evaluate(dialog => dialog.showModal());
  await page.screenshot({ path: path.join(output, 'avatar-picker-expanded-desktop.png') });
  await page.locator('#identityDialog').evaluate(dialog => dialog.close());

  await page.locator('#testConsoleToggle').click();
  await page.locator('#testConsolePanel.is-open').waitFor();
  await page.waitForTimeout(240);
  const consoleLayout = await page.evaluate(() => {
    const panel = document.querySelector('#testConsolePanel').getBoundingClientRect();
    const indicators = document.querySelector('.game-state-indicators').getBoundingClientRect();
    const overlapWidth = Math.max(0, Math.min(panel.right, indicators.right) - Math.max(panel.left, indicators.left));
    const overlapHeight = Math.max(0, Math.min(panel.bottom, indicators.bottom) - Math.max(panel.top, indicators.top));
    return { overlapArea: overlapWidth * overlapHeight, panelLeft: panel.left, indicatorsRight: indicators.right };
  });
  if (consoleLayout.overlapArea > 0) {
    throw new Error(`Test console covers game indicators: ${JSON.stringify(consoleLayout)}`);
  }

  const tableColors = {};
  for (const color of ['red', 'yellow', 'green', 'blue']) {
    await page.locator('#testCardColor').selectOption(color);
    await page.locator('#testTopButton').click();
    await page.waitForFunction(expected => document.querySelector('#gameTable').dataset.activeColor === expected, color);
    await page.waitForTimeout(460);
    tableColors[color] = await page.locator('#gameTable').evaluate(element => getComputedStyle(element).backgroundColor);
  }
  if (new Set(Object.values(tableColors)).size !== 4) {
    throw new Error(`Table colors are not distinct: ${JSON.stringify(tableColors)}`);
  }

  await page.evaluate(() => {
    const room = eval('appState.room');
    room.game.pendingDrawCount = 2;
    renderGame(room);
  });
  const penaltyIndicatorStarted = await page.evaluate(() => ({
    hidden: document.querySelector('#pendingDrawIndicator').hidden,
    text: document.querySelector('#pendingDrawIndicator').textContent.replace(/\s+/g, ''),
    drawPileCount: document.querySelector('#drawCount').textContent,
    animation: getComputedStyle(document.querySelector('#pendingDrawIndicator')).animationName
  }));
  if (penaltyIndicatorStarted.hidden || !penaltyIndicatorStarted.text.includes('累计罚牌+2') ||
      penaltyIndicatorStarted.drawPileCount.startsWith('+') || penaltyIndicatorStarted.animation !== 'pending-draw-update') {
    throw new Error(`Penalty indicator did not open publicly: ${JSON.stringify(penaltyIndicatorStarted)}`);
  }
  await page.evaluate(() => {
    const room = eval('appState.room');
    room.game.pendingDrawCount = 6;
    renderGame(room);
  });
  const penaltyIndicatorStacked = await page.evaluate(() => ({
    hidden: document.querySelector('#pendingDrawIndicator').hidden,
    text: document.querySelector('#pendingDrawIndicator').textContent.replace(/\s+/g, ''),
    animation: getComputedStyle(document.querySelector('#pendingDrawIndicator')).animationName
  }));
  if (penaltyIndicatorStacked.hidden || !penaltyIndicatorStacked.text.includes('累计罚牌+6') ||
      penaltyIndicatorStacked.animation !== 'pending-draw-update') {
    throw new Error(`Penalty indicator did not update after stacking: ${JSON.stringify(penaltyIndicatorStacked)}`);
  }
  await page.screenshot({ path: path.join(output, 'pending-draw-public-desktop.png') });
  await page.evaluate(() => {
    const room = eval('appState.room');
    room.game.pendingDrawCount = 0;
    renderGame(room);
  });
  if (!(await page.locator('#pendingDrawIndicator').isHidden())) {
    throw new Error('Penalty indicator remained visible after the penalty was settled.');
  }
  await page.locator('#testNormalCountdown').click();
  await page.waitForTimeout(120);

  const sampleBreatheOpacity = async (count, interval) => page.locator('#gameTable').evaluate(async (element, options) => {
    const samples = [];
    for (let index = 0; index < options.count; index += 1) {
      samples.push(Number.parseFloat(getComputedStyle(element, '::before').opacity));
      await new Promise(resolve => setTimeout(resolve, options.interval));
    }
    return { min: Math.min(...samples), max: Math.max(...samples) };
  }, { count, interval });
  const normalBreathe = await sampleBreatheOpacity(10, 170);

  const normal = await page.evaluate(() => ({
    direction: document.querySelector('#directionLabel').textContent,
    directionLabel: document.querySelector('#directionLabel').getAttribute('aria-label'),
    activeColorIndicatorExists: Boolean(document.querySelector('#activeColorLabel')),
    activeColor: document.querySelector('#gameTable').dataset.activeColor,
    background: getComputedStyle(document.querySelector('#gameTable')).backgroundColor,
    tableClasses: document.querySelector('#gameTable').className,
    breatheAnimation: getComputedStyle(document.querySelector('#gameTable'), '::before').animationName,
    breatheDuration: getComputedStyle(document.querySelector('#gameTable'), '::before').animationDuration
  }));
  const normalDirectionValid = (normal.direction === '↺' && normal.directionLabel.includes('右侧')) ||
    (normal.direction === '↻' && normal.directionLabel.includes('左侧'));
  if (!normalDirectionValid ||
      normal.activeColorIndicatorExists || normal.activeColor !== 'blue' ||
      !normal.tableClasses.includes('is-my-turn') || normal.breatheAnimation !== 'table-turn-breathe' ||
      normal.breatheDuration !== '1.7s' || normalBreathe.max - normalBreathe.min < .65) {
    throw new Error(`Normal turn indicators are invalid: ${JSON.stringify(normal)}`);
  }
  await page.screenshot({ path: path.join(output, 'turn-breathe-desktop.png') });

  await page.locator('#testCriticalCountdown').click();
  await page.locator('#gameTable.is-turn-critical').waitFor();
  const criticalBreathe = await sampleBreatheOpacity(10, 60);
  const critical = await page.evaluate(() => ({
    tableClasses: document.querySelector('#gameTable').className,
    animation: getComputedStyle(document.querySelector('#gameTable'), '::before').animationName,
    animationDuration: getComputedStyle(document.querySelector('#gameTable'), '::before').animationDuration,
    background: getComputedStyle(document.querySelector('#gameTable')).backgroundColor,
    timerClasses: document.querySelector('.timer').className
  }));
  if (!critical.tableClasses.includes('is-turn-critical') || critical.animation !== 'table-critical-breathe' ||
      critical.animationDuration !== '0.6s' || critical.background !== normal.background ||
      !critical.timerClasses.includes('is-critical') || criticalBreathe.max - criticalBreathe.min < .8) {
    throw new Error(`Critical turn state is invalid: ${JSON.stringify(critical)}`);
  }
  await page.screenshot({ path: path.join(output, 'turn-critical-desktop.png') });

  await page.locator('#testNormalCountdown').click();
  await page.locator('#testReversePreview').click();
  await page.waitForTimeout(180);
  const preview = await page.evaluate(() => ({
    indicatorClasses: document.querySelector('#directionLabel').className,
    effectCount: document.querySelectorAll('.direction-reverse-effect').length,
    effectAnimation: getComputedStyle(document.querySelector('.direction-reverse-effect')).animationName
  }));
  if (!preview.indicatorClasses.includes('is-reversing') || preview.effectCount !== 1 ||
      preview.effectAnimation !== 'direction-reverse-wave') {
    throw new Error(`Reverse preview is invalid: ${JSON.stringify(preview)}`);
  }

  await page.evaluate(() => {
    const room = eval('appState.room');
    room.game.direction = room.game.direction === 'clockwise' ? 'counterclockwise' : 'clockwise';
    renderGame(room);
    animateDirectionChange();
  });
  await page.waitForTimeout(180);
  const reversed = await page.evaluate(() => ({
    direction: document.querySelector('#directionLabel').textContent,
    directionLabel: document.querySelector('#directionLabel').getAttribute('aria-label'),
    indicatorClasses: document.querySelector('#directionLabel').className,
    effectCount: document.querySelectorAll('.direction-reverse-effect').length,
    effectAnimation: getComputedStyle(document.querySelector('.direction-reverse-effect')).animationName
  }));
  const reversedDirectionValid = reversed.direction !== normal.direction &&
    ((reversed.direction === '↺' && reversed.directionLabel.includes('右侧')) ||
     (reversed.direction === '↻' && reversed.directionLabel.includes('左侧')));
  if (!reversedDirectionValid ||
      !reversed.indicatorClasses.includes('is-reversing') || reversed.effectCount !== 1 ||
      reversed.effectAnimation !== 'direction-reverse-wave') {
    throw new Error(`Reverse animation is invalid: ${JSON.stringify(reversed)}`);
  }
  await page.screenshot({ path: path.join(output, 'direction-reverse-desktop.png') });

  await page.locator('#testUnoPreview').click();
  await page.waitForFunction(() => eval('appState.unoAudio').readyState >= HTMLMediaElement.HAVE_METADATA);
  await page.waitForTimeout(260);
  const unoDesktop = await page.evaluate(() => {
    const effect = document.querySelector('.uno-comic-effect');
    const burst = effect?.querySelector('.uno-comic-burst');
    const rect = burst?.getBoundingClientRect();
    const audio = eval('appState.unoAudio');
    return {
      volume: eval('appState.volume'),
      effectCount: document.querySelectorAll('.uno-comic-effect').length,
      rayCount: effect?.querySelectorAll('.uno-comic-rays i').length || 0,
      label: burst?.textContent.trim() || '',
      animation: burst ? getComputedStyle(burst).animationName : '',
      animationDuration: burst ? getComputedStyle(burst).animationDuration : '',
      audioUrl: audio.currentSrc || audio.src,
      audioDuration: audio.duration,
      audioCurrentTime: audio.currentTime,
      audioPaused: audio.paused,
      audioReadyState: audio.readyState,
      audioNetworkState: audio.networkState,
      audioCanPlay: audio.canPlayType('audio/mp4'),
      audioError: audio.error ? `${audio.error.code}: ${audio.error.message}` : eval('appState.unoAudioLastError'),
      inside: Boolean(rect && rect.left >= 0 && rect.top >= 0 && rect.right <= innerWidth && rect.bottom <= innerHeight)
    };
  });
  if (unoDesktop.volume !== .7 || unoDesktop.effectCount !== 1 || unoDesktop.rayCount !== 12 ||
      !unoDesktop.label.includes('UNO!') || unoDesktop.animation !== 'uno-comic-burst' ||
      unoDesktop.animationDuration !== '2.304s' || !unoDesktop.audioUrl.endsWith('/assets/audio/uno.wav') ||
      Math.abs(unoDesktop.audioDuration - 2.304) > .02 || unoDesktop.audioCurrentTime <= 0 ||
      unoDesktop.audioPaused || !unoDesktop.inside) {
    throw new Error(`UNO desktop preview is invalid: ${JSON.stringify(unoDesktop)}`);
  }
  await page.screenshot({ path: path.join(output, 'uno-comic-desktop.png') });

  await page.evaluate(() => {
    const room = eval('appState.room');
    const now = Date.now();
    room.game.turnSequence += 1;
    room.game.turnSeconds = 45;
    room.game.turnStartsUtc = new Date(now + 800).toISOString();
    room.game.turnDeadlineUtc = new Date(now + 45_800).toISOString();
    renderGame(room);
  });
  await page.waitForTimeout(120);
  const unoIntermission = await page.evaluate(() => ({
    timer: document.querySelector('#timerValue').textContent,
    timerClasses: document.querySelector('.timer').className,
    tableClasses: document.querySelector('#gameTable').className,
    turnBadge: document.querySelector('#turnBadge').textContent,
    hint: document.querySelector('#actionHint').textContent,
    drawDisabled: document.querySelector('#drawPile').disabled
  }));
  if (unoIntermission.timer !== '45' || !unoIntermission.timerClasses.includes('is-paused') ||
      unoIntermission.tableClasses.includes('is-my-turn') || !unoIntermission.turnBadge.includes('即将开始') ||
      !unoIntermission.hint.includes('特效结束后') || !unoIntermission.drawDisabled) {
    throw new Error(`UNO intermission did not pause the next turn: ${JSON.stringify(unoIntermission)}`);
  }
  await page.waitForTimeout(760);
  const turnAfterUno = await page.evaluate(() => ({
    timerClasses: document.querySelector('.timer').className,
    tableClasses: document.querySelector('#gameTable').className,
    turnAnnouncement: document.querySelector('#turnAnnouncement').textContent,
    drawDisabled: document.querySelector('#drawPile').disabled
  }));
  if (turnAfterUno.timerClasses.includes('is-paused') || !turnAfterUno.tableClasses.includes('is-my-turn') ||
      !turnAfterUno.turnAnnouncement.includes('轮到你了') || turnAfterUno.drawDisabled) {
    throw new Error(`Next turn did not start independently after UNO: ${JSON.stringify(turnAfterUno)}`);
  }

  await page.waitForFunction(() =>
    !document.querySelector('.uno-comic-effect') &&
    !document.querySelector('#turnAnnouncement')?.classList.contains('is-visible'));

  await page.locator('#testDrawEffectCount').fill('6');
  await page.locator('#testPenaltyDrawPreview').click();
  await page.waitForTimeout(160);
  const drawPenalty = await page.evaluate(() => ({
    flightCount: document.querySelectorAll('.draw-card-flight.is-penalty').length,
    label: document.querySelector('.draw-count-effect.is-penalty')?.textContent.trim() || '',
    labelAnimation: document.querySelector('.draw-count-effect.is-penalty')
      ? getComputedStyle(document.querySelector('.draw-count-effect.is-penalty')).animationName
      : ''
  }));
  if (drawPenalty.flightCount !== 6 || !drawPenalty.label.includes('+6') ||
      drawPenalty.labelAnimation !== 'draw-count-pop') {
    throw new Error(`Penalty draw preview is invalid: ${JSON.stringify(drawPenalty)}`);
  }
  await page.screenshot({ path: path.join(output, 'draw-penalty-six-desktop.png') });
  await page.waitForTimeout(1180);

  await page.locator('#testDrawEffectCount').fill('1');
  await page.locator('#testDrawPreview').click();
  await page.waitForTimeout(140);
  const drawNormal = await page.evaluate(() => ({
    flightCount: document.querySelectorAll('.draw-card-flight:not(.is-penalty)').length,
    label: document.querySelector('.draw-count-effect:not(.is-penalty)')?.textContent.trim() || ''
  }));
  if (drawNormal.flightCount !== 1 || !drawNormal.label.includes('+1')) {
    throw new Error(`Normal draw preview is invalid: ${JSON.stringify(drawNormal)}`);
  }
  await page.screenshot({ path: path.join(output, 'draw-normal-one-desktop.png') });
  await page.waitForFunction(() => !document.querySelector('.draw-count-effect'));

  await page.locator('#testBeforeShuffleDrawCount').fill('4');
  await page.locator('#testAfterShuffleDrawCount').fill('8');
  const splitDrawPlan = await page.evaluate(() => eval('createCardGainSequencePlan')(12, 4, true));
  if (!splitDrawPlan.includesShuffle || splitDrawPlan.beforeShuffleCount !== 4 || splitDrawPlan.afterShuffleCount !== 8) {
    throw new Error(`Automatic split draw plan is invalid: ${JSON.stringify(splitDrawPlan)}`);
  }
  await page.locator('#testSplitDrawPreview').click();
  await page.waitForTimeout(160);
  const splitDrawBefore = await page.evaluate(() => ({
    flightCount: document.querySelectorAll('.draw-card-flight.is-penalty').length,
    label: document.querySelector('.draw-count-effect.is-penalty')?.textContent.trim() || '',
    shuffleVisible: Boolean(document.querySelector('.shuffle-banner'))
  }));
  if (splitDrawBefore.flightCount !== 4 || !splitDrawBefore.label.includes('+4') || splitDrawBefore.shuffleVisible) {
    throw new Error(`Pre-shuffle draw stage is invalid: ${JSON.stringify(splitDrawBefore)}`);
  }
  await page.screenshot({ path: path.join(output, 'draw-split-before-shuffle-desktop.png') });

  await page.locator('.shuffle-banner').waitFor({ state: 'visible', timeout: 3000 });
  const splitDrawShuffle = await page.evaluate(() => ({
    banner: document.querySelector('.shuffle-banner')?.textContent.trim() || '',
    shuffleCards: document.querySelectorAll('.shuffle-card').length,
    drawLabels: document.querySelectorAll('.draw-count-effect').length
  }));
  if (!splitDrawShuffle.banner || splitDrawShuffle.shuffleCards !== 7 || splitDrawShuffle.drawLabels !== 0) {
    throw new Error(`Shuffle stage is invalid: ${JSON.stringify(splitDrawShuffle)}`);
  }
  await page.screenshot({ path: path.join(output, 'draw-split-shuffle-desktop.png') });

  await page.waitForFunction(() =>
    [...document.querySelectorAll('.draw-count-effect.is-penalty')]
      .some(element => element.textContent.includes('+8')), null, { timeout: 4000 });
  const splitDrawAfter = await page.evaluate(() => ({
    flightCount: document.querySelectorAll('.draw-card-flight.is-penalty').length,
    label: document.querySelector('.draw-count-effect.is-penalty')?.textContent.trim() || '',
    shuffleVisible: Boolean(document.querySelector('.shuffle-banner'))
  }));
  if (splitDrawAfter.flightCount !== 8 || !splitDrawAfter.label.includes('+8') || splitDrawAfter.shuffleVisible) {
    throw new Error(`Post-shuffle draw stage is invalid: ${JSON.stringify(splitDrawAfter)}`);
  }
  await page.screenshot({ path: path.join(output, 'draw-split-after-shuffle-desktop.png') });
  await page.waitForFunction(() => !document.querySelector('.draw-count-effect'));

  const automaticSplitTarget = await page.evaluate(() => {
    const current = structuredClone(eval('appState.room'));
    const target = current.game.players.find(player => player.playerId !== current.myPlayerId)
      || current.game.players[0];
    const previous = structuredClone(current);
    previous.game.drawPileCount = 4;
    const next = structuredClone(previous);
    next.game.shuffleCount = previous.game.shuffleCount + 1;
    next.game.players.find(player => player.playerId === target.playerId).handCount += 12;
    handleServerMessage({ type: 'room.snapshot', payload: previous, events: [] });
    handleServerMessage({ type: 'room.snapshot', payload: next, events: ['draw_penalty_taken'] });
    return target.playerId;
  });
  await page.waitForTimeout(160);
  const automaticSplitBefore = await page.evaluate(playerId => ({
    target: playerId,
    label: document.querySelector('.draw-count-effect.is-penalty')?.textContent.trim() || '',
    flightCount: document.querySelectorAll('.draw-card-flight.is-penalty').length,
    shuffleVisible: Boolean(document.querySelector('.shuffle-banner'))
  }), automaticSplitTarget);
  if (!automaticSplitBefore.label.includes('+4') || automaticSplitBefore.flightCount !== 4 || automaticSplitBefore.shuffleVisible) {
    throw new Error(`Automatic pre-shuffle stage is invalid: ${JSON.stringify(automaticSplitBefore)}`);
  }
  await page.locator('.shuffle-banner').waitFor({ state: 'visible', timeout: 3000 });
  await page.waitForFunction(() =>
    [...document.querySelectorAll('.draw-count-effect.is-penalty')]
      .some(element => element.textContent.includes('+8')), null, { timeout: 4000 });
  const automaticSplitAfter = await page.evaluate(() => ({
    label: document.querySelector('.draw-count-effect.is-penalty')?.textContent.trim() || '',
    flightCount: document.querySelectorAll('.draw-card-flight.is-penalty').length,
    shuffleVisible: Boolean(document.querySelector('.shuffle-banner'))
  }));
  if (!automaticSplitAfter.label.includes('+8') || automaticSplitAfter.flightCount !== 8 || automaticSplitAfter.shuffleVisible) {
    throw new Error(`Automatic post-shuffle stage is invalid: ${JSON.stringify(automaticSplitAfter)}`);
  }
  await page.waitForFunction(() => !document.querySelector('.draw-count-effect'));

  await page.locator('#testConsoleClose').click();

  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(220);
  const mobile = await page.evaluate(() => {
    const indicators = document.querySelector('.game-state-indicators').getBoundingClientRect();
    const settings = document.querySelector('#gameSettingsButton').getBoundingClientRect();
    const overlapWidth = Math.max(0, Math.min(indicators.right, settings.right) - Math.max(indicators.left, settings.left));
    const overlapHeight = Math.max(0, Math.min(indicators.bottom, settings.bottom) - Math.max(indicators.top, settings.top));
    return {
      indicators: { left: indicators.left, top: indicators.top, right: indicators.right, bottom: indicators.bottom },
      settings: { left: settings.left, top: settings.top, right: settings.right, bottom: settings.bottom },
      overlapArea: overlapWidth * overlapHeight,
      viewportWidth: innerWidth
    };
  });
  if (mobile.overlapArea > 0 || mobile.indicators.left < 0 || mobile.indicators.right > mobile.viewportWidth) {
    throw new Error(`Mobile indicators overlap or overflow: ${JSON.stringify(mobile)}`);
  }
  await page.evaluate(() => {
    const room = eval('appState.room');
    room.game.pendingDrawCount = 12;
    renderGame(room);
  });
  const penaltyIndicatorMobile = await page.evaluate(() => {
    const indicator = document.querySelector('#pendingDrawIndicator').getBoundingClientRect();
    const opponents = [...document.querySelectorAll('.opponent')].map(element => element.getBoundingClientRect());
    const overlapArea = opponents.reduce((largest, opponent) => {
      const width = Math.max(0, Math.min(indicator.right, opponent.right) - Math.max(indicator.left, opponent.left));
      const height = Math.max(0, Math.min(indicator.bottom, opponent.bottom) - Math.max(indicator.top, opponent.top));
      return Math.max(largest, width * height);
    }, 0);
    return {
      text: document.querySelector('#pendingDrawIndicator').textContent.replace(/\s+/g, ''),
      left: indicator.left,
      right: indicator.right,
      top: indicator.top,
      bottom: indicator.bottom,
      overlapArea,
      viewportWidth: innerWidth,
      viewportHeight: innerHeight
    };
  });
  if (!penaltyIndicatorMobile.text.includes('累计罚牌+12') || penaltyIndicatorMobile.left < 0 ||
      penaltyIndicatorMobile.right > penaltyIndicatorMobile.viewportWidth || penaltyIndicatorMobile.overlapArea > 0) {
    throw new Error(`Mobile penalty indicator is invalid: ${JSON.stringify(penaltyIndicatorMobile)}`);
  }
  await page.screenshot({ path: path.join(output, 'pending-draw-public-mobile.png') });
  await page.evaluate(() => {
    const room = eval('appState.room');
    room.game.pendingDrawCount = 0;
    renderGame(room);
  });
  await page.evaluate(() => {
    const room = eval('appState.room');
    animateUnoDeclaration(room, room.game.currentPlayerId, false);
  });
  await page.waitForTimeout(260);
  const unoMobile = await page.locator('.uno-comic-burst').evaluate(element => {
    const rect = element.getBoundingClientRect();
    return {
      left: rect.left,
      right: rect.right,
      top: rect.top,
      bottom: rect.bottom,
      viewportWidth: innerWidth,
      viewportHeight: innerHeight,
      inside: rect.left >= 0 && rect.top >= 0 && rect.right <= innerWidth && rect.bottom <= innerHeight
    };
  });
  if (!unoMobile.inside) throw new Error(`UNO mobile preview is out of bounds: ${JSON.stringify(unoMobile)}`);
  await page.screenshot({ path: path.join(output, 'turn-indicators-mobile.png') });
  await page.screenshot({ path: path.join(output, 'uno-comic-mobile.png') });

  console.log(JSON.stringify({ assets, avatarAssets, consoleLayout, tableColors, penaltyIndicatorStarted, penaltyIndicatorStacked, normal, normalBreathe, critical, criticalBreathe, preview, reversed, unoDesktop, unoIntermission, turnAfterUno, drawPenalty, drawNormal, splitDrawPlan, splitDrawBefore, splitDrawShuffle, splitDrawAfter, automaticSplitBefore, automaticSplitAfter, mobile, penaltyIndicatorMobile, unoMobile, screenshots: output }, null, 2));
  await context.close();
} finally {
  await browser.close();
}
