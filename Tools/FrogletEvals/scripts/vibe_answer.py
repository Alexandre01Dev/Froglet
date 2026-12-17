#!/usr/bin/env python3
"""Answers the requests of a spool (spool_model.py) with Mistral's `vibe` CLI, on the computer where vibe is logged in.

    py -I vibe_answer.py --host agent@192.168.0.81 --spool evals-out/spool/mistral-5-nano --work <folder>
                         [--vibe <vibe.exe>] [--model mistral-5-nano] [--thinking low] [--parallel 2]
                         [--limit N] [--max-seconds 420] [--ssh <ssh>] [--scp <scp>]

It copies the pending requests from the harness's machine, asks vibe once per request, and copies the replies back.
Call it again until it prints "pending 0". Each call to vibe:

- runs in headless mode with one assistant turn (`--max-turns 1`), in a new empty folder, with a throw-away vibe home
  (`VIBE_HOME` under --work): the user's own vibe settings, plugins, skills and instructions are not read, and
  nothing is written to them. vibe reads its key from the system keyring by itself; this script never sees it;
- gets the request's system text as vibe's system prompt and the single user message as the prompt;
- cannot be made a plain model call: vibe 3.2.1 sends its own tool definitions and core text with every request
  (about 4,900 input tokens measured with every setting off). `harnessTokens` in a reply is that fixed part, measured
  once per run with a one-word question, so that a report can subtract it;
- the approval policy is `ask` and no one answers, the folder is empty and thrown away. A reply in which the model
  called a tool instead of answering is stored with its text (often empty) and `toolCalls` above 0.

The model's text is stored, never run. `--spool` is a path on the harness's machine, relative to its home.
Standard library only. Prints one line per request ("3 of 120 ...") and a summary.
"""
import argparse
import concurrent.futures
import json
import os
import shutil
import subprocess
import sys
import time

PROJECT_CONFIG = """disabled_tools = ["*"]
enable_subagents = false
enable_connectors = false
enable_mcp = false
enable_background_processes = false
include_project_context = false
include_commit_signature = false
enabled_skills = []
"""


def run(args, **kw):
    return subprocess.run(args, stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding="utf-8",
                          errors="replace", **kw)


def remote_names(a, sub):
    r = run([a.ssh, "-n", "-o", "BatchMode=yes", "-o", "ConnectTimeout=60", a.host,
             "mkdir -p %s/requests %s/replies && ls %s/%s" % (a.spool, a.spool, a.spool, sub)])
    if r.returncode != 0:
        sys.exit("vibe_answer.py: cannot list %s on %s: %s" % (sub, a.host, r.stderr.strip()[:300]))
    return sorted(n[:-5] for n in r.stdout.split() if n.endswith(".json"))


