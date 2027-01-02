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
import termios
import time

SGR = re.compile(r"\x1b\[[0-9;]*m")
HAPPY = "(o)-(o)"
SAD = "(-)-(-)"


def terminal(frog, folder, *args, status=0, **overrides):
    env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), TERM="xterm-256color", COLUMNS="80", LINES="24")
    for key in ("CI", "GITHUB_ACTIONS", "GITLAB_CI", "TF_BUILD", "BUILDKITE", "NO_COLOR", "COLORFGBG", "FROG_FORMAT"):
        env.pop(key, None)
    env.update(overrides)
    master, slave = pty.openpty()
    try:
        # Capture the CLI's own line breaks without the PTY inserting carriage returns in long recordings.
        attrs = termios.tcgetattr(slave)
        attrs[1] &= ~termios.ONLCR
        termios.tcsetattr(slave, termios.TCSANOW, attrs)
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
    for args in [(), ("help",)]:
        assert run(*args).splitlines()[:3] == banner
    for args in [(), ("--help",)]:
        plain = run(*args, "--plain")
        assert HAPPY not in plain and "( o )-( o )" not in plain and "\x1b" not in plain
    frames = run("showcase", "--showcase-frames")
    light = run("showcase", "--showcase-frames", COLORFGBG="0;15")
    text = SGR.sub("", frames)
    assert text == SGR.sub("", light) and light != frames
    assert text.startswith("\n".join(SGR.sub("", line) for line in banner))
    assert text.count(HAPPY) == 2 and text.count(SAD) == 1
    assert "\x1b" not in text and text.count("100%") == 2
    assert text.count("■") == 6 and text.count("✔") == 6
    assert "== frames stacked ==" in text and "== frames line ==" in text
    assert "▂▁▂▂▄▂▂▁▂~" in text and "\x1b[38;5;76;48;5;137m▀" in frames
    assert "\x1b[3A" not in run("showcase", COLUMNS="28")
    stills = ("showcase", "--showcase-frames")
    line = run(*stills, "--horizontal")
    assert "\x1b[1;4;38;5;76m■" in line and "== frames stacked ==" not in line
    compact = SGR.sub("", run(*stills, "--vertical", COLUMNS="40", LINES="10"))
    assert "■" not in compact and "100%" in compact
    assert all(len(row) < 40 for row in compact.split("== frames stacked ==")[1].splitlines())
    for columns in (47, 54, 80, 120):
        steps = SGR.sub("", run(*stills, "--horizontal", COLUMNS=str(columns)))
        rows = [s for s in steps.splitlines() if "■" in s]
        assert len(rows) == 6 and rows[0].endswith("  4%") and rows[-1].endswith("100%")
        assert rows[0].index("■") < rows[3].index("■") < rows[-1].index("■")
        assert all(len(s) == min(73, columns - 2) for s in rows)
    narrow = SGR.sub("", run(*stills, "--horizontal", COLUMNS="36"))
    assert "■" not in narrow and "100%" in narrow
    assert "choose either" in run("showcase", "--horizontal", "--vertical", status=64)
    assert "unknown option" in run("check", "--horizontal", status=64)
    assert run("showcase", "--horizontal", "--plain") == run("showcase", "--plain")
    # The recording and live preview use the same frames, including a wait at 50%.
    for flag, name, count in (("--horizontal", "line", 131), ("--vertical", "stacked", 134)):
        recording = run("showcase", flag, "--showcase-animation")
        sequence = recording.split("== animation " + name + " ==\n")[1].split("-- frame --\n")
        assert len(sequence) == count + 1 and sequence[-1] == "== end ==\n"
        assert "100%" in sequence[-2] and " 49%" in sequence[59]
        assert " 50%" in sequence[65] and sequence[65] != sequence[70]
        if name == "line":
            # A trough between crests must stay blue, even in the last few columns.
            light_recording = run("showcase", flag, "--showcase-animation", COLORFGBG="0;15")
            assert SGR.sub("", light_recording) == SGR.sub("", recording)
            for output in (recording, light_recording):
                assert not re.search(r"\x1b\[38;5;(236|250)m", output)
            for frame in sequence[:-1]:
                row = SGR.sub("", frame).rstrip("\n")
                assert len(row) == 73 and "\n" not in row
                bar = row[:-5][-36:]  # The water immediately before the space and four-column percentage.
                assert re.fullmatch(r"[▁▂▃]* ■ [▁▂▃]*", bar)
            assert "▃" in recording and all("▃" not in frame for frame in sequence[75:85])
            assert "\x1b[38;5;24m▁" in sequence[59]  # The water ahead stays dark blue.
            assert "▂" in recording and SGR.sub("", sequence[-2]).endswith(" ■  100%\n")
        else:
            assert [len(sequence[i].splitlines()) for i in (0, 59, 130)] == [3, 4, 5]
            assert "  ✔ Resolving dependencies  2.5 s" in SGR.sub("", sequence[59])
            assert "  ✔ Downloading  4.2 s" in SGR.sub("", sequence[130])
    glide = run("showcase", LINES="10")
    assert glide.count("■") == 131 and "\x1b[3A" not in glide and "\x1b[1A" not in glide
    assert "100%" in glide and "the frog made it across" in glide
    animation = run("showcase", "--vertical", LINES="10")
    assert all(f"\x1b[{n}A" in animation for n in (2, 3, 4)) and "the frog made it across" in animation
    assert all(step in animation for step in ("Resolving dependencies", "Downloading", "Installing", "100%"))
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
    assert "Writing frog.lock" in installed and "✔" in installed and "\x1b[1A" in installed
    assert HAPPY in SGR.sub("", installed) and (folder / "frog.lock").is_file()
    (folder / "frog.lock").unlink()
    single = run("i", "--horizontal", PATH=str(tools) + os.pathsep + os.environ["PATH"])
    assert "Writing frog.lock" in single and "■" in single and "%" not in single
    assert "\x1b[3A" not in single and HAPPY in SGR.sub("", single) and (folder / "frog.lock").is_file()
    assert run("i", "--plain") == "Already up to date\n  No dependencies\n"


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as work:
        check(str(Path(sys.argv[1]).resolve()), Path(work))
    print("PASS  help, both showcase layouts, narrow terminals, plain output and install results")
