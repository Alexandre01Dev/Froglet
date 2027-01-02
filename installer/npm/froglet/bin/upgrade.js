'use strict';

// The npm launcher owns the update. Never start the binary it is about to replace.
const { spawnSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');

const cdn = 'https://get.froglet.run/froglet.tgz';
const read = file => JSON.parse(fs.readFileSync(file, 'utf8'));

function npm(args, cwd, capture = true) {
    // npm.cmd is a shell script. Run its JS entry point directly on Windows.
    let command = 'npm';
    if (process.platform === 'win32') {
        command = process.execPath;
        const cli = path.join(path.dirname(command), 'node_modules', 'npm', 'bin', 'npm-cli.js');
        const installed = process.env.npm_execpath;
        const useInstalled = installed && path.isAbsolute(installed) && path.basename(installed) === 'npm-cli.js';
        args = [useInstalled ? installed : cli, ...args];
    }
    const result = spawnSync(command, args, { cwd, windowsHide: true, encoding: 'utf8',
        stdio: capture ? ['ignore', 'pipe', 'inherit'] : 'inherit', maxBuffer: 8 * 1024 * 1024 });
    if (result.error) throw result.error;
    if (result.status !== 0) throw new Error('npm ' + (capture ? 'query' : 'install') + ' failed.');
    return capture ? result.stdout.trim() : '';
}

function scopeOf(dir) {
    const modules = path.dirname(dir);
    const project = path.dirname(modules);
    const globalRoot = npm(['root', '--global'], dir);
    if (fs.existsSync(globalRoot) && fs.realpathSync.native(globalRoot) === fs.realpathSync.native(modules)) {
        return { cwd: project, flags: ['--global'], label: 'global' };
    }
    const manifest = path.join(project, 'package.json');
    if (path.basename(modules) === 'node_modules' && fs.existsSync(manifest) && !project.split(path.sep).includes('_npx')) {
        const pkg = read(manifest);
        for (const [field, save] of [['devDependencies', '--save-dev'], ['optionalDependencies', '--save-optional'],
            ['dependencies', '--save-prod']]) {
            if (pkg[field]?.froglet) {
                return { cwd: project, flags: ['--no-global', '--prefix', project, save], label: 'local' };
            }
        }
    }
    throw new Error('Cannot identify the npm installation. Update froglet in the project or npm prefix that installed it.');
}

function compareBase(a, b) {
    const numbers = version => {
        if (!/^\d+\.\d+\.\d+(?:-[a-z0-9]+(?:[.-][a-z0-9]+)*)?$/.test(version)) {
            throw new Error('Invalid Froglet release version.');
        }
        return version.split('-')[0].split('.').map(Number);
    };
    const left = numbers(a), right = numbers(b);
    return left[0] - right[0] || left[1] - right[1] || left[2] - right[2];
}

function upgrade(dir, flags) {
    if (flags.includes('--help') || flags.includes('-h')) {
        console.log('frog upgrade [--check]\nUpdates froglet through npm in its current project or global installation.');
        return;
    }
    if (flags.length > 1 || (flags.length && flags[0] !== '--check')) {
        throw new Error('Use frog upgrade [--check]. Native --back and --clean do not apply to npm installations.');
    }
    const current = read(path.join(dir, 'package.json')).version;
    const platforms = read(path.join(dir, 'platforms.json'));
    const entry = platforms.find(p => p.os === process.platform && p.cpu === process.arch);
    if (!entry) throw new Error('No npm package for this platform.');
    const scope = scopeOf(dir);
    const source = entry.cdn ? cdn : 'froglet@latest';
    const options = ['--prefer-online', '--ignore-scripts', '--no-audit', '--no-fund'];
    // Read the channel's explicit target. A release such as 0.0.2-b can follow 0.0.2
    // even though npm's default semver ranges would exclude it.
    const [target] = JSON.parse(npm(['pack', source, '--dry-run', '--json', ...options], scope.cwd));
    if (target?.name !== 'froglet') throw new Error('Unexpected package from the Froglet channel.');
    const label = 'froglet ' + current + ' (npm, ' + scope.label + ')';
    if (current === target.version) {
        console.log(label + ' is up to date.');
        return;
    }
    if (compareBase(current, target.version) > 0) {
        console.log(label + ' is newer than ' + target.version + '. Nothing changed.');
        return;
    }
    console.log(label + ' -> ' + target.version);
    if (flags.includes('--check')) return;
    npm(['install', ...scope.flags, entry.cdn ? cdn : 'froglet@' + target.version, ...options], scope.cwd, false);
    const after = read(path.join(dir, 'package.json'));
    if (after.name !== 'froglet' || after.version !== target.version) {
        throw new Error('npm did not install the requested Froglet version. Check your npm prefix and run frog upgrade --check.');
    }
    console.log('Updated froglet to ' + after.version + ' via npm (' + scope.label + ').');
}

module.exports = upgrade;
