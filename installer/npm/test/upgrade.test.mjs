// Real npm installations in a disposable prefix and project. Only a loopback tarball is served.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const run = promisify(execFile);
const source = fileURLToPath(new URL('../froglet/', import.meta.url));

for (const [from, to] of [['0.0.2', '0.0.2-b'], ['0.0.2-b', '0.0.2-c']])
test('npm upgrades global and local CDN installs from ' + from + ' to ' + to, async t => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'frog npm é '));
    t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
    const prefix = path.join(dir, 'global');
    const project = path.join(dir, 'project');
    const pkg = path.join(dir, 'package');
    for (const folder of [prefix, project, pkg]) fs.mkdirSync(folder);
    const env = { ...process.env, npm_config_prefix: prefix, npm_config_cache: path.join(dir, 'cache'),
        npm_config_update_notifier: 'false', npm_config_fund: 'false', npm_config_audit: 'false',
        npm_config_fetch_retries: '0', npm_config_registry: 'http://127.0.0.1:1/',
        FROGLET_BINARY_PATH: path.join(dir, 'must-not-start') };
    const npm = (cwd, ...args) => process.platform === 'win32'
        ? run(process.execPath, [path.join(path.dirname(process.execPath), 'node_modules/npm/bin/npm-cli.js'), ...args], { cwd, env })
        : run('npm', args, { cwd, env });
    const nativePath = process.env.PATH;
    const server = http.createServer((request, response) => {
        if (request.url !== '/froglet.tgz') { response.writeHead(404).end(); return; }
        response.setHeader('Cache-Control', 'no-store');
        response.end(fs.readFileSync(path.join(dir, 'froglet-' + to + '.tgz')));
    });
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    t.after(() => server.close());
    const address = 'http://127.0.0.1:' + server.address().port + '/froglet.tgz';
    const write = (file, data) => fs.writeFileSync(file, JSON.stringify(data));
    const read = file => JSON.parse(fs.readFileSync(file, 'utf8'));
    fs.cpSync(path.join(source, 'bin'), path.join(pkg, 'bin'), { recursive: true });
    const script = path.join(pkg, 'bin/upgrade.js');
    fs.writeFileSync(script, fs.readFileSync(script, 'utf8').replace('https://get.froglet.run/froglet.tgz', address));
    write(path.join(pkg, 'platforms.json'), [{ os: process.platform, cpu: process.arch, cdn: true }]);
    for (const version of [from, to]) {
        write(path.join(pkg, 'package.json'), { ...read(path.join(source, 'package.json')), version });
        await npm(pkg, 'pack', '--silent', '--ignore-scripts', '--pack-destination', dir);
    }
    const previous = path.join(dir, 'froglet-' + from + '.tgz');
    await npm(dir, 'install', '--global', '--ignore-scripts', previous);
    write(path.join(project, 'package.json'), { name: 'test-project', private: true });
    await npm(project, 'install', '--save-dev', '--ignore-scripts', previous);
    const globalRoot = (await npm(dir, 'root', '--global')).stdout.trim();
    const localRoot = path.join(project, 'node_modules');
    assert.ok(globalRoot.startsWith(prefix));
    for (const modules of [globalRoot, localRoot]) {
        const manifest = path.join(modules, 'froglet/package.json');
        const frog = (...args) => run(process.execPath, [path.join(modules, 'froglet/bin/frog.js'), ...args], { cwd: dir, env });
        assert.match((await frog('help', 'upgrade')).stdout, /npm/);
        await assert.rejects(frog('upgrade', '--back'), /do not apply/);
        await assert.rejects(frog('upgrade', '--clean'), /do not apply/);
        assert.ok((await frog('upgrade', '--check')).stdout.includes(to));
        assert.equal(read(manifest).version, from);
        const result = await frog('upgrade');
        assert.match(result.stdout, modules === globalRoot ? /npm \(global\)/ : /npm \(local\)/);
        assert.equal(read(manifest).version, to);
        assert.match((await frog('upgrade')).stdout, /up to date/);
        if (modules === globalRoot) assert.equal(read(path.join(localRoot, 'froglet/package.json')).version, from);
    }
    assert.equal(read(path.join(project, 'package.json')).devDependencies.froglet, address);
    assert.equal(read(path.join(project, 'package-lock.json')).packages['node_modules/froglet'].version, to);
    assert.equal(process.env.PATH, nativePath);
});
