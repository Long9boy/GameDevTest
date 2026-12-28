'use strict';

const crypto = require('crypto');
const fs = require('fs');
const http = require('http');
const path = require('path');
const { attachWebSocketUpgrade } = require('./ws_minimal');
const { generatePatchManifest } = require('./generate_patch_manifest');

const PORT = parseInt(process.env.PORT || '8080', 10);
const HOST = process.env.HOST || '0.0.0.0';
const PATCH_ADMIN_TOKEN = process.env.PATCH_ADMIN_TOKEN || 'gamedev-patch-admin';
const DATA_DIR = path.join(__dirname, 'data');
const ACCOUNTS_FILE = path.join(DATA_DIR, 'accounts.json');
const PATCHES_DIR = path.join(__dirname, 'patches');
const PATCH_CURRENT_DIR = path.join(PATCHES_DIR, 'current');
const PATCH_MANIFEST_FILE = path.join(PATCHES_DIR, 'patch_manifest.json');
const PUBLIC_DIR = path.join(__dirname, 'public');
const DOWNLOADS_DIR = path.join(__dirname, 'downloads');

const ROOM_STALE_MS = 10 * 60 * 1000; // 10 minutes
const MAX_JSON_BODY = 1024 * 1024;    // 1 MB

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.webp': 'image/webp',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon',
  '.zip': 'application/zip',
  '.exe': 'application/vnd.microsoft.portable-executable'
};

// Packet types matching Unity Client (Game.Networking.P2PPacketType / ServerPacketType)
const PKT_PING = 4;
const PKT_PONG = 5;
const PKT_READY_STATE = 6;
const PKT_MATCH_START_SPAWNS = 7;
const PKT_ROOM_STATE_PUSH = 8;
const PKT_ENTITY_STATE = 10;
const PKT_COMBAT_EVENT = 11;
const PKT_DAMAGE_EVENT = 12;
const PKT_RESPAWN_EVENT = 13;
const PKT_BANNER_AND_SCORE = 14;

fs.mkdirSync(DATA_DIR, { recursive: true });
fs.mkdirSync(PATCH_CURRENT_DIR, { recursive: true });
fs.mkdirSync(PUBLIC_DIR, { recursive: true });
fs.mkdirSync(DOWNLOADS_DIR, { recursive: true });

// ═════════════════════════ Accounts Store (Persistent JSON) ═════════════════════════

let accounts = Object.create(null);
function loadAccounts() {
  if (!fs.existsSync(ACCOUNTS_FILE)) return;
  try {
    const parsed = JSON.parse(fs.readFileSync(ACCOUNTS_FILE, 'utf8'));
    if (parsed && typeof parsed === 'object') {
      accounts = Object.assign(Object.create(null), parsed);
    }
  } catch (err) {
    console.error('[Server] Failed to read accounts.json:', err.message);
  }
}

function saveAccounts() {
  const tmp = ACCOUNTS_FILE + '.tmp';
  fs.writeFileSync(tmp, JSON.stringify(accounts, null, 2), 'utf8');
  fs.renameSync(tmp, ACCOUNTS_FILE);
}

function sanitizeKey(raw) {
  if (!raw || typeof raw !== 'string') return '';
  return raw.trim().toLowerCase().replace(/[^a-z0-9_-]/g, '');
}

function computePasswordHash(salt, password) {
  return crypto
    .createHash('sha256')
    .update(`${salt || ''}:${password || ''}:GameDevServerAuth`)
    .digest('hex');
}

function constantTimeEquals(a, b) {
  if (typeof a !== 'string' || typeof b !== 'string' || a.length !== b.length) return false;
  return crypto.timingSafeEqual(Buffer.from(a, 'utf8'), Buffer.from(b, 'utf8'));
}

// ═════════════════════════ Patch Manifest Cache ═════════════════════════

let cachedPatchManifest = {
  schemaVersion: 1,
  gameVersion: '1.0.0',
  generatedAtUtc: new Date().toISOString(),
  releaseNotes: 'Chua co goi cap nhat nao trong patches/current.',
  totalBytes: 0,
  files: []
};

async function reloadPatchManifest(options = {}) {
  try {
    cachedPatchManifest = await generatePatchManifest(PATCHES_DIR, options);
    console.log(
      `[Patch] Loaded manifest v${cachedPatchManifest.gameVersion} ` +
      `(${cachedPatchManifest.files.length} files, ${(cachedPatchManifest.totalBytes / (1024 * 1024)).toFixed(2)} MB)`
    );
  } catch (err) {
    console.error('[Patch] Reload failed:', err.message);
    if (fs.existsSync(PATCH_MANIFEST_FILE)) {
      try {
        cachedPatchManifest = JSON.parse(fs.readFileSync(PATCH_MANIFEST_FILE, 'utf8'));
      } catch (_) {}
    }
  }
  return cachedPatchManifest;
}