def ask_vibe(a, system, prompt, folder):
    """One headless call. Returns (reply text, usage dict, outcome, tool calls, seconds, error)."""
    work = os.path.join(folder, "work")
    out = os.path.join(folder, "out")
    os.makedirs(os.path.join(work, ".vibe"), exist_ok=True)
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(work, ".vibe", "config.toml"), "w", encoding="utf-8", newline="\n") as f:
        f.write(PROJECT_CONFIG)
    with open(os.path.join(folder, "system.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write(system)
    with open(os.path.join(folder, "prompt.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write(prompt)
    env = dict(os.environ)
    env["VIBE_HOME"] = a.vibe_home
    args = [a.vibe, "--prompt-file", os.path.join(folder, "prompt.txt"),
            "--system-prompt-file", os.path.join(folder, "system.txt"),
            "--model", a.model, "--thinking", a.thinking, "--output", "json", "--max-turns", "1",
            "--max-tokens", str(a.max_tokens), "--time-limit", str(a.call_seconds), "--approval-policy", "ask",
            "--trust", "--workdir", work, "--output-dir", out]
    start = time.time()
    try:
        r = run(args, env=env, timeout=a.call_seconds + 60)
    except subprocess.TimeoutExpired:
        return "", {}, "timeout", 0, time.time() - start, "vibe did not end in %d s" % (a.call_seconds + 60)
    seconds = time.time() - start
    export = {}
    path = os.path.join(out, "export.json")
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as f:
            export = json.load(f)
    outcome = export.get("outcome") or "no export"
    text = r.stdout
    begin = text.find("[")
    entries = []
    if begin >= 0:
        try:
            entries = json.loads(text[begin:])
        except ValueError:
            entries = []
    reply = []
    tool_calls = 0
    for e in entries:
        if e.get("type") == "message" and e.get("role") == "assistant":
            reply.extend(p.get("text") or "" for p in e.get("content") or [] if p.get("type") == "text")
        elif e.get("type") not in ("message", "reasoning"):
            tool_calls += 1
    error = None
    if r.returncode != 0 or outcome != "finished":
        message = (export.get("error") or {}).get("message") or r.stderr.strip()[-300:]
        error = "exit %d, outcome %s: %s" % (r.returncode, outcome, message)
    shutil.rmtree(work, ignore_errors=True)
    shutil.rmtree(os.path.join(out, "session"), ignore_errors=True)
    return "\n".join(reply), export.get("usage") or {}, outcome, tool_calls, seconds, error


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--host", required=True)
    p.add_argument("--spool", required=True)
    p.add_argument("--work", required=True)
    p.add_argument("--vibe", default=os.path.expanduser("~/.local/bin/vibe.exe" if os.name == "nt" else "~/.local/bin/vibe"))
    p.add_argument("--model", default="mistral-5-nano")
    p.add_argument("--thinking", default="low")
    p.add_argument("--parallel", type=int, default=2)
    p.add_argument("--limit", type=int, default=0)
    p.add_argument("--max-seconds", type=int, default=420)
    p.add_argument("--call-seconds", type=int, default=150)
    p.add_argument("--max-tokens", type=int, default=60000)
    p.add_argument("--ssh", default=r"C:\Windows\System32\OpenSSH\ssh.exe" if os.name == "nt" else "ssh")
    p.add_argument("--scp", default=r"C:\Windows\System32\OpenSSH\scp.exe" if os.name == "nt" else "scp")
    a = p.parse_args(argv)
    started = time.time()
    a.work = os.path.abspath(a.work)
    a.vibe_home = os.path.join(a.work, "vhome")
    for sub in ("vhome", "requests", "replies", "runs"):
        os.makedirs(os.path.join(a.work, sub), exist_ok=True)

    asked = remote_names(a, "requests")
    answered = set(remote_names(a, "replies"))
    pending = [k for k in asked if k not in answered]
    print("requests %d, answered %d, pending %d" % (len(asked), len(answered), len(pending)), flush=True)
    if not pending:
        print("pending 0")
        return 0
    todo = pending[:a.limit] if a.limit else pending
    missing = [k for k in todo if not os.path.isfile(os.path.join(a.work, "requests", k + ".json"))]
    if missing:
        r = run([a.scp, "-q", "-o", "BatchMode=yes", "-o", "ConnectTimeout=60",
                 "%s:%s/requests/*.json" % (a.host, a.spool), os.path.join(a.work, "requests")])
        if r.returncode != 0:
            sys.exit("vibe_answer.py: cannot copy the requests: %s" % r.stderr.strip()[:300])

    harness_path = os.path.join(a.work, "harness-tokens.json")
    if os.path.isfile(harness_path):
        with open(harness_path, encoding="utf-8") as f:
            harness_tokens = json.load(f)["inputTokens"]
    else:
        _, usage, outcome, _, _, error = ask_vibe(a, "Answer with one word.", "Say ok.", os.path.join(a.work, "runs", "harness"))
        if error:
            sys.exit("vibe_answer.py: the first call to vibe failed: %s" % error)
        harness_tokens = int(usage.get("input_tokens", 0))
        with open(harness_path, "w", encoding="utf-8") as f:
            json.dump({"inputTokens": harness_tokens, "question": "Say ok.", "system": "Answer with one word."}, f)
    print("vibe's own part of each request: about %d input tokens" % harness_tokens, flush=True)

    def one(key):
        with open(os.path.join(a.work, "requests", key + ".json"), encoding="utf-8") as f:
            request = json.load(f)
        messages = request.get("messages") or []
        if len(messages) != 1 or messages[0].get("role") != "user":
            return key, None, "a conversation of %d messages: only one user message is supported" % len(messages)
        reply, usage, outcome, tool_calls, seconds, error = ask_vibe(
            a, request.get("system") or "", messages[0].get("content") or "", os.path.join(a.work, "runs", key))
        if error:
            return key, None, error
        stored = {"reply": reply, "inputTokens": int(usage.get("input_tokens", 0)),
                  "outputTokens": int(usage.get("output_tokens", 0)), "harnessTokens": harness_tokens,
                  "seconds": round(seconds, 1), "toolCalls": tool_calls, "model": a.model, "thinking": a.thinking}
        path = os.path.join(a.work, "replies", key + ".json")
        with open(path + ".tmp", "w", encoding="utf-8") as f:
            json.dump(stored, f, ensure_ascii=False)
        os.replace(path + ".tmp", path)
        return key, stored, None

    done = failed = skipped = 0
    fresh = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, a.parallel)) as pool:
        futures = []
        for key in todo:
            if os.path.isfile(os.path.join(a.work, "replies", key + ".json")):
                fresh.append(key)
                continue
            futures.append(pool.submit(lambda k=key: one(k) if time.time() - started < a.max_seconds else (k, None, "skipped")))
        for n, future in enumerate(concurrent.futures.as_completed(futures), 1):
            key, stored, error = future.result()
            if error == "skipped":
                skipped += 1
            elif error:
                failed += 1
                print("%d of %d: %s failed: %s" % (n, len(futures), key[:8], error[:200]), flush=True)
            else:
                done += 1
                fresh.append(key)
                print("%d of %d: %s answered in %.0f s, %d chars, %d out tokens%s" % (
                    n, len(futures), key[:8], stored["seconds"], len(stored["reply"]), stored["outputTokens"],
                    ", %d tool calls" % stored["toolCalls"] if stored["toolCalls"] else ""), flush=True)

    for i in range(0, len(fresh), 40):
        part = [os.path.join(a.work, "replies", k + ".json") for k in fresh[i:i + 40]]
        r = run([a.scp, "-q", "-o", "BatchMode=yes", "-o", "ConnectTimeout=60"] + part + ["%s:%s/replies/" % (a.host, a.spool)])
        if r.returncode != 0:
            sys.exit("vibe_answer.py: cannot copy the replies back: %s" % r.stderr.strip()[:300])
    left = len(pending) - len(fresh)
    print("answered %d, failed %d, not started %d (time), copied back %d; pending %d; %.0f s" % (
        done, failed, skipped, len(fresh), left, time.time() - started))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
