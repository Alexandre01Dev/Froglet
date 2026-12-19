#!/usr/bin/env node
// The `frog` command of the `froglet` npm package. It finds the frog binary of this platform in its optional
// dependency (froglet-<os>-<cpu>), checks the binary's SHA-256 against checksums.json the first time, and runs it with
// standard input, output and error passed through and its exit code returned (frog mcp and frog fix --hook read
// standard input). It points frog at this package's AI folder (ai/) and C runtime (runtime/) unless FROG_AI_HOME or
// FROG_REPO_ROOT is already set. FROGLET_BINARY_PATH runs another frog binary instead, unchecked (development).
'use strict';

const { spawnSync } = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

const packageDir = path.join(__dirname, '..');

function fail(message) {
    process.stderr.write(message + '\n');
    process.exit(1);
}

function readJson(file) {
    return JSON.parse(fs.readFileSync(file, 'utf8'));
}

function platformEntry() {
    const platforms = readJson(path.join(packageDir, 'platforms.json'));
    const entry = platforms.find((p) => p.os === process.platform && p.cpu === process.arch);
    if (!entry) {
        const known = platforms.map((p) => `${p.os}-${p.cpu}`).join(', ');
        fail(`frog: Froglet has no build for ${process.platform}-${process.arch} yet (builds: ${known}).`);
    }
    return entry;
}

function binaryOf(entry) {
    try {
        return require.resolve(`${entry.package}/bin/${entry.exe}`);
    } catch (e) {
        fail(`frog: the package ${entry.package}, which holds frog for ${entry.os}-${entry.cpu}, is not installed. ` +
            'npm installs it as an optional dependency of froglet: install froglet again without --omit=optional ' +
            '(or --no-optional).');
    }
}

// The binary must hash to what the froglet package says. A stamp beside it (hash, size, modification time) spares
// hashing it again on every run; when the folder is not writable, it is hashed every time.
function verify(binary, entry) {
    const sums = readJson(path.join(packageDir, 'checksums.json'));
    const expected = sums[entry.package];
    if (!expected) {
        fail(`frog: checksums.json of froglet holds no checksum for ${entry.package}; nothing was run.`);
    }
    const stat = fs.statSync(binary);
    const stamp = binary + '.verified';
    const wanted = `${expected} ${stat.size} ${stat.mtimeMs}`;
    try {
        if (fs.readFileSync(stamp, 'utf8') === wanted) {
            return;
        }
    } catch (e) {
        // no stamp yet
    }
    const actual = crypto.createHash('sha256').update(fs.readFileSync(binary)).digest('hex');
    if (actual !== expected) {
        fail(`frog: ${binary} does not match its checksum (expected sha256 ${expected}, found ${actual}); ` +
            'nothing was run. Install froglet again.');
    }
    try {
        fs.writeFileSync(stamp, wanted);
    } catch (e) {
        // a read-only install: verified again next time
    }
}

function main() {
    let binary = process.env.FROGLET_BINARY_PATH;
    if (!binary) {
        const entry = platformEntry();
        binary = binaryOf(entry);
        verify(binary, entry);
        if (process.platform !== 'win32') {
            const mode = fs.statSync(binary).mode;
            if ((mode & 0o111) === 0) {
                try {
                    fs.chmodSync(binary, mode | 0o755);
                } catch (e) {
                    // spawnSync says what is wrong below
                }
            }
        }
    }
    const env = Object.assign({}, process.env);
    const ai = path.join(packageDir, 'ai');
    const runtime = path.join(packageDir, 'runtime');
    if (!env.FROG_AI_HOME && fs.existsSync(ai)) {
        env.FROG_AI_HOME = ai;
    }
    if (!env.FROG_REPO_ROOT && fs.existsSync(runtime)) {
        env.FROG_REPO_ROOT = runtime;
    }
    const result = spawnSync(binary, process.argv.slice(2), { stdio: 'inherit', env, windowsHide: true });
    if (result.error) {
        fail(`frog: cannot start ${binary}: ${result.error.message}`);
    }
    if (result.signal) {
        process.kill(process.pid, result.signal);
    }
    process.exit(result.status === null ? 1 : result.status);
}

main();
