'use strict';

const AVATARS = [
  ['snake', '蛇'], ['crab', '螃蟹'], ['horse', '马'], ['donkey', '驴'],
  ['camel', '骆驼'], ['crocodile', '鳄鱼'], ['shark', '鲨鱼'], ['cat', '猫'],
  ['dog', '狗'], ['butterfly', '蝴蝶'], ['sheep', '羊'], ['cow', '牛'],
  ['elephant', '大象'], ['tiger', '老虎'], ['zebra', '斑马'], ['gorilla', '猩猩'],
  ['capybara', '卡皮巴拉（水豚）'], ['penguin', '企鹅'], ['rabbit', '兔子'], ['cockroach', '蟑螂']
];

const identityDialog = document.querySelector('#lobbyIdentityDialog');
const identityForm = document.querySelector('#lobbyIdentityForm');
const nameInput = document.querySelector('#lobbyNameInput');
const avatarPicker = document.querySelector('#lobbyAvatarPicker');
const roomCodeInput = document.querySelector('#lobbyRoomCode');
const joinForm = document.querySelector('#lobbyJoinForm');
const joinButton = document.querySelector('#lobbyJoinButton');
let hasIdentity = Boolean(localStorage.getItem('boardGameName'));

function avatarUrl(avatarId) {
  return `/assets/avatars/${avatarId || 'cat'}.png`;
}

function toast(message, isError = false) {
  const element = document.createElement('div');
  element.className = `lobby-toast${isError ? ' is-error' : ''}`;
  element.textContent = message;
  document.querySelector('#lobbyToastRegion').append(element);
  window.setTimeout(() => element.remove(), 3600);
}

function buildAvatarPicker(selectedId) {
  avatarPicker.replaceChildren();
  AVATARS.forEach(([id, label]) => {
    const option = document.createElement('label');
    option.className = 'avatar-option';
    option.title = label;
    option.innerHTML = `
      <input type="radio" name="lobbyAvatar" value="${id}"${id === selectedId ? ' checked' : ''}>
      <img src="${avatarUrl(id)}" alt="${label}">`;
    avatarPicker.append(option);
  });
}

function selectedAvatar() {
  return document.querySelector('input[name="lobbyAvatar"]:checked')?.value || 'cat';
}

function selectAvatar(avatarId) {
  const input = document.querySelector(`input[name="lobbyAvatar"][value="${avatarId}"]`);
  if (input) input.checked = true;
}

function updateProfile(name, avatarId) {
  document.querySelector('#lobbyProfileName').textContent = name;
  document.querySelector('#lobbyProfileAvatar').src = avatarUrl(avatarId);
  nameInput.value = name;
  selectAvatar(avatarId);
}

async function saveIdentity(name, avatarId) {
  const response = await fetch('/api/guest', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      token: localStorage.getItem('boardGameToken'),
      name,
      avatarId
    })
  });
  if (!response.ok) throw new Error('暂时无法保存玩家资料，请稍后重试。');
  const guest = await response.json();
  localStorage.setItem('boardGameToken', guest.token);
  localStorage.setItem('boardGameName', guest.name);
  localStorage.setItem('boardGameAvatar', guest.avatarId);
  hasIdentity = true;
  updateProfile(guest.name, guest.avatarId);
  return guest;
}

function openIdentityDialog(editing = false) {
  const savedName = localStorage.getItem('boardGameName') || '';
  const savedAvatar = localStorage.getItem('boardGameAvatar') || 'cat';
  nameInput.value = savedName;
  selectAvatar(savedAvatar);
  document.querySelector('#identityTitle').textContent = editing ? '玩家设置' : '先认识一下';
  document.querySelector('#saveIdentityButton').textContent = editing ? '更新玩家资料' : '保存并进入大厅';
  document.querySelector('#identityCloseButton').hidden = !hasIdentity;
  if (!identityDialog.open) identityDialog.showModal();
  window.setTimeout(() => nameInput.focus(), 0);
}

async function resolveAndJoin(rawCode) {
  const code = rawCode.trim().toUpperCase();
  if (code.length !== 6) {
    document.querySelector('#joinHint').textContent = '请输入完整的六位房间码。';
    document.querySelector('#joinHint').classList.add('is-error');
    return;
  }

  joinButton.disabled = true;
  document.querySelector('#joinHint').textContent = '正在查找对应的牌桌…';
  document.querySelector('#joinHint').classList.remove('is-error');
  try {
    const response = await fetch(`/api/rooms/${encodeURIComponent(code)}`);
    const result = await response.json().catch(() => null);
    if (!response.ok || !result?.gamePath) {
      throw new Error(result?.message || '没有找到这个房间。');
    }
    location.assign(`${result.gamePath}?join=${encodeURIComponent(result.roomCode)}`);
  } catch (error) {
    document.querySelector('#joinHint').textContent = error.message;
    document.querySelector('#joinHint').classList.add('is-error');
    joinButton.disabled = false;
  }
}

identityForm.addEventListener('submit', async event => {
  event.preventDefault();
  const saveButton = document.querySelector('#saveIdentityButton');
  saveButton.disabled = true;
  try {
    await saveIdentity(nameInput.value.trim(), selectedAvatar());
    identityDialog.close();
    toast('玩家资料已保存。');
    const invitedCode = new URLSearchParams(location.search).get('join');
    if (invitedCode) {
      roomCodeInput.value = invitedCode.replace(/[^a-z0-9]/gi, '').toUpperCase().slice(0, 6);
      await resolveAndJoin(roomCodeInput.value);
    }
  } catch (error) {
    toast(error.message, true);
  } finally {
    saveButton.disabled = false;
  }
});

document.querySelector('#lobbyProfileButton').addEventListener('click', () => openIdentityDialog(true));
document.querySelector('#identityCloseButton').addEventListener('click', () => identityDialog.close());
identityDialog.addEventListener('cancel', event => {
  if (!hasIdentity) event.preventDefault();
});

roomCodeInput.addEventListener('input', event => {
  event.target.value = event.target.value.replace(/[^a-z0-9]/gi, '').toUpperCase();
  document.querySelector('#joinHint').textContent = '输入房间码后将自动进入对应的游戏。';
  document.querySelector('#joinHint').classList.remove('is-error');
});

joinForm.addEventListener('submit', event => {
  event.preventDefault();
  if (!hasIdentity) {
    openIdentityDialog();
    return;
  }
  resolveAndJoin(roomCodeInput.value);
});

async function bootstrap() {
  const savedName = localStorage.getItem('boardGameName');
  const savedAvatar = localStorage.getItem('boardGameAvatar') || 'cat';
  buildAvatarPicker(savedAvatar);
  updateProfile(savedName || '设置昵称', savedAvatar);

  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('/service-worker.js', { updateViaCache: 'none' })
      .then(registration => registration.update())
      .catch(() => {});
  }

  if (!savedName) {
    openIdentityDialog();
    return;
  }

  try {
    await saveIdentity(savedName, savedAvatar);
  } catch (error) {
    toast(error.message, true);
  }

  const parameters = new URLSearchParams(location.search);
  const invitedCode = parameters.get('join');
  if (invitedCode) {
    roomCodeInput.value = invitedCode.replace(/[^a-z0-9]/gi, '').toUpperCase().slice(0, 6);
    await resolveAndJoin(roomCodeInput.value);
    return;
  }
  if (parameters.get('profile') === '1') {
    history.replaceState(null, '', '/');
    openIdentityDialog(true);
  }
}

bootstrap();
