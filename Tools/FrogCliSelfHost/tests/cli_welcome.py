"""Offline checks for the CLI landing page and library-owned switches."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[3]
FROG = Path(sys.argv[1]).resolve()


def run(cwd, *args, status=0, **extra):
    env = dict(os.environ, HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / '.frog'),
               FROG_REPO_ROOT=str(ROOT), NO_COLOR='1')
    env.pop('FROGLET_MOSS_TOKENS', None)
    env.update(extra)
    result = subprocess.run([FROG, *args], cwd=cwd, env=env, encoding='utf-8',
                            capture_output=True, timeout=90)
    text = result.stdout + result.stderr
    assert result.returncode == status, (args, result.returncode, text[:900])
    assert '\x1b' not in text, (args, text)
    return text


with tempfile.TemporaryDirectory(prefix='frog-welcome-') as name:
    root = Path(name)
    home, app = root/'home', root/'app'
    home.mkdir()
    shutil.copytree(ROOT/'Examples/Froglet/moss-tokens', app,
                    ignore=shutil.ignore_patterns('project.pad', 'frog.lock', 'build', '.frog'))
    welcome = run(app)
    assert ' · the Froglet command-line tool' in welcome.splitlines()[0]
    assert '( o )-( o )' not in welcome and '(o)-(o)' not in welcome
    for heading in ['Start', 'Develop', 'Dependencies', 'Command-line tools', 'Registry', 'AI agents', 'Toolchain', 'Options']:
        assert '\n' + heading + '\n' in welcome, heading
    assert 'new <name>' in welcome and 'repositories' in welcome and len(welcome.splitlines()) < 50
    assert '--chunks' not in welcome and '--java-release' not in welcome
    assert 'AI agent:' not in welcome and '--moss-tokens' not in welcome
    assert '( o )-( o )' not in run(app, '--plain')
    assert 'ai skills [folder] [--user]' in run(app, 'help')
    assert 'frog brief' in run(app, 'help', 'ai')
    assert '--chunks' in run(app, 'help', 'build')
    assert '--java-release' in run(app, 'build', '--help')
    version = run(app, '--version', '--plain')
    assert version == run(app, 'version') == run(app, '-v', '--no-color')
    assert len(version.splitlines()) == 4 and ' · Froglet 0.1' in version
    assert "Native runtime: CCMEL (CCMEL's Chocolate Milk Execution Layer)" in version
    assert 'Compiler: Froglet (self-hosted)' in version and 'Platform: ' in version
    assert run(app, '--version').strip() == version.split(' · ')[0] + ' (native Froglet, zero .NET)'
    print('OK banner, categories, plain output, version and installer compatibility')

    for command in ['build', 'embed']:
        assert '--moss-tokens' not in run(app, 'help', command)
        assert '--moss-tokens' not in run(app, command, '--help')
        assert 'unknown option' in run(app, command, '--moss-tokens', 'live', status=64)
    assert 'unknown option' in run(app, 'build', '--moss-tokens=fixed', status=64)
    run(app, 'build', '--target', 'web', 'main.flet', '-o', 'default', FROGLET_MOSS_TOKENS='invalid')
    assert 'background:var(--lf-accent)' not in (app/'default/panel.css').read_text('utf-8')
    print('OK no contribution outside a project, implicit MOSS styles still build')

    provider = root/'provider'
    shutil.copytree(ROOT/'Packages/optional/lilyframe.moss', provider)
    manifest = app/'project.pad'
    manifest.write_text('project demo.welcome {\n    include std\n    dependencies {\n'
                        '        lilyframe.moss { path = "../provider" }\n    }\n}\n', encoding='utf-8')
    assert '--moss-tokens' not in run(app, 'help', 'build')
    run(app, 'install', '--offline')
    for command in ['build', 'embed']:
        assert '--moss-tokens live|fixed' in run(app, command, '--help')
        assert '--moss-tokens live|fixed' in run(app, 'help', command)
    assert '--moss-tokens' not in run(app, 'help', 'run')
    assert 'unknown option' in run(app, 'run', '--moss-tokens', 'live', status=64)
    run(root, 'build', '--target', 'web', '--moss-tokens', 'live', 'app/main.flet', '-o', 'live')
    assert 'background:var(--lf-accent)' in (root/'live/panel.css').read_text('utf-8')
    run(app, 'build', '--target', 'web', '--moss-tokens=fixed', 'main.flet', '-o', 'fixed',
        FROGLET_MOSS_TOKENS='live')
    assert 'background:var(--lf-accent)' not in (app/'fixed/panel.css').read_text('utf-8')
    assert 'live' in run(app, 'build', '--moss-tokens', 'invalid', status=2)
    print('OK declared options, command scope, external entry, live and fixed styles')

    data = provider/'frog.options.json'
    spec = json.loads(data.read_text('utf-8'))
    spec[0]['name'] = 'theme-mode'
    spec[0]['commands'] = ['build']
    data.write_text(json.dumps(spec), encoding='utf-8')
    assert '--theme-mode live|fixed' in run(app, 'help', 'build')
    assert '--theme-mode' not in run(app, 'help', 'embed')
    assert 'unknown option' in run(app, 'build', '--moss-tokens', 'live', status=64)
    run(app, 'build', '--target', 'web', '--theme-mode=live', 'main.flet', '-o', 'renamed')
    assert 'background:var(--lf-accent)' in (app/'renamed/panel.css').read_text('utf-8')
    data.unlink()
    assert '--theme-mode' not in run(app, 'help', 'build')
    assert 'unknown option' in run(app, 'build', '--theme-mode=live', status=64)
    print('OK the dependency owns the spelling and scope, and removing its declaration disables the switch')
