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

async function renderHandFixture(page, count, throughViewTransition = false) {
  await page.evaluate(({ cardCount, useViewTransition }) => {
    const current = structuredClone(eval('appState.room'));
    const sourceCards = current.game.myHand;
    current.game.myHand = Array.from({ length: cardCount }, (_, index) => ({
      ...sourceCards[index % sourceCards.length],
      id: `large-hand-${cardCount}-${index}`
    }));
    current.game.currentPlayerId = current.myPlayerId;
    current.game.currentPlayerName = current.players.find(player => player.playerId === current.myPlayerId)?.name || 'Player';
    current.game.players.find(player => player.playerId === current.myPlayerId).handCount = cardCount;
    current.game.pendingDrawCount = 0;
    current.game.hasDrawnThisTurn = false;
    current.game.mustPlayAfterPenalty = false;
    current.game.turnStartsUtc = new Date(Date.now() - 1000).toISOString();
    current.game.turnDeadlineUtc = new Date(Date.now() + 45000).toISOString();
    eval('appState.room = current');
    if (useViewTransition) {
      showView('home');
      renderRoomState();
    } else {
      renderGame(current);
    }
  }, { cardCount: count, useViewTransition: throughViewTransition });
  await page.waitForTimeout(180);
}

async function handMetrics(page) {
  return page.evaluate(() => {
    const hand = document.querySelector('#hand');
    const cards = [...hand.querySelectorAll('.card')];
    const handRect = hand.getBoundingClientRect();
    const cardRects = cards.map(card => card.getBoundingClientRect());
    const steps = cardRects.slice(1).map((rect, index) => rect.left - cardRects[index].left);
    const style = getComputedStyle(hand);
    return {
      count: cards.length,
      density: hand.dataset.density,
      overflowX: style.overflowX,
      handHeight: handRect.height,
      cardWidth: cardRects[0]?.width || 0,
      firstLeft: cardRects[0]?.left || 0,
      lastRight: cardRects.at(-1)?.right || 0,
      minStep: steps.length ? Math.min(...steps) : 0,
      maxStep: steps.length ? Math.max(...steps) : 0,
      viewportWidth: innerWidth,
      documentScrollWidth: document.documentElement.scrollWidth,
      zoneBackground: getComputedStyle(document.querySelector('.player-zone')).backgroundImage,
      handBackground: getComputedStyle(hand, '::before').backgroundImage
    };
  });
}

try {
  const context = await browser.newContext({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 1 });
  const page = await context.newPage();
  await page.goto(`${serverUrl}/test_room`, { waitUntil: 'networkidle' });
  await page.locator('#gameView').waitFor({ state: 'visible' });

  await page.setViewportSize({ width: 1920, height: 900 });
  await renderHandFixture(page, 18, true);
  const refreshMetrics = await handMetrics(page);
  await page.evaluate(() => layoutHand());
  const redrawMetrics = await handMetrics(page);
  if (refreshMetrics.density !== 'spacious' || refreshMetrics.minStep < 90 ||
      Math.abs(refreshMetrics.minStep - redrawMetrics.minStep) > 0.5) {
    throw new Error(`Refresh layout differs from redraw layout: ${JSON.stringify({ refreshMetrics, redrawMetrics })}`);
  }

  const cases = [
    { width: 1280, height: 800, count: 5, density: 'spacious', minStep: 90, screenshot: 'adaptive-hand-5-desktop.png' },
    { width: 1280, height: 800, count: 8, density: 'spacious', minStep: 90, screenshot: 'adaptive-hand-8-desktop.png' },
    { width: 1280, height: 800, count: 12, density: 'spacious', minStep: 80, screenshot: 'adaptive-hand-12-desktop.png' },
    { width: 1920, height: 900, count: 18, density: 'spacious', minStep: 90, screenshot: 'adaptive-hand-18-desktop.png' },
    { width: 1920, height: 900, count: 24, density: 'compact', minStep: 65, screenshot: 'adaptive-hand-24-desktop.png' },
    { width: 1280, height: 800, count: 40, density: 'dense', minStep: 7, screenshot: 'large-hand-40-desktop.png' },
    { width: 1024, height: 768, count: 50, density: 'dense', minStep: 7, screenshot: 'large-hand-50-compact-desktop.png' },
    { width: 1440, height: 900, count: 80, density: 'dense', minStep: 7, screenshot: 'large-hand-80-desktop.png' }
  ];
  const results = [];

  for (const testCase of cases) {
    await page.setViewportSize({ width: testCase.width, height: testCase.height });
    await renderHandFixture(page, testCase.count);
    const metrics = await handMetrics(page);
    if (metrics.count !== testCase.count || metrics.density !== testCase.density || metrics.overflowX !== 'visible' ||
        metrics.handHeight < 185 || metrics.firstLeft < -1 || metrics.lastRight > metrics.viewportWidth + 1 ||
        metrics.documentScrollWidth > metrics.viewportWidth || metrics.minStep < testCase.minStep ||
        metrics.zoneBackground === 'none' || metrics.handBackground === 'none') {
      throw new Error(`Large hand layout failed: ${JSON.stringify({ testCase, metrics })}`);
    }

    const hovered = page.locator('#hand .card').nth(Math.floor(testCase.count / 2));
    const hoverPoint = await hovered.evaluate(element => {
      const rect = element.getBoundingClientRect();
      for (let x = Math.ceil(rect.left) + 2; x < Math.floor(rect.right) - 2; x += 2) {
        for (let y = Math.ceil(rect.top) + 2; y < Math.floor(rect.bottom) - 2; y += 4) {
          const hit = document.elementFromPoint(x, y);
          if (hit === element || element.contains(hit)) return { x, y };
        }
      }
      return null;
    });
    if (!hoverPoint) {
      throw new Error(`Card has no exposed hover target: ${JSON.stringify({ testCase, metrics })}`);
    }
    await page.mouse.move(hoverPoint.x, hoverPoint.y);
    await page.waitForTimeout(180);
    const hover = await hovered.evaluate(element => {
      const rect = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      return {
        left: rect.left,
        right: rect.right,
        top: rect.top,
        bottom: rect.bottom,
        boxShadow: style.boxShadow,
        viewportWidth: innerWidth,
        viewportHeight: innerHeight
      };
    });
    if (hover.left < 0 || hover.right > hover.viewportWidth || hover.top < 0 ||
        hover.bottom > hover.viewportHeight || hover.boxShadow === 'none') {
      throw new Error(`Hovered card is not fully inspectable: ${JSON.stringify({ testCase, hover })}`);
    }

    await page.screenshot({ path: path.join(output, testCase.screenshot) });
    results.push({ testCase, metrics, hover });
  }

  console.log(JSON.stringify({ results, screenshots: output }, null, 2));
  await context.close();
} finally {
  await browser.close();
}
