#!/usr/bin/env node
// Packs the npm packages of Froglet (DESIGN-ZERO-CONFIG.md) from a checkout and frog binaries, with `npm pack`:
// nothing is published.
//
//   node installer/npm/pack.mjs --frog linux-x64=<frog binary> [--frog win32-x64=<frog.exe> ...] [--version 0.0.2-b] [--out <folder>]
//
// With --cdn, produce the direct-install package and content-addressed gzip files instead.
// It writes into <folder> (default: ./npm-out):
//   froglet-<os>-<cpu>-<version>.tgz   one per --frog: bin/frog (bin/frog.exe), with os and cpu fields
//   froglet-<version>.tgz              bin/frog.js, platforms.json, checksums.json (the SHA-256 of each binary packed),
//                                      ai/ (installer/ai/assemble.sh), runtime/ (installer/runtime/assemble.sh); its
//                                      optionalDependencies are the platform packages packed, at the same version
//   create-lilyframe-<version>.tgz     index.js, depending on froglet at the same version
// The package names are in installer/npm/platforms.json. A release packs all five platforms; a local test packs the
// one it has.
import { execFileSync } from 'node:child_process';
import { gzipSync } from 'node:zlib';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '..', '..');

function fail(message) {
    process.stderr.write(`pack.mjs: ${message}\n`);
    process.exit(2);
}

function parseArgs(argv) {
    const options = { frogs: [], version: undefined, out: path.resolve('npm-out') };
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        const value = () => {
            if (i + 1 >= argv.length) fail(`${arg} needs a value`);
            return argv[++i];
        };
        if (arg === '--cdn') {
            options.cdn = true;
        } else if (arg === '--frog') {
            const given = value();
            const at = given.indexOf('=');
            if (at < 0) fail(`--frog takes <os>-<cpu>=<binary>, not ${given}`);
            options.frogs.push({ key: given.slice(0, at), binary: path.resolve(given.slice(at + 1)) });
        } else if (arg === '--version') {
            options.version = value();
        } else if (arg === '--out') {
            options.out = path.resolve(value());
        } else {
            fail(`unknown argument ${arg}`);
        }
    }
    if (options.frogs.length === 0) fail('give at least one --frog <os>-<cpu>=<binary>');
    if (!options.version) {
        const source = fs.readFileSync(path.join(repo, 'Tools/FrogCliSelfHost/src/Cli/Said.flet'), 'utf8');
        options.version = /fun frogRelease\(\): String \{\s*return "(\d+\.\d+\.\d+(?:-[a-z0-9]+(?:[.-][a-z0-9]+)*)?)"/.exec(source)?.[1];
        if (!options.version) fail('cannot read frogRelease(), pass --version');
    }
    return options;
}

function readJson(file) {
    return JSON.parse(fs.readFileSync(file, 'utf8'));
}

function writeJson(file, value) {
    fs.writeFileSync(file, JSON.stringify(value, null, 2) + '\n');
}

function copyFiles(from, to, names) {
    fs.mkdirSync(to, { recursive: true });
    for (const name of names) {
        fs.cpSync(path.join(from, name), path.join(to, name), { recursive: true });
    }
}

function licenceInto(dir) {
    const mpl = path.join(repo, 'LICENSE-MPL');
    if (fs.existsSync(mpl)) {
        fs.copyFileSync(mpl, path.join(dir, 'LICENSE'));
    }
}

function npmPack(dir, out) {
    const args = ['pack', '--silent', '--pack-destination', out];
    const windows = process.platform === 'win32';
    if (windows) args.unshift(process.env.npm_execpath || path.join(path.dirname(process.execPath), 'node_modules/npm/bin/npm-cli.js'));
    const printed = execFileSync(windows ? process.execPath : 'npm', args, { cwd: dir, encoding: 'utf8' });
    return printed.trim().split('\n').pop();
}

const options = parseArgs(process.argv.slice(2));
const platforms = readJson(path.join(here, 'platforms.json'));
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'froglet-npm-'));
fs.mkdirSync(options.out, { recursive: true });
const packed = [];