// ═════════════════════════ Rooms & Dedicated Match State ═════════════════════════

const rooms = new Map(); // roomId -> Room

function createEmptySlot(teamId) {
  return {
    isOccupied: false,
    isBot: false,
    uid: '',
    playerName: '',
    teamId,
    selectedHero: '',
    isLocked: false
  };
}

function createRoom(roomId, hostUid, hostName) {
  const now = Date.now();
  const blueSlots = Array.from({ length: 5 }, () => createEmptySlot(1));
  const redSlots = Array.from({ length: 5 }, () => createEmptySlot(2));
  blueSlots[0] = {
    isOccupied: true,
    isBot: false,
    uid: hostUid,
    playerName: hostName,
    teamId: 1,
    selectedHero: '',
    isLocked: false
  };

  const room = {
    state: {
      roomId,
      hostUid,
      hostName,
      status: 'waiting', // waiting | hero_select | loading | in_match | closed
      createdAt: now,
      updatedAt: now,
      loadingStartUtcMs: 0,
      matchStarted: false,
      matchSeed: Math.floor(1000 + Math.random() * 2000000000),
      blueSlots,
      redSlots
    },
    readyPeers: new Set(),            // uids finished loading World
    clients: new Map(),               // uid -> { ws, uid, slotIndex, joinedAt }
    lastMatchStartSpawnsFrame: null,  // Buffer (type + payload)
    lastEntityFramesBySlot: new Map(),// slotIdx -> Buffer
    lastBannerFrame: null             // Buffer
  };

  rooms.set(roomId, room);
  return room;
}

function getSlot(state, slotIndex) {
  if (slotIndex < 0 || slotIndex >= 10) return null;
  return slotIndex < 5 ? state.blueSlots[slotIndex] : state.redSlots[slotIndex - 5];
}

function setSlot(state, slotIndex, slotObj) {
  if (slotIndex < 0 || slotIndex >= 10) return;
  if (slotIndex < 5) state.blueSlots[slotIndex] = slotObj;
  else state.redSlots[slotIndex - 5] = slotObj;
}

function findSlotIndexByUid(state, uid) {
  if (!uid) return -1;
  for (let i = 0; i < 5; i++) {
    const s = state.blueSlots[i];
    if (s.isOccupied && !s.isBot && s.uid === uid) return i;
  }
  for (let i = 0; i < 5; i++) {
    const s = state.redSlots[i];
    if (s.isOccupied && !s.isBot && s.uid === uid) return 5 + i;
  }
  return -1;
}

function findBestFreeSlot(state) {
  let blueCount = 0;
  let redCount = 0;
  for (let i = 0; i < 5; i++) {
    if (state.blueSlots[i].isOccupied) blueCount++;
    if (state.redSlots[i].isOccupied) redCount++;
  }
  const preferRed = redCount < blueCount;
  if (preferRed) {
    for (let i = 0; i < 5; i++) if (!state.redSlots[i].isOccupied) return 5 + i;
    for (let i = 0; i < 5; i++) if (!state.blueSlots[i].isOccupied) return i;
  } else {
    for (let i = 0; i < 5; i++) if (!state.blueSlots[i].isOccupied) return i;
    for (let i = 0; i < 5; i++) if (!state.redSlots[i].isOccupied) return 5 + i;
  }
  return -1;
}

function countHumans(state) {
  let n = 0;
  for (let i = 0; i < 10; i++) {
    const s = getSlot(state, i);
    if (s && s.isOccupied && !s.isBot) n++;
  }
  return n;
}

function serializeRoomSnapshot(room) {
  const readyObj = {};
  for (const uid of room.readyPeers) readyObj[uid] = true;

  const peersObj = {};
  for (let i = 0; i < 10; i++) {
    const s = getSlot(room.state, i);
    if (!s || !s.isOccupied || s.isBot || !s.uid) continue;
    peersObj[s.uid] = {
      uid: s.uid,
      playerName: s.playerName,
      slotIndex: i,
      isConnected: room.clients.has(s.uid),
      isLoaded: room.readyPeers.has(s.uid),
      updatedAt: room.state.updatedAt
    };
  }

  return {
    state: room.state,
    peers: peersObj,
    readyPeers: readyObj,
    connectedCount: room.clients.size
  };
}

