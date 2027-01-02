#!/usr/bin/env node
// The `frog` command of the `froglet` npm package. It finds the frog binary of this platform in its optional
// dependency or the Cloudflare cache, verifies its SHA-256 against checksums.json, and runs it with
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

function verify(binary, entry) {
    const expected = readJson(path.join(packageDir, 'checksums.json'))[entry.package];
    const actual = crypto.createHash('sha256').update(fs.readFileSync(binary)).digest('hex');
    if (actual !== expected) fail('frog: checksum mismatch for ' + binary + '. Nothing was run.');
}

async function main() {
    const args = process.argv.slice(2);
    const command = args.findIndex(arg => !['--plain', '--no-color', '-q', '--quiet', '-y', '--yes'].includes(arg));
    if (args[command] === 'upgrade' || (args[command] === 'help' && args[command + 1] === 'upgrade')) {
        const flags = args[command] === 'help' ? ['--help'] : args.slice(command + 1);
        return require('./upgrade.js')(packageDir, flags);
    }
    let binary = process.env.FROGLET_BINARY_PATH;
    if (!binary) {
        const entry = platformEntry();
        binary = entry.cdn
            ? await require('./download.js')(entry, readJson(path.join(packageDir, 'checksums.json'))[entry.package])
            : binaryOf(entry);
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
    if (!binary || !fs.existsSync(binary)) fail('frog: missing binary');
    if (!env.FROG_AI_HOME && fs.existsSync(ai)) {
        env.FROG_AI_HOME = ai;
    }
    if (!env.FROG_REPO_ROOT && fs.existsSync(runtime)) {
        env.FROG_REPO_ROOT = runtime;
    }
    if (!env.FROG_BUNDLED_ROOT && fs.existsSync(path.join(packageDir, 'Bundled', 'std.core', 'project.pad'))) {
        env.FROG_BUNDLED_ROOT = packageDir;
    }
    const languages = path.join(packageDir, 'languages');
    if (fs.existsSync(languages)) {
        env.FROGLET_LANGUAGES = [env.FROGLET_LANGUAGES, languages].filter(Boolean).join(path.delimiter);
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

main().catch(error => fail('frog: ' + error.message));