// The platform packages.
const checksums = {};
const optional = {};
for (const frog of options.frogs) {
    const entry = platforms.find((p) => `${p.os}-${p.cpu}` === frog.key);
    if (!entry) fail(`unknown platform ${frog.key} (platforms.json: ${platforms.map((p) => `${p.os}-${p.cpu}`).join(', ')})`);
    if (!fs.existsSync(frog.binary)) fail(`no file ${frog.binary}`);
    const dir = path.join(work, entry.package);
    fs.mkdirSync(path.join(dir, 'bin'), { recursive: true });
    const binary = path.join(dir, 'bin', entry.exe);
    fs.copyFileSync(frog.binary, binary);
    fs.chmodSync(binary, 0o755);
    checksums[entry.package] = createHash('sha256').update(fs.readFileSync(binary)).digest('hex');
    if (options.cdn) {
        const compressed = gzipSync(fs.readFileSync(binary), { level: 6 });
        fs.writeFileSync(path.join(options.out, 'npm-' + checksums[entry.package] + '.gz'), compressed);
        continue;
    }
    optional[entry.package] = options.version;
    writeJson(path.join(dir, 'package.json'), {
        name: entry.package,
        version: options.version,
        description: `The frog binary of Froglet for ${entry.os}-${entry.cpu}. Install froglet, which picks it.`,
        license: 'MPL-2.0',
        os: [entry.os],
        cpu: [entry.cpu],
        files: [`bin/${entry.exe}`],
        preferUnplugged: true,
    });
    fs.writeFileSync(path.join(dir, 'README.md'),
        `# ${entry.package}\n\nThe \`frog\` binary of Froglet for ${entry.os}-${entry.cpu}. Do not install it alone: ` +
        'install `froglet`, which installs the package of your platform and checks its SHA-256 before running it.\n');
    licenceInto(dir);
    packed.push(npmPack(dir, options.out));
}

// froglet: the launcher, the AI folder, the C runtime.
const froglet = path.join(work, 'froglet');
copyFiles(path.join(here, 'froglet'), froglet, ['bin', 'README.md', 'package.json']);
if (!options.frogs.length) fail('pass at least one --frog');
writeJson(path.join(froglet, 'platforms.json'), platforms.filter(p => checksums[p.package])
    .map(p => options.cdn ? { ...p, cdn: true } : p));
writeJson(path.join(froglet, 'checksums.json'), checksums);
execFileSync('sh', [path.join(repo, 'installer', 'ai', 'assemble.sh'), repo, path.join(froglet, 'ai')], { stdio: ['ignore', 'ignore', 'inherit'] });
execFileSync('sh', [path.join(repo, 'installer', 'runtime', 'assemble.sh'), repo, path.join(froglet, 'runtime')], { stdio: ['ignore', 'ignore', 'inherit'] });
// Keep the same package catalogue and language definitions as the native installer.
for (const [source, target] of [['Bundled', 'Bundled'], ['Editors/Languages/dialogue', 'languages/dialogue']]) {
    fs.cpSync(path.join(repo, source), path.join(froglet, target), {
        recursive: true,
        filter(file) {
            const name = path.basename(file);
            if (name.startsWith('.') || ['build', 'bin', 'obj'].includes(name)) return false;
            if (fs.lstatSync(file).isSymbolicLink()) fail('unexpected link in ' + file);
            return true;
        }
    });
}
const frogletJson = readJson(path.join(froglet, 'package.json'));
frogletJson.version = options.version;
frogletJson.optionalDependencies = optional;
writeJson(path.join(froglet, 'package.json'), frogletJson);
licenceInto(froglet);
for (const name of ['LICENSE-APACHE', 'LICENSE-MIT', 'LICENSE-MPL']) fs.copyFileSync(path.join(repo, name), path.join(froglet, name));
for (const folder of ['FrogCliSelfHost', 'FletSelfHost', 'FletLlvm', 'FletLlvm/runtime']) {
    fs.copyFileSync(path.join(repo, 'Tools', folder, 'LICENSE'), path.join(froglet, 'LICENSE-' + folder.replace('/', '-')));
}
packed.push(npmPack(froglet, options.out));

// create-lilyframe.
if (!options.cdn) {
    const create = path.join(work, 'create-lilyframe');
    copyFiles(path.join(here, 'create-lilyframe'), create, ['index.js', 'README.md', 'package.json']);
    const createJson = readJson(path.join(create, 'package.json'));
    createJson.version = options.version;
    createJson.dependencies.froglet = options.version;
    writeJson(path.join(create, 'package.json'), createJson);
    licenceInto(create);
    packed.push(npmPack(create, options.out));
}

fs.rmSync(work, { recursive: true, force: true });
for (const file of packed) {
    const size = fs.statSync(path.join(options.out, file)).size;
    process.stdout.write(`${path.join(options.out, file)}  ${size} bytes\n`);
}
process.stdout.write(`checksums: ${JSON.stringify(checksums)}\n`);