function broadcastRoomStatePush(room) {
  if (!room || room.clients.size === 0) return;
  const json = JSON.stringify(serializeRoomSnapshot(room));
  const payload = Buffer.from(json, 'utf8');
  const frame = Buffer.allocUnsafe(1 + payload.length);
  frame[0] = PKT_ROOM_STATE_PUSH;
  payload.copy(frame, 1);

  for (const client of room.clients.values()) {
    client.ws.sendBinary(frame);
  }
}

function broadcastFrame(room, frame, excludeUid = null) {
  if (!room || room.clients.size === 0) return;
  for (const [uid, client] of room.clients.entries()) {
    if (excludeUid && uid === excludeUid) continue;
    client.ws.sendBinary(frame);
  }
}

function checkAllHumansLoaded(room) {
  if (!room || room.state.status !== 'loading') return false;
  let totalHumans = 0;
  let loadedHumans = 0;
  for (let i = 0; i < 10; i++) {
    const s = getSlot(room.state, i);
    if (!s || !s.isOccupied || s.isBot || !s.uid) continue;
    totalHumans++;
    if (room.readyPeers.has(s.uid)) loadedHumans++;
  }
  return totalHumans > 0 && loadedHumans >= totalHumans;
}

function generateUniqueRoomId() {
  for (let attempt = 0; attempt < 20; attempt++) {
    const id = String(Math.floor(100000 + Math.random() * 900000));
    if (!rooms.has(id)) return id;
  }
  return String(Date.now()).slice(-6);
}

// ═════════════════════════ HTTP Helpers ═════════════════════════

function sendJson(res, statusCode, obj) {
  const body = JSON.stringify(obj);
  res.writeHead(statusCode, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
    'Access-Control-Allow-Origin': '*',
    'Content-Length': Buffer.byteLength(body)
  });
  res.end(body);
}

function readJsonBody(req) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', (chunk) => {
      size += chunk.length;
      if (size > MAX_JSON_BODY) {
        reject(new Error('Body too large'));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on('end', () => {
      const raw = Buffer.concat(chunks).toString('utf8').trim();
      if (!raw) return resolve({});
      try {
        resolve(JSON.parse(raw));
      } catch (err) {
        reject(new Error('Invalid JSON body'));
      }
    });
    req.on('error', reject);
  });
}

function serveStreamedFile(req, res, fullPath, options = {}) {
  if (!fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) {
    return sendJson(res, 404, { ok: false, error: 'File not found' });
  }

  const stat = fs.statSync(fullPath);
  const total = stat.size;
  const contentType = options.contentType || 'application/octet-stream';
  const cacheControl = options.cacheControl || 'no-cache';
  const extraHeaders = {};
  if (options.downloadName) {
    extraHeaders['Content-Disposition'] = `attachment; filename="${options.downloadName}"`;
  }

  const rangeHeader = req.headers.range;
  if (rangeHeader) {
    const match = /^bytes=(\d*)-(\d*)$/.exec(rangeHeader.trim());
    if (match) {
      const start = match[1] ? parseInt(match[1], 10) : 0;
      const end = match[2] ? Math.min(parseInt(match[2], 10), total - 1) : total - 1;
      if (start >= 0 && start <= end && end < total) {
        res.writeHead(206, Object.assign({
          'Content-Type': contentType,
          'Content-Range': `bytes ${start}-${end}/${total}`,
          'Accept-Ranges': 'bytes',
          'Content-Length': end - start + 1,
          'Cache-Control': cacheControl
        }, extraHeaders));
        fs.createReadStream(fullPath, { start, end, highWaterMark: 256 * 1024 }).pipe(res);
        return;
      }
    }
  }

  res.writeHead(200, Object.assign({
    'Content-Type': contentType,
    'Accept-Ranges': 'bytes',
    'Content-Length': total,
    'Cache-Control': cacheControl
  }, extraHeaders));
  if (req.method === 'HEAD') {
    res.end();
    return;
  }
  fs.createReadStream(fullPath, { highWaterMark: 256 * 1024 }).pipe(res);
}

function resolveSafeSubPath(baseDir, encodedRel) {
  const relSegments = encodedRel.split('/').map((seg) => {
    try { return decodeURIComponent(seg); } catch (_) { return seg; }
  });
  const safeRel = path.normalize(relSegments.join(path.sep));
  if (!safeRel || safeRel.startsWith('..') || path.isAbsolute(safeRel)) return null;
  const baseResolved = path.resolve(baseDir);
  const fullPath = path.resolve(baseResolved, safeRel);
  if (!fullPath.startsWith(baseResolved)) return null;
  return fullPath;
}

