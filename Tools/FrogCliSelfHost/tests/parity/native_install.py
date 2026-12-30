"""Native installation, help, shader and registry checks. Run with the path to bin/frog."""
from pathlib import Path
import http.client
import json
import os
import signal
import socket
import subprocess
import sys
import tempfile
import time

if not __debug__:
    raise SystemExit("Run this test without Python optimization.")
binary = Path(sys.argv[1]).resolve(strict=True)
root = binary.parent.parent
assert (root / "ai/text/froglet-rules.md").is_file()
assert (root / "runtime/native/froglet-rt.c").is_file()


def registry(folder, env):
    package = folder / "registry/packages/demo.math"
    package.mkdir(parents=True)
    (package / "index.json").write_text(json.dumps({"name": "demo.math", "versions": []}))
    with socket.socket() as reservation:
        reservation.bind(("127.0.0.1", 0))
        port = reservation.getsockname()[1]
    command = [binary, "registry", "serve", "--root", "registry", "--host", "127.0.0.1", "--port", str(port)]
    server = subprocess.Popen(command, cwd=folder, env=env, stdin=subprocess.DEVNULL,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    try:
        until = time.monotonic() + 8
        while True:
            connection = http.client.HTTPConnection("127.0.0.1", port, timeout=2)
            try:
                connection.request("GET", "/v1/packages/demo.math")
                result = connection.getresponse()
                assert server.poll() is None and result.status == 200
                assert json.loads(result.read())["name"] == "demo.math"
                break
            except ConnectionRefusedError:
                if time.monotonic() > until or server.poll() is not None:
                    raise
                time.sleep(0.06)
            finally:
                connection.close()
        connection = http.client.HTTPConnection("127.0.0.1", port, timeout=2)
        try:
            connection.request("GET", "/v1/packages/demo.missing")
            assert connection.getresponse().status == 404
        finally:
            connection.close()
        assert server.poll() is None
        server.send_signal(signal.SIGINT)
        out, err = server.communicate(timeout=6)
        assert server.returncode in (0, -signal.SIGINT), (server.returncode, out, err)
        print("PASS registry GET 200, missing 404, controlled SIGINT", server.returncode)
    finally:
        if server.poll() is None:
            server.kill()
            server.wait()


with tempfile.TemporaryDirectory(prefix="frog-native-") as work:
    folder = Path(work)
    home = folder / "home"
    home.mkdir()
    env = {k: os.environ[k] for k in ("PATH", "LANG", "SDKROOT", "DEVELOPER_DIR", "TMPDIR") if k in os.environ}
    env.update(HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / "custom profile"),
               FROG_REGISTRY=str(folder / "registry"), FROG_JOBS="2", NO_COLOR="1")
    (folder / "main.flet").write_text('print(6 * 7);\n')
    (folder / "blur.dew").write_text("""export effect Blur(radius: Float = 2.0) {
    pixel {
        var sum = picture(uv)
        for i in 1..5 {
            const step = vec2(Float(i) * radius, 0.0) / size
            sum += picture(uv + step) + picture(uv - step)
        }
        color = sum / 9.0
    }
}
""")

    def check(*args, expected=0, contains="", executable=binary, extra=None):
        result = subprocess.run([executable, *args], cwd=folder, env={**env, **(extra or {})},
                                capture_output=True, stdin=subprocess.DEVNULL, text=True, timeout=65)
        assert result.returncode == expected, (args, result.returncode, result.stdout[:200], result.stderr[:500])
        assert contains in result.stdout + result.stderr, (args, contains, result.stdout[:300], result.stderr[:500])
        print("PASS", *args, "exit", expected, flush=True)
        return result.stdout.strip()

    check("--version", contains="native Froglet")
    check("doctor", "--toolchain", contains="Status: OK")
    check("help", "ai", contains="skills")
    check("brief", contains="Froglet")
    check("example", "print", contains="print-values")
    check("doc", "List", contains="List")
    check("example", "error-throw-catch", contains="Throw an error and catch it")
    check("brief", expected=1, contains="missing", extra={"FROG_AI_HOME": str(folder / "absent")})
    link = folder / "other-name"
    link.symlink_to(binary)
    check("example", "print", contains="print-values", executable=link)
    check("doctor", "--toolchain", contains="Status: OK", executable=link)
    check("new", "demo.units", "--template", "lib")
    original = folder
    try:
        folder = folder / "units"
        check("install")
        check("ai", "list", contains="AI skills")
        check("ai", "export", "--check", contains="up to date")
    finally:
        folder = original
    profile = Path(env["FROG_HOME"]) / "ai/text"
    profile.mkdir(parents=True)
    (profile / "froglet-rules.md").write_text("# Custom profile\n")
    check("brief", contains="Custom profile")
    check("brief", contains="Froglet", extra={"FROG_AI_HOME": str(root / "ai")})
    for topic in ["run", "build", "mcp", "diagnose", "new", "examples", "export"]:
        text = check("help", topic)
        for option in ("--il", "--tracy", "--mod ", "--package ", "--page-reset", "--moss-classes",
                       "--embed-native", "--allow-native "):
            assert option not in text, (topic, option)
        for option in ("--python-package", "--wheel-version"):
            assert (option in text) == (topic == "build"), (topic, option)
        if topic in ("build", "run"):
            assert "--pgo-generate" in text and "--pgo-use" in text
        if topic == "export":
            assert "single|folder|zip|app|dmg|setup" in text and "export.json" in text
        if topic == "diagnose":
            assert "--output" in text and "FROG_DIAGNOSE_TOOL" in text
    check("dew", "--targets", expected=64, contains=".dew")
    targets = check("dew", "blur.dew", "--targets", contains="metal: ok")
    assert all(t + ": ok" in targets for t in ("web", "opengl", "vulkan", "d3d11", "d3d12"))
    for args in [[], ["--vm"], ["--native"], ["--max-instructions", "1000000"]]:
        assert check("run", "main.flet", *args) == "42"
    check("run", "main.flet", "--il", expected=64, contains="unknown option")
    check("run", "--native", "--vm", "main.flet", expected=64)
    check("run", "main.flet", "--max-instructions", "1", expected=2, contains="FLET5001")
    check("examples", "check", "--tiers", "il", expected=64)
    check("diagnose", "main.flet", contains="profile.json")
    profile = json.loads((folder / "build/diagnostics/profile.json").read_text())
    assert profile["exitCode"] == 0 and not profile["profilers"]
    assert profile["functions"][0]["calls"] == 1
    check("diagnose", "--profiler", "missing", expected=1, contains="Unknown profiler")
    check("profiler", "list", contains="builtin")
    check("mcp", "--allow-native", expected=1, contains="--allow-native")
    check("info", "demo.missing", expected=1, contains="demo.missing")
    registry(folder, env)
