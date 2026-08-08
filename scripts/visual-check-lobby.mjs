import { createRequire } from 'node:module';
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';

const require = createRequire(import.meta.url);
const playwrightRoot = process.env.BOARDGAME_PLAYWRIGHT_CORE || 'H:/Board_game_download/edge-boardgame-check/node_modules/playwright-core';
const { chromium } = require(playwrightRoot);
const projectRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/(?:[A-Za-z]:)/, value => value.slice(1))), '..');
const output = path.join(projectRoot, 'deploy', 'visual-check');
const serverUrl = process.env.BOARDGAME_VISUAL_URL || 'http://127.0.0.1:5083';
const executablePath = process.env.BOARDGAME_BROWSER || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';

await fs.mkdir(output, { recursive: true });
const server = spawn('dotnet', [
  'run', '--project', 'src/BoardGame.Server/BoardGame.Server.csproj',
  '-c', 'Release', '--no-build', '--urls', serverUrl
], { cwd: projectRoot, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });

async function waitForServer() {
  for (let attempt = 0; attempt < 40; attempt += 1) {
    try {
      const response = await fetch(`${serverUrl}/api/health`);
      if (response.ok) return;
    } catch {}
    await new Promise(resolve => setTimeout(resolve, 250));
  }
  throw new Error('Lobby visual-check server did not start.');
}

function inspectLobby() {
  const viewport = { width: innerWidth, height: innerHeight };
  const visible = [...document.querySelectorAll('body *')].filter(element => {
    const style = getComputedStyle(element);
    const rect = element.getBoundingClientRect();
    return style.display !== 'none' && style.visibility !== 'hidden' && rect.width > 0 && rect.height > 0;
  });
  const horizontalOverflow = visible
    .filter(element => {
      const rect = element.getBoundingClientRect();
      return rect.left < -1 || rect.right > innerWidth + 1;
    })
    .map(element => ({ tag: element.tagName, className: element.className, text: element.textContent?.trim().slice(0, 40) }));
  const textOverflow = visible
    .filter(element => element.children.length === 0 && element.scrollWidth > element.clientWidth + 1)
    .map(element => ({ tag: element.tagName, className: element.className, text: element.textContent?.trim().slice(0, 40) }));
  return {
    viewport,
    title: document.title,
    h1: document.querySelector('h1')?.textContent,
    gameCount: document.querySelectorAll('.game-card').length,
    playableLinks: [...document.querySelectorAll('.game-card-link')].map(link => link.getAttribute('href')),
    horizontalOverflow,
    textOverflow,
    documentWidth: document.documentElement.scrollWidth
  };
}

let browser;
try {
  await waitForServer();
  browser = await chromium.launch({ executablePath, headless: true });
  const consoleErrors = [];
  const failedRequests = [];

  for (const viewport of [
    { name: 'desktop', width: 1440, height: 900 },
    { name: 'mobile', width: 390, height: 844 }
  ]) {
    const page = await browser.newPage({ viewport });
    page.on('console', message => {
      if (message.type() === 'error') consoleErrors.push(`${viewport.name}: ${message.text()}`);
    });
    page.on('requestfailed', request => failedRequests.push(`${viewport.name}: ${request.url()} ${request.failure()?.errorText}`));
    await page.goto(serverUrl, { waitUntil: 'networkidle' });
    await page.locator('#lobbyIdentityDialog[open]').waitFor({ state: 'visible' });
    if (viewport.name === 'desktop') {
      await page.screenshot({ path: path.join(output, 'lobby-identity-desktop.png'), fullPage: true });
    }
    await page.locator('#lobbyNameInput').fill(`大厅检查-${viewport.name}`);
    await page.locator('input[name="lobbyAvatar"][value="penguin"]').check({ force: true });
    await page.locator('#lobbyIdentityForm button[type="submit"]').click();
    await page.locator('#lobbyIdentityDialog').waitFor({ state: 'hidden' });
    const report = await page.evaluate(inspectLobby);
    if (report.title !== '好友牌局 - 游戏大厅' || report.h1 !== '今晚玩什么？') {
      throw new Error(`Unexpected lobby content: ${JSON.stringify(report)}`);
    }
    if (report.gameCount !== 4 || report.playableLinks.length !== 2 ||
        report.playableLinks[0] !== '/uno' || report.playableLinks[1] !== '/who-is-bull-king') {
      throw new Error(`Invalid game availability: ${JSON.stringify(report)}`);
    }
    if (report.horizontalOverflow.length || report.textOverflow.length || report.documentWidth > viewport.width) {
      throw new Error(`Lobby layout overflow: ${JSON.stringify(report)}`);
    }
    await page.screenshot({ path: path.join(output, `lobby-${viewport.name}.png`), fullPage: true });
    await page.locator('.game-card-link[href="/uno"]').click();
    await page.waitForURL(`${serverUrl}/uno`);
    await page.locator('#homeView').waitFor({ state: 'visible' });
    const unoReport = await page.evaluate(() => ({
      title: document.title,
      hasRules: Boolean(document.querySelector('#unoRulesTitle')),
      hasJoinForm: Boolean(document.querySelector('#joinForm')),
      hasIdentityDialog: Boolean(document.querySelector('#identityDialog')),
      documentWidth: document.documentElement.scrollWidth,
      viewportWidth: innerWidth
    }));
    if (unoReport.title !== 'UNO - 好友牌局' || !unoReport.hasRules ||
        unoReport.hasJoinForm || unoReport.hasIdentityDialog || unoReport.documentWidth > unoReport.viewportWidth) {
      throw new Error(`Invalid UNO home: ${JSON.stringify(unoReport)}`);
    }
    await page.screenshot({ path: path.join(output, `uno-home-${viewport.name}.png`), fullPage: true });
    await page.locator('#brandButton').click();
    await page.waitForURL(`${serverUrl}/`);
    await page.close();
  }

  if (consoleErrors.length || failedRequests.length) {
    throw new Error(`Browser errors: ${JSON.stringify({ consoleErrors, failedRequests })}`);
  }
  console.log('Lobby visual check passed for desktop and mobile.');
} finally {
  await browser?.close();
  server.kill();
}