function servePatchFile(req, res, urlPath) {
  const fullPath = resolveSafeSubPath(PATCH_CURRENT_DIR, urlPath.slice('/patches/current/'.length));
  if (!fullPath) return sendJson(res, 403, { ok: false, error: 'Forbidden path' });
  return serveStreamedFile(req, res, fullPath, { contentType: 'application/octet-stream', cacheControl: 'no-cache' });
}

function servePublicAsset(req, res, urlPath) {
  const fullPath = resolveSafeSubPath(PUBLIC_DIR, urlPath.replace(/^\/+/, ''));
  if (!fullPath) return sendJson(res, 403, { ok: false, error: 'Forbidden path' });
  const ext = path.extname(fullPath).toLowerCase();
  const contentType = MIME_TYPES[ext] || 'application/octet-stream';
  return serveStreamedFile(req, res, fullPath, { contentType, cacheControl: 'public, max-age=86400' });
}

function serveDownloadPackage(req, res, urlPath) {
  const fileName = urlPath.slice('/downloads/'.length);
  const fullPath = resolveSafeSubPath(DOWNLOADS_DIR, fileName);
  if (!fullPath) return sendJson(res, 403, { ok: false, error: 'Forbidden path' });
  const ext = path.extname(fullPath).toLowerCase();
  const contentType = MIME_TYPES[ext] || 'application/octet-stream';
  return serveStreamedFile(req, res, fullPath, {
    contentType,
    cacheControl: 'no-cache',
    downloadName: path.basename(fullPath)
  });
}

function inspectDownloadFile(fileName) {
  const fullPath = path.join(DOWNLOADS_DIR, fileName);
  if (!fs.existsSync(fullPath)) {
    return { available: false, fileName, size: 0, updatedAtUtc: '', url: `/downloads/${encodeURIComponent(fileName)}` };
  }
  const stat = fs.statSync(fullPath);
  return {
    available: stat.isFile() && stat.size > 0,
    fileName,
    size: stat.size,
    updatedAtUtc: stat.mtime.toISOString(),
    url: `/downloads/${encodeURIComponent(fileName)}`
  };
}

// ═════════════════════════ HTTP Server Router ═════════════════════════

