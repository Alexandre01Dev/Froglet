#!/usr/bin/env node
// npm create lilyframe@latest [folder] [-- --no-install] [--no-agent-files]
//
// Makes a LilyFrame site in Froglet, ready for an AI agent, with nothing else installed (DESIGN-ZERO-CONFIG.md):
//   1. `frog new <folder> --template lilyframe`, with the frog of this package's `froglet` dependency: project.pad
//      (site = "ui"), ui/app.fletx, ui/app.moss, README.md, and the agent files AGENTS.md, CLAUDE.md, .mcp.json and
//      .claude/settings.json (unless --no-agent-files);
//   2. package.json, with froglet at the same version as a devDependency, so `npx frog` works in the project;
//   3. the two commands of the agent files, rewritten for a frog that lives in node_modules: the Claude Code hook runs
//      `npx --no frog fix --hook`, the MCP server `node ${CLAUDE_PROJECT_DIR:-.}/node_modules/froglet/bin/frog.js mcp`;
//   4. `npm install` in the project (--no-install skips it), then a first `frog build`.
'use strict';

const { spawnSync } = require('child_process');
const fs = require('fs');
const path = require('path');

function fail(message) {
    process.stderr.write(`create-lilyframe: ${message}\n`);
    process.exit(1);
}

function parseArgs(argv) {
    const options = { folder: null, install: true, agentFiles: true };
    for (const arg of argv) {
        if (arg === '--no-install') {
            options.install = false;
        } else if (arg === '--no-agent-files') {
            options.agentFiles = false;
        } else if (arg === '--help' || arg === '-h') {
            process.stdout.write('usage: npm create lilyframe@latest [folder] [-- --no-install] [--no-agent-files]\n' +
                'Makes a LilyFrame site in Froglet (default folder: my-site), with AGENTS.md, CLAUDE.md, .mcp.json and\n' +
                '.claude/settings.json for AI agents, installs froglet in it and builds it once.\n');
            process.exit(0);
        } else if (arg.startsWith('-')) {
            fail(`unknown option ${arg} (options: --no-install, --no-agent-files).`);
        } else if (options.folder === null) {
            options.folder = arg;
        } else {
            fail(`one folder only (given: ${options.folder} and ${arg}).`);
        }
    }
    return options;
}

// npm's package name rules: lower case, no spaces, at most 214 characters.
function packageName(folder) {
    const name = path.basename(folder).toLowerCase().replace(/[^a-z0-9._-]+/g, '-').replace(/^[._-]+/, '');
    return name.length > 0 ? name.slice(0, 214) : 'lilyframe-site';
}

function runFrog(frogJs, args, cwd) {
    return spawnSync(process.execPath, [frogJs, ...args], { cwd, stdio: 'inherit' });
}

// npm itself: the one running `npm create` (npm_execpath), else npm on PATH.
function runNpm(args, cwd) {
    const execPath = process.env.npm_execpath;
    if (execPath && execPath.endsWith('.js')) {
        return spawnSync(process.execPath, [execPath, ...args], { cwd, stdio: 'inherit' });
    }
    return spawnSync(process.platform === 'win32' ? 'npm.cmd' : 'npm', args, { cwd, stdio: 'inherit', shell: process.platform === 'win32' });
}

function editJson(file, change) {
    if (!fs.existsSync(file)) {
        return false;
    }
    const value = JSON.parse(fs.readFileSync(file, 'utf8'));
    change(value);
    fs.writeFileSync(file, JSON.stringify(value, null, 2) + '\n');
    return true;
}

