'use strict';
// The direct Cloudflare tarball has no registry dependencies. Fetch only this
// CPU's native executable, on first use, then use the local copy offline.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const https = require('node:https');
const { pipeline } = require('node:stream/promises');
const { createGunzip } = require('node:zlib');
const { createHash } = require('node:crypto');

module.exports = async function download(entry, expected) {
    if (!/^[a-f0-9]{64}$/.test(expected)) throw new Error('Missing binary checksum');
    const dir = path.join(os.homedir(), '.frog', 'npm', expected);
    fs.mkdirSync(dir, { recursive: true, mode: 0o700 });
    const target = path.join(dir, entry.exe);
    if (fs.existsSync(target)) return target;
    const tmp = fs.mkdtempSync(path.join(dir, '.fetch-'));
    const output = path.join(tmp, entry.exe);
    try {
        const url = 'https://get.froglet.run/npm-' + expected + '.gz';
        process.stderr.write('Froglet: downloading ' + entry.os + '-' + entry.cpu + ' from get.froglet.run…\n');
        const response = await new Promise((resolve, reject) => {
            const req = https.get(url, { signal: AbortSignal.timeout(180000) }, resolve);
            req.on('error', reject);
        });
        if (response.statusCode !== 200) {
            response.destroy();
            throw new Error('Download failed (HTTP ' + response.statusCode + ')');
        }
        const decompress = createGunzip();
        const hash = createHash('sha256');
        let bytes = 0;
        decompress.on('data', chunk => {
            bytes += chunk.length;
            if (bytes > 150 * 1024 * 1024) decompress.destroy(new Error('File too large'));
            hash.update(chunk);
        });
        await pipeline(response, decompress, fs.createWriteStream(output, { flags: 'wx', mode: 0o755 }));
        if (hash.digest('hex') !== expected) throw new Error('SHA-256 mismatch. No executable installed.');
        try { fs.renameSync(output, target); }
        catch (err) { if (!fs.existsSync(target)) throw err; }
        return target;
    } finally {
        fs.rmSync(tmp, { recursive: true, force: true });
    }
};
