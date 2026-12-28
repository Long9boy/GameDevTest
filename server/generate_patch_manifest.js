'use strict';

const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

/**
 * Generates LoL-style patch_manifest.json from patches/current/ with SHA-256 & file sizes.
 * Categorizes DATA/FINAL/* files as "wad" (hot-patchable without restarting the game)
 * and any other build files (.exe, .dll, *_Data/*) as "core" (staged + auto-relaunch).
 */
function computeFileSha256(filePath) {
  return new Promise((resolve, reject) => {
    const hash = crypto.createHash('sha256');
    const stream = fs.createReadStream(filePath, { highWaterMark: 256 * 1024 });
    stream.on('data', (chunk) => hash.update(chunk));
    stream.on('end', () => resolve(hash.digest('hex')));
    stream.on('error', reject);
  });
}

function walkFiles(dir, baseDir, results = []) {
  if (!fs.existsSync(dir)) return results;
  const entries = fs.readdirSync(dir, { withFileTypes: true });
  for (const entry of entries) {
    if (entry.name.startsWith('.') || entry.name.endsWith('.tmp') || entry.name === '_PendingUpdate') {
      continue;
    }
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, baseDir, results);
    } else if (entry.isFile()) {
      const rel = path.relative(baseDir, full).replace(/\\/g, '/');
      if (rel === 'server_config.json' || rel === 'local_patch_state.json') continue;
      results.push({ full, rel });
    }
  }
  return results;
}

function classifyCategory(relPath) {
  const lower = relPath.toLowerCase();
  if (lower.startsWith('data/final/') || lower.endsWith('.wad') || lower.endsWith('wad_manifest.json')) {
    return 'wad';
  }
  return 'core';
}

async function generatePatchManifest(patchesRootDir, options = {}) {
  const currentDir = path.join(patchesRootDir, 'current');
  fs.mkdirSync(currentDir, { recursive: true });

  const manifestPath = path.join(patchesRootDir, 'patch_manifest.json');
  let prevManifest = null;
  if (fs.existsSync(manifestPath)) {
    try {
      prevManifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8'));
    } catch (_) {}
  }

  // Try to read gameVersion from DATA/FINAL/wad_manifest.json if not explicitly passed
  let detectedVersion = options.gameVersion || '';
  const wadManifestFile = path.join(currentDir, 'DATA', 'FINAL', 'wad_manifest.json');
  if (!detectedVersion && fs.existsSync(wadManifestFile)) {
    try {
      const wm = JSON.parse(fs.readFileSync(wadManifestFile, 'utf8'));
      if (wm && wm.buildVersion) detectedVersion = String(wm.buildVersion);
    } catch (_) {}
  }
  if (!detectedVersion) {
    detectedVersion = (prevManifest && prevManifest.gameVersion) ? prevManifest.gameVersion : '1.0.0';
  }

  const releaseNotes = options.releaseNotes
    || (prevManifest && prevManifest.releaseNotes)
    || 'Cap nhat moi nhat tu may chu GameDev.';

  const fileList = walkFiles(currentDir, currentDir);
  fileList.sort((a, b) => a.rel.localeCompare(b.rel));

  const files = [];
  let totalBytes = 0;

  for (const item of fileList) {
    const stat = fs.statSync(item.full);
    const sha256 = await computeFileSha256(item.full);
    const category = classifyCategory(item.rel);
    const encodedUrlPath = item.rel.split('/').map(encodeURIComponent).join('/');
    files.push({
      relativePath: item.rel,
      category,
      size: stat.size,
      sha256,
      url: `/patches/current/${encodedUrlPath}`
    });
    totalBytes += stat.size;
  }

  const manifest = {
    schemaVersion: 1,
    gameVersion: detectedVersion,
    generatedAtUtc: new Date().toISOString(),
    releaseNotes,
    totalBytes,
    files
  };

  fs.writeFileSync(manifestPath, JSON.stringify(manifest, null, 2), 'utf8');
  return manifest;
}

if (require.main === module) {
  const args = process.argv.slice(2);
  let version = '';
  let notes = '';
  let rootDir = path.join(__dirname, 'patches');

  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--version' && args[i + 1]) version = args[++i];
    else if (args[i] === '--notes' && args[i + 1]) notes = args[++i];
    else if (args[i] === '--dir' && args[i + 1]) rootDir = path.resolve(args[++i]);
  }

  generatePatchManifest(rootDir, { gameVersion: version, releaseNotes: notes })
    .then((m) => {
      console.log(`[PatchManifest] Generated v${m.gameVersion}: ${m.files.length} files (${(m.totalBytes / (1024 * 1024)).toFixed(2)} MB)`);
    })
    .catch((err) => {
      console.error('[PatchManifest] Error:', err);
      process.exit(1);
    });
}

module.exports = { generatePatchManifest };