const httpServer = http.createServer(async (req, res) => {
  if (req.method === 'OPTIONS') {
    res.writeHead(204, {
      'Access-Control-Allow-Origin': '*',
      'Access-Control-Allow-Methods': 'GET,POST,PUT,PATCH,DELETE,OPTIONS',
      'Access-Control-Allow-Headers': 'Content-Type,Authorization,X-Admin-Token'
    });
    res.end();
    return;
  }

  const urlObj = new URL(req.url || '/', `http://${req.headers.host || 'localhost'}`);
  const pathname = urlObj.pathname;

  try {
    // ── Game Download Portal (HTML) & Static Assets ──
    if (req.method === 'GET' && (pathname === '/' || pathname === '/index.html')) {
      const indexFile = path.join(PUBLIC_DIR, 'index.html');
      if (fs.existsSync(indexFile)) {
        const html = fs.readFileSync(indexFile);
        res.writeHead(200, {
          'Content-Type': 'text/html; charset=utf-8',
          'Cache-Control': 'no-cache',
          'Content-Length': html.length
        });
        res.end(html);
        return;
      }
      let totalWs = 0;
      for (const r of rooms.values()) totalWs += r.clients.size;
      const fallbackHtml = `<!doctype html><html><head><meta charset="utf-8"><title>GameDev Dedicated Server</title></head><body><h1>ONLINE v${cachedPatchManifest.gameVersion}</h1><p>Rooms: ${rooms.size} | Players: ${totalWs}</p></body></html>`;
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
      res.end(fallbackHtml);
      return;
    }

    if ((req.method === 'GET' || req.method === 'HEAD') && pathname.startsWith('/assets/')) {
      return servePublicAsset(req, res, pathname);
    }

    if (req.method === 'GET' && pathname === '/api/downloads') {
      return sendJson(res, 200, {
        ok: true,
        gameVersion: cachedPatchManifest.gameVersion,
        installer: inspectDownloadFile('WutheringImpact-Setup.exe'),
        launcher: inspectDownloadFile('WutheringImpact-Launcher-Win64.zip'),
        full: inspectDownloadFile('WutheringImpact-Full-Win64.zip')
      });
    }

    if ((req.method === 'GET' || req.method === 'HEAD') && pathname.startsWith('/downloads/')) {
      return serveDownloadPackage(req, res, pathname);
    }

    if (req.method === 'GET' && pathname === '/health') {
      let totalWs = 0;
      for (const r of rooms.values()) totalWs += r.clients.size;
      return sendJson(res, 200, {
        ok: true,
        mode: 'server-client',
        serverTimeMs: Date.now(),
        gameVersion: cachedPatchManifest.gameVersion,
        patchFileCount: cachedPatchManifest.files.length,
        activeRooms: rooms.size,
        connectedClients: totalWs
      });
    }

    // ── Patch / Auto-Update Endpoints ──
    if (req.method === 'GET' && pathname === '/api/patch/manifest') {
      return sendJson(res, 200, cachedPatchManifest);
    }

    if (req.method === 'POST' && pathname === '/api/patch/reload') {
      const token = req.headers['x-admin-token'] || urlObj.searchParams.get('token') || '';
      if (token !== PATCH_ADMIN_TOKEN) {
        return sendJson(res, 401, { ok: false, error: 'Unauthorized patch admin token.' });
      }
      const body = await readJsonBody(req);
      const manifest = await reloadPatchManifest({
        gameVersion: body.gameVersion || '',
        releaseNotes: body.releaseNotes || ''
      });
      return sendJson(res, 200, { ok: true, manifest });
    }

    if ((req.method === 'GET' || req.method === 'HEAD') && pathname.startsWith('/patches/current/')) {
      return servePatchFile(req, res, pathname);
    }

    // ── Auth Endpoints ──
    if (req.method === 'POST' && pathname === '/api/auth/register') {
      const body = await readJsonBody(req);
      const username = String(body.username || '').trim();
      const key = sanitizeKey(username);
      const displayName = String(body.displayName || username).trim();
      const password = String(body.password || '');

      if (username.length < 3 || username.length > 20 || key !== username.toLowerCase()) {
        return sendJson(res, 400, { ok: false, error: 'Ten dang nhap phai tu 3-20 ky tu (chu, so, _ hoac -).' });
      }
      if (password.length < 6) {
        return sendJson(res, 400, { ok: false, error: 'Mat khau phai co it nhat 6 ky tu.' });
      }
      if (accounts[key]) {
        return sendJson(res, 409, { ok: false, error: `Ten dang nhap '${username}' da ton tai!` });
      }

      const now = Date.now();
      const salt = crypto.randomBytes(16).toString('hex');
      const passwordHash = computePasswordHash(salt, password);
      const record = {
        uid: crypto.randomBytes(7).toString('hex'),
        username,
        displayName: displayName.slice(0, 24) || username,
        salt,
        passwordHash,
        createdAt: now,
        lastLoginAt: now
      };
      accounts[key] = record;
      saveAccounts();

      return sendJson(res, 200, {
        ok: true,
        uid: record.uid,
        username: record.username,
        displayName: record.displayName,
        sessionHash: record.passwordHash,
        message: `Dang ky thanh cong! Chao mung ${record.displayName}.`
      });
    }

    if (req.method === 'POST' && pathname === '/api/auth/login') {
      const body = await readJsonBody(req);
      const username = String(body.username || '').trim();
      const key = sanitizeKey(username);
      const password = String(body.password || '');
      const record = accounts[key];
      if (!record) {
        return sendJson(res, 404, { ok: false, error: 'Tai khoan khong ton tai!' });
      }

      const expected = computePasswordHash(record.salt, password);
      if (!constantTimeEquals(expected, record.passwordHash)) {
        return sendJson(res, 401, { ok: false, error: 'Sai mat khau!' });
      }

      record.lastLoginAt = Date.now();
      saveAccounts();

      return sendJson(res, 200, {
        ok: true,
        uid: record.uid,
        username: record.username,
        displayName: record.displayName,
        sessionHash: record.passwordHash,
        message: `Dang nhap thanh cong! Xin chao ${record.displayName}.`
      });
    }

    if (req.method === 'POST' && pathname === '/api/auth/verify') {
      const body = await readJsonBody(req);
      const key = sanitizeKey(String(body.username || ''));
      const sessionHash = String(body.sessionHash || '');
      const record = accounts[key];
      if (!record || !constantTimeEquals(sessionHash, record.passwordHash)) {
        return sendJson(res, 401, { ok: false, invalidated: true, error: 'Phien dang nhap het han hoac sai thong tin.' });
      }
      record.lastLoginAt = Date.now();
      saveAccounts();
      return sendJson(res, 200, {
        ok: true,
        uid: record.uid,
        username: record.username,
        displayName: record.displayName,
        sessionHash: record.passwordHash
      });
    }

    // ── Rooms API ──
    if (req.method === 'GET' && pathname === '/api/rooms') {
      const now = Date.now();
      const active = [];
      for (const room of rooms.values()) {
        if (room.state.status !== 'waiting') continue;
        if (now - room.state.updatedAt > ROOM_STALE_MS) continue;
        active.push(serializeRoomSnapshot(room));
      }
      active.sort((a, b) => b.state.updatedAt - a.state.updatedAt);
      return sendJson(res, 200, { ok: true, rooms: active });
    }

    if (req.method === 'POST' && pathname === '/api/rooms') {
      const body = await readJsonBody(req);
      const hostUid = String(body.uid || '').trim();
      const hostName = String(body.playerName || 'Host').trim();
      if (!hostUid) return sendJson(res, 400, { ok: false, error: 'Thieu uid nguoi tao phong.' });
      const roomId = sanitizeKey(body.roomId || '') || generateUniqueRoomId();
      const room = createRoom(roomId, hostUid, hostName);
      console.log(`[Room] Created #${roomId} by ${hostName} (${hostUid})`);
      return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
    }

    const roomMatch = /^\/api\/rooms\/([a-zA-Z0-9_-]+)(?:\/([a-zA-Z0-9_-]+))?$/.exec(pathname);
    if (roomMatch) {
      const roomId = sanitizeKey(roomMatch[1]);
      const action = roomMatch[2] || '';
      const room = rooms.get(roomId);

      if (req.method === 'DELETE' && !action) {
        if (room) {
          room.state.status = 'closed';
          broadcastRoomStatePush(room);
          rooms.delete(roomId);
          console.log(`[Room] Deleted #${roomId}`);
        }
        return sendJson(res, 200, { ok: true });
      }

      if (!room) {
        return sendJson(res, 404, { ok: false, error: `Phong '${roomId}' khong ton tai hoac da dong.` });
      }

      if (req.method === 'GET' && !action) {
        return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
      }

      const body = await readJsonBody(req);

      if (req.method === 'POST' && action === 'join') {
        if (room.state.status !== 'waiting') {
          return sendJson(res, 409, { ok: false, error: `Phong '${roomId}' da bat dau hoac da dong (${room.state.status}).` });
        }
        const uid = String(body.uid || '').trim();
        const playerName = String(body.playerName || 'Player').trim();
        if (!uid) return sendJson(res, 400, { ok: false, error: 'Thieu uid nguoi choi.' });

        let assignedSlot = findSlotIndexByUid(room.state, uid);
        if (assignedSlot < 0) {
          assignedSlot = findBestFreeSlot(room.state);
          if (assignedSlot < 0) {
            return sendJson(res, 409, { ok: false, error: 'Phong da day (10/10 nguoi choi)!' });
          }
          setSlot(room.state, assignedSlot, {
            isOccupied: true,
            isBot: false,
            uid,
            playerName,
            teamId: assignedSlot < 5 ? 1 : 2,
            selectedHero: '',
            isLocked: false
          });
        }
        room.state.updatedAt = Date.now();
        broadcastRoomStatePush(room);
        console.log(`[Room #${roomId}] ${playerName} (${uid}) joined slot ${assignedSlot}`);
        return sendJson(res, 200, { ok: true, slotIndex: assignedSlot, room: serializeRoomSnapshot(room) });
      }

      if (req.method === 'POST' && action === 'move-slot') {
        const uid = String(body.uid || '').trim();
        const targetSlot = parseInt(body.targetSlot, 10);
        const curSlot = findSlotIndexByUid(room.state, uid);
        const dst = getSlot(room.state, targetSlot);
        if (curSlot < 0 || !dst || dst.isOccupied || curSlot === targetSlot) {
          return sendJson(res, 409, { ok: false, error: 'Khong the chuyen sang o nay.' });
        }
        const src = getSlot(room.state, curSlot);
        setSlot(room.state, targetSlot, {
          isOccupied: true,
          isBot: false,
          uid: src.uid,
          playerName: src.playerName,
          teamId: targetSlot < 5 ? 1 : 2,
          selectedHero: '',
          isLocked: false
        });
        setSlot(room.state, curSlot, createEmptySlot(curSlot < 5 ? 1 : 2));
        const wsClient = room.clients.get(uid);
        if (wsClient) wsClient.slotIndex = targetSlot;
        room.state.updatedAt = Date.now();
        broadcastRoomStatePush(room);
        return sendJson(res, 200, { ok: true, slotIndex: targetSlot, room: serializeRoomSnapshot(room) });
      }

      if (req.method === 'POST' && action === 'slot') {
        const slotIndex = parseInt(body.slotIndex, 10);
        if (slotIndex < 0 || slotIndex >= 10 || !body.slot) {
          return sendJson(res, 400, { ok: false, error: 'Thieu thong tin slot.' });
        }
        const incoming = body.slot;
        setSlot(room.state, slotIndex, {
          isOccupied: !!incoming.isOccupied,
          isBot: !!incoming.isBot,
          uid: String(incoming.uid || ''),
          playerName: String(incoming.playerName || ''),
          teamId: slotIndex < 5 ? 1 : 2,
          selectedHero: String(incoming.selectedHero || ''),
          isLocked: !!incoming.isLocked
        });
        room.state.updatedAt = Date.now();
        broadcastRoomStatePush(room);
        return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
      }

      if (req.method === 'POST' && action === 'state') {
        if (body.state) {
          const next = body.state;
          if (next.status) room.state.status = String(next.status);
          if (typeof next.loadingStartUtcMs === 'number' && next.loadingStartUtcMs > 0) {
            room.state.loadingStartUtcMs = next.loadingStartUtcMs;
          }
          if (typeof next.matchSeed === 'number' && next.matchSeed !== 0) {
            room.state.matchSeed = next.matchSeed;
          }
          if (typeof next.matchStarted === 'boolean') {
            room.state.matchStarted = next.matchStarted;
          }
          if (Array.isArray(next.blueSlots) && next.blueSlots.length === 5) {
            room.state.blueSlots = next.blueSlots.map((s) => ({
              isOccupied: !!s.isOccupied,
              isBot: !!s.isBot,
              uid: String(s.uid || ''),
              playerName: String(s.playerName || ''),
              teamId: 1,
              selectedHero: String(s.selectedHero || ''),
              isLocked: !!s.isLocked
            }));
          }
          if (Array.isArray(next.redSlots) && next.redSlots.length === 5) {
            room.state.redSlots = next.redSlots.map((s) => ({
              isOccupied: !!s.isOccupied,
              isBot: !!s.isBot,
              uid: String(s.uid || ''),
              playerName: String(s.playerName || ''),
              teamId: 2,
              selectedHero: String(s.selectedHero || ''),
              isLocked: !!s.isLocked
            }));
          }
        }
        room.state.updatedAt = Date.now();
        broadcastRoomStatePush(room);
        return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
      }

      if (req.method === 'POST' && action === 'loaded') {
        const uid = String(body.uid || '').trim();
        if (uid) room.readyPeers.add(uid);
        room.state.updatedAt = Date.now();
        if (checkAllHumansLoaded(room)) {
          room.state.status = 'in_match';
          room.state.matchStarted = true;
        }
        broadcastRoomStatePush(room);
        return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
      }

      if (req.method === 'POST' && action === 'match-started') {
        room.state.status = 'in_match';
        room.state.matchStarted = true;
        room.state.updatedAt = Date.now();
        broadcastRoomStatePush(room);
        return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
      }

      if (req.method === 'POST' && action === 'leave') {
        const uid = String(body.uid || '').trim();
        const isHost = uid && uid === room.state.hostUid;
        if (isHost) {
          room.state.status = 'closed';
          broadcastRoomStatePush(room);
          rooms.delete(roomId);
          console.log(`[Room #${roomId}] Closed because host left.`);
          return sendJson(res, 200, { ok: true, closed: true });
        }

        const idx = findSlotIndexByUid(room.state, uid);
        if (idx >= 0) {
          setSlot(room.state, idx, createEmptySlot(idx < 5 ? 1 : 2));
        }
        room.readyPeers.delete(uid);
        room.clients.delete(uid);
        room.state.updatedAt = Date.now();
        broadcastRoomStatePush(room);
        return sendJson(res, 200, { ok: true, room: serializeRoomSnapshot(room) });
      }
    }

    return sendJson(res, 404, { ok: false, error: `Not found: ${req.method} ${pathname}` });
  } catch (err) {
    console.error(`[HTTP] Error on ${req.method} ${pathname}:`, err.message);
    return sendJson(res, 500, { ok: false, error: err.message || 'Internal server error' });
  }
});

