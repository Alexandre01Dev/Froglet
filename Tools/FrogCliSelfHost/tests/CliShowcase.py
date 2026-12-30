#!/usr/bin/env python3
"""Exercise the native CLI in a POSIX terminal. Run with python3 CliShowcase.py /path/to/frog."""
import errno
import os
from pathlib import Path
import pty
import re
import select
import subprocess
import sys
import tempfile
import time

SGR = re.compile(r"\x1b\[[0-9;]*m")
HAPPY = "(o)-(o)"
SAD = "(-)-(-)"


def terminal(frog, folder, *args, status=0, **overrides):
    env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), TERM="xterm-256color", COLUMNS="80")
    for key in ("CI", "GITHUB_ACTIONS", "GITLAB_CI", "TF_BUILD", "BUILDKITE", "NO_COLOR", "COLORFGBG", "FROG_FORMAT"):
        env.pop(key, None)
    env.update(overrides)
    master, slave = pty.openpty()
    try:
        with subprocess.Popen([frog, *args], cwd=folder, env=env, stdin=slave, stdout=slave, stderr=slave) as child:
            os.close(slave)
            slave = -1
            data = bytearray()
            end = time.monotonic() + 15
            try:
                while select.select([master], [], [], max(0, end - time.monotonic()))[0]:
                    try:
                        chunk = os.read(master, 16384)
                    except OSError as error:
                        if error.errno == errno.EIO:
                            break
                        raise
                    if not chunk:
                        break
                    data.extend(chunk)
                assert child.wait(timeout=2) == status, (args, child.returncode, data[-600:])
            finally:
                if child.poll() is None:
                    child.kill()
    finally:
        if slave >= 0:
            os.close(slave)
        os.close(master)
    return data.decode().replace("\r\n", "\n")


def check(frog, folder):
    def run(*args, **options):
        return terminal(frog, folder, *args, **options)

    banner = run("--help").splitlines()[:3]
    assert HAPPY in SGR.sub("", banner[0]) and "'._.'" in SGR.sub("", banner[1])
    assert "^^   ^^" in SGR.sub("", banner[2])
    frames = run("showcase", "--showcase-frames")
    light = run("showcase", "--showcase-frames", COLORFGBG="0;15")
    text = SGR.sub("", frames)
    assert text == SGR.sub("", light) and light != frames
    assert text.startswith("\n".join(SGR.sub("", line) for line in banner))
    assert text.count(HAPPY) == 2 and text.count(SAD) == 1
    assert text.count("ö") == 7 and text.count(" %") == 7 and "100 %" in text
    assert "\x1b" not in text
    compact = SGR.sub("", run("showcase", "--showcase-frames", COLUMNS="40"))
    assert compact.count("ö") == 7 and all(len(line) < 40 for line in compact.splitlines() if "ö" in line)
    assert "\x1b[3A" not in run("showcase", COLUMNS="28")
    animation = run("showcase")
    assert "\x1b[3A" in animation and "the frog made it across" in animation
    assert all(step in animation for step in ("Resolving dependencies", "Downloading", "Installing", "100 %"))
    assert not (folder / "frog.lock").exists()
    for flag in ("--plain", "--no-color", "--json", "--quiet"):
        assert "\x1b" not in run("showcase", flag)
    for env in [dict(NO_COLOR="1"), dict(CI="true"), dict(TERM="dumb"), dict(FROG_FORMAT="agent")]:
        assert "\x1b" not in run("showcase", **env)
    assert "\x1b" not in subprocess.check_output([frog, "showcase"], cwd=folder, text=True)
    (folder / "project.pad").write_text("project acme.app {\n    include std\n}\n")
    failure = SGR.sub("", run("install", "--frozen", status=1))
    assert SAD in failure and "requires one" in failure and not (folder / "frog.lock").exists()
    # Hold the last rename long enough for the progress display, without downloading anything.
    tools = folder / "bin"
    tools.mkdir()
    rename = tools / "mv"
    rename.write_text('#!/bin/sh\nsleep 1\nexec /bin/mv "$@"\n')
    rename.chmod(0o755)
    installed = run("install", PATH=str(tools) + os.pathsep + os.environ["PATH"])
    assert "Writing frog.lock" in installed and "\x1b[3A" in installed
    assert HAPPY in SGR.sub("", installed) and (folder / "frog.lock").is_file()
    assert run("i", "--plain") == "Already up to date\n  No dependencies\n"


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as work:
        check(str(Path(sys.argv[1]).resolve()), Path(work))
    print("PASS  help, showcase, seven frames, plain output and install results")
