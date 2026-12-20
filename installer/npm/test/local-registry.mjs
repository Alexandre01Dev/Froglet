#!/usr/bin/env node
// A read-only npm registry on 127.0.0.1 that serves the .tgz files of one folder, for testing the npm packages with no
// network and nothing published (installer/npm/test/first-use.sh). Node's own modules only.
//
//   node installer/npm/test/local-registry.mjs <folder of .tgz> <port>
//
// GET /<name> answers the package's document (every version found, dist-tags.latest the highest by file time);
// GET /<name>/-/<file>.tgz the tarball. Anything else: 404. It prints "registry ready on http://127.0.0.1:<port>/"
// once it listens, and each request on standard error.
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import zlib from 'node:zlib';

const [folder, portText] = process.argv.slice(2);
if (!folder || !portText) {
    process.stderr.write('usage: local-registry.mjs <folder of .tgz> <port>\n');
    process.exit(2);
}
const port = Number(portText);
const base = `http://127.0.0.1:${port}/`;

// package/package.json out of a .tgz: gunzip, then walk the 512-byte tar headers.
function packageJsonOf(tgz) {
    const tar = zlib.gunzipSync(fs.readFileSync(tgz));
    let at = 0;
    while (at + 512 <= tar.length) {
        const name = tar.subarray(at, at + 100).toString('utf8').replace(/\0.*$/s, '');
        if (name.length === 0) {
            break;
        }
        const size = parseInt(tar.subarray(at + 124, at + 136).toString('utf8').replace(/\0.*$/s, '').trim() || '0', 8);
        if (name === 'package/package.json') {
            return JSON.parse(tar.subarray(at + 512, at + 512 + size).toString('utf8'));
        }
        at += 512 + Math.ceil(size / 512) * 512;
    }
    throw new Error(`${tgz}: no package/package.json`);
}

const packages = new Map();
for (const file of fs.readdirSync(folder).filter((f) => f.endsWith('.tgz'))) {
    const full = path.join(folder, file);
    const json = packageJsonOf(full);
    const bytes = fs.readFileSync(full);
    const doc = packages.get(json.name) || { name: json.name, 'dist-tags': {}, versions: {}, time: {}, files: {} };
    doc.versions[json.version] = Object.assign({}, json, {
        _id: `${json.name}@${json.version}`,
        dist: {
            tarball: `${base}${json.name}/-/${file}`,
            shasum: createHash('sha1').update(bytes).digest('hex'),
            integrity: 'sha512-' + createHash('sha512').update(bytes).digest('base64'),
        },
    });
    const mtime = fs.statSync(full).mtime;
    doc.time[json.version] = mtime.toISOString();
    if (!doc['dist-tags'].latest || doc.time[doc['dist-tags'].latest] <= doc.time[json.version]) {
        doc['dist-tags'].latest = json.version;
    }
    doc.files[file] = full;
    packages.set(json.name, doc);
}

const server = http.createServer((req, res) => {
    const url = decodeURIComponent(req.url.split('?')[0]).replace(/^\/+/, '');
    process.stderr.write(`registry: ${req.method} /${url}\n`);
    const tarball = url.match(/^(.+)\/-\/([^/]+\.tgz)$/);
    if (tarball && packages.has(tarball[1]) && packages.get(tarball[1]).files[tarball[2]]) {
        res.writeHead(200, { 'content-type': 'application/octet-stream' });
        fs.createReadStream(packages.get(tarball[1]).files[tarball[2]]).pipe(res);
        return;
    }
    if (packages.has(url)) {
        const { files, ...doc } = packages.get(url);
        res.writeHead(200, { 'content-type': 'application/json' });
        res.end(JSON.stringify(doc));
        return;
    }
    res.writeHead(404, { 'content-type': 'application/json' });
    res.end('{"error":"not found"}');
});
server.listen(port, '127.0.0.1', () => {
    process.stdout.write(`registry ready on ${base} (${[...packages.keys()].join(', ')})\n`);
});