// ═════════════════════════ WebSocket Real-Time Server (/ws) ═════════════════════════

attachWebSocketUpgrade(httpServer, '/ws', (ws, req, urlObj) => {
  const roomId = sanitizeKey(urlObj.searchParams.get('roomId') || '');
  const uid = String(urlObj.searchParams.get('uid') || '').trim();
  const slotParam = parseInt(urlObj.searchParams.get('slot') || '-1', 10);

  if (!roomId || !uid) {
    ws.close(1008, 'Missing roomId or uid');
    return;
  }

  const room = rooms.get(roomId);
  if (!room) {
    ws.close(1008, 'Room not found');
    return;
  }

  // Replace previous socket for the same uid if reconnecting
  const existing = room.clients.get(uid);
  if (existing && existing.ws !== ws) {
    try { existing.ws.close(1000, 'Reconnected'); } catch (_) {}
  }

  const resolvedSlot = Number.isInteger(slotParam) && slotParam >= 0
    ? slotParam
    : findSlotIndexByUid(room.state, uid);

  const clientInfo = {
    ws,
    uid,
    slotIndex: resolvedSlot,
    joinedAt: Date.now()
  };
  room.clients.set(uid, clientInfo);
  room.state.updatedAt = Date.now();

  console.log(`[WS #${roomId}] Connected uid=${uid} slot=${resolvedSlot} (clients=${room.clients.size})`);

  // Immediately push current room snapshot & cached match state (if already in match)
  broadcastRoomStatePush(room);
  if (room.lastMatchStartSpawnsFrame) {
    ws.sendBinary(room.lastMatchStartSpawnsFrame);
  }
  for (const frame of room.lastEntityFramesBySlot.values()) {
    ws.sendBinary(frame);
  }
  if (room.lastBannerFrame) {
    ws.sendBinary(room.lastBannerFrame);
  }

  ws.on('message', (data, isBinary) => {
    if (!isBinary || !data || data.length < 1) return;
    const pktType = data[0];
    room.state.updatedAt = Date.now();

    switch (pktType) {
      case PKT_PING: {
        // Echo timestamp payload right back as Pong for exact client-server RTT ms
        const pong = Buffer.allocUnsafe(data.length);
        pong[0] = PKT_PONG;
        if (data.length > 1) data.copy(pong, 1, 1);
        ws.sendBinary(pong);
        break;
      }

      case PKT_READY_STATE: {
        room.readyPeers.add(uid);
        broadcastFrame(room, data, uid);
        if (checkAllHumansLoaded(room)) {
          room.state.status = 'in_match';
          room.state.matchStarted = true;
        }
        broadcastRoomStatePush(room);
        break;
      }

      case PKT_MATCH_START_SPAWNS: {
        room.lastMatchStartSpawnsFrame = Buffer.from(data);
        room.state.status = 'in_match';
        room.state.matchStarted = true;
        broadcastFrame(room, data, uid);
        broadcastRoomStatePush(room);
        break;
      }

      case PKT_ENTITY_STATE: {
        if (data.length >= 2) {
          const slotIdx = data[1];
          room.lastEntityFramesBySlot.set(slotIdx, Buffer.from(data));
        }
        broadcastFrame(room, data, uid);
        break;
      }

      case PKT_BANNER_AND_SCORE: {
        room.lastBannerFrame = Buffer.from(data);
        broadcastFrame(room, data, uid);
        break;
      }

      case PKT_COMBAT_EVENT:
      case PKT_DAMAGE_EVENT:
      case PKT_RESPAWN_EVENT: {
        broadcastFrame(room, data, uid);
        break;
      }

      default:
        break;
    }
  });

  ws.on('close', () => {
    const cur = room.clients.get(uid);
    if (cur && cur.ws === ws) {
      room.clients.delete(uid);
      console.log(`[WS #${roomId}] Disconnected uid=${uid} (clients=${room.clients.size})`);
      if (rooms.has(roomId)) {
        broadcastRoomStatePush(room);
      }
    }
  });
});

