import { createRequire } from 'node:module';
import fs from 'node:fs/promises';
import path from 'node:path';

const require = createRequire(import.meta.url);
const playwrightRoot = process.env.BOARDGAME_PLAYWRIGHT_CORE ||
  'H:/Board_game_download/edge-boardgame-check/node_modules/playwright-core';
const { chromium } = require(playwrightRoot);
const projectRoot = path.resolve(
  path.dirname(new URL(import.meta.url).pathname.replace(/^\/(?:[A-Za-z]:)/, value => value.slice(1))),
  '..');
const inputPath = path.join(projectRoot, 'src', 'BoardGame.Server', 'wwwroot', 'assets', 'audio', 'uno.m4a');
const outputPath = path.join(projectRoot, 'src', 'BoardGame.Server', 'wwwroot', 'assets', 'audio', 'uno.wav');
const executablePath = process.env.BOARDGAME_BROWSER ||
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';

const input = await fs.readFile(inputPath);
const browser = await chromium.launch({ executablePath, headless: true });
try {
  const page = await browser.newPage();
  const wavBase64 = await page.evaluate(async encoded => {
    const compressed = Uint8Array.from(atob(encoded), character => character.charCodeAt(0));
    const context = new AudioContext();
    const decoded = await context.decodeAudioData(compressed.buffer);
    const channelCount = Math.min(2, decoded.numberOfChannels);
    const bytesPerSample = 2;
    const dataLength = decoded.length * channelCount * bytesPerSample;
    const wav = new ArrayBuffer(44 + dataLength);
    const view = new DataView(wav);
    const writeText = (offset, value) => {
      for (let index = 0; index < value.length; index += 1) {
        view.setUint8(offset + index, value.charCodeAt(index));
      }
    };

    writeText(0, 'RIFF');
    view.setUint32(4, 36 + dataLength, true);
    writeText(8, 'WAVE');
    writeText(12, 'fmt ');
    view.setUint32(16, 16, true);
    view.setUint16(20, 1, true);
    view.setUint16(22, channelCount, true);
    view.setUint32(24, decoded.sampleRate, true);
    view.setUint32(28, decoded.sampleRate * channelCount * bytesPerSample, true);
    view.setUint16(32, channelCount * bytesPerSample, true);
    view.setUint16(34, bytesPerSample * 8, true);
    writeText(36, 'data');
    view.setUint32(40, dataLength, true);

    let offset = 44;
    for (let frame = 0; frame < decoded.length; frame += 1) {
      for (let channel = 0; channel < channelCount; channel += 1) {
        const sample = Math.max(-1, Math.min(1, decoded.getChannelData(channel)[frame]));
        view.setInt16(offset, sample < 0 ? sample * 0x8000 : sample * 0x7fff, true);
        offset += bytesPerSample;
      }
    }

    const bytes = new Uint8Array(wav);
    let binary = '';
    for (let offset = 0; offset < bytes.length; offset += 0x8000) {
      binary += String.fromCharCode(...bytes.subarray(offset, offset + 0x8000));
    }
    return btoa(binary);
  }, input.toString('base64'));
  await fs.writeFile(outputPath, Buffer.from(wavBase64, 'base64'));
} finally {
  await browser.close();
}

const output = await fs.readFile(outputPath);
const channels = output.readUInt16LE(22);
const sampleRate = output.readUInt32LE(24);
const bitsPerSample = output.readUInt16LE(34);
const dataLength = output.readUInt32LE(40);
const durationMilliseconds = Math.round(
  dataLength * 1000 / (sampleRate * channels * bitsPerSample / 8));
console.log(JSON.stringify({ outputPath, channels, sampleRate, bitsPerSample, dataLength, durationMilliseconds }));