// The hook and the MCP server, for a project whose frog is node_modules/froglet. npx finds node_modules/.bin from any
// folder of the project, in sh, Git Bash and PowerShell; node is a real executable on Windows, where npx is a .cmd
// that an MCP server entry cannot start without a shell. .mcp.json expands ${VAR:-default} in args.
function pointAgentFilesAtProjectFrog(dir) {
    editJson(path.join(dir, '.claude', 'settings.json'), (settings) => {
        for (const group of (settings.hooks && settings.hooks.PostToolUse) || []) {
            for (const hook of group.hooks || []) {
                if (hook.command === 'frog fix --hook') {
                    hook.command = 'npx --no frog fix --hook';
                }
            }
        }
    });
    editJson(path.join(dir, '.mcp.json'), (mcp) => {
        if (mcp.mcpServers && mcp.mcpServers.froglet) {
            mcp.mcpServers.froglet = {
                type: 'stdio',
                command: 'node',
                args: ['${CLAUDE_PROJECT_DIR:-.}/node_modules/froglet/bin/frog.js', 'mcp'],
            };
        }
    });
}

function main() {
    const options = parseArgs(process.argv.slice(2));
    const folder = options.folder || 'my-site';
    const target = path.resolve(folder);
    if (fs.existsSync(target) && fs.readdirSync(target).length > 0) {
        fail(`${target} is not empty: give a new folder.`);
    }
    let frogJs;
    let frogletVersion;
    try {
        frogJs = require.resolve('froglet/bin/frog.js');
        frogletVersion = require('froglet/package.json').version;
    } catch (e) {
        fail('the froglet package is missing beside create-lilyframe; run npm create lilyframe@latest again.');
    }

    const frogArgs = ['new', target, '--template', 'lilyframe'];
    if (!options.agentFiles) {
        frogArgs.push('--no-agent-files');
    }
    const made = runFrog(frogJs, frogArgs, path.dirname(target));
    if (made.status !== 0) {
        fail(`frog new failed (exit ${made.status}); nothing more was done.`);
    }

    const pkg = {
        name: packageName(target),
        version: '0.1.0',
        private: true,
        description: 'A LilyFrame site in Froglet',
        scripts: {
            build: 'frog build',
            check: 'frog check',
            fix: 'frog fix ui',
        },
        devDependencies: {
            froglet: frogletVersion,
        },
    };
    fs.writeFileSync(path.join(target, 'package.json'), JSON.stringify(pkg, null, 2) + '\n');
    const gitignore = path.join(target, '.gitignore');
    const ignored = fs.existsSync(gitignore) ? fs.readFileSync(gitignore, 'utf8') : '';
    if (!/^node_modules\/?$/m.test(ignored)) {
        fs.writeFileSync(gitignore, ignored + (ignored === '' || ignored.endsWith('\n') ? '' : '\n') + 'node_modules/\n');
    }
    if (options.agentFiles) {
        pointAgentFilesAtProjectFrog(target);
    }
    process.stdout.write('  wrote package.json (froglet ' + frogletVersion + ' as a devDependency)\n');

    let built = false;
    if (options.install) {
        const installed = runNpm(['install', '--no-audit', '--no-fund'], target);
        if (installed.status !== 0) {
            process.stderr.write('create-lilyframe: npm install failed in the project; run it there again, then npx frog build.\n');
        } else {
            const projectFrog = path.join(target, 'node_modules', 'froglet', 'bin', 'frog.js');
            built = runFrog(fs.existsSync(projectFrog) ? projectFrog : frogJs, ['build'], target).status === 0;
        }
    }

    const rel = path.relative(process.cwd(), target) || '.';
    const lines = [
        '',
        `Your LilyFrame site is in ${rel}${built ? ', built into build/web/app.html' : ''}.`,
        `  cd ${rel}`,
    ];
    if (!options.install) {
        lines.push('  npm install');
    }
    lines.push(
        '  npx frog build      build ui/ into build/web/ (app.html, app.css, app.js); open build/web/app.html',
        '  npx frog check      after each edit of ui/*.fletx or ui/*.moss',
        'An AI agent reads AGENTS.md. Claude Code also runs frog fix --hook after each edit (.claude/settings.json).',
        '');
    process.stdout.write(lines.join('\n'));
}

main();