// Keepalive ping every 15s (keeps EXP Cloud HTTPS reverse proxy WebSockets alive) & prune stale rooms
setInterval(() => {
  const now = Date.now();
  for (const [roomId, room] of rooms.entries()) {
    for (const [uid, client] of room.clients.entries()) {
      if (!client.ws.isOpen || now - client.ws.lastActivityMs > 45000) {
        client.ws.terminate();
        room.clients.delete(uid);
      } else {
        client.ws.ping();
      }
    }

    if (room.clients.size === 0 && now - room.state.updatedAt > ROOM_STALE_MS) {
      rooms.delete(roomId);
      console.log(`[Room] Pruned stale room #${roomId}`);
    }
  }
}, 15000);

// ═════════════════════════ Boot ═════════════════════════

loadAccounts();
if (fs.existsSync(PATCH_MANIFEST_FILE)) {
  try {
    cachedPatchManifest = JSON.parse(fs.readFileSync(PATCH_MANIFEST_FILE, 'utf8'));
    console.log(
      `[Patch] Fast-loaded cached manifest v${cachedPatchManifest.gameVersion} ` +
      `(${(cachedPatchManifest.files || []).length} files)`
    );
  } catch (err) {
    console.warn('[Patch] Failed to read cached manifest, regenerating in background:', err.message);
    reloadPatchManifest();
  }
} else {
  reloadPatchManifest();
}

httpServer.listen(PORT, HOST, () => {
  console.log(`[GameDevServer] Listening on http://${HOST}:${PORT} (WS: /ws, Patch: /api/patch/manifest)`);
});
