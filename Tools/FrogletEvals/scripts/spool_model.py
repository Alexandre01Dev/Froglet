#!/usr/bin/env python3
"""A model profile's program that answers from a spool another machine fills.

    python3 -I spool_model.py          (the request, a JSON object, on standard input)

For a model whose client cannot run where the harness runs (a CLI logged in on another computer). The harness
calls this program once per attempt, as any `command` profile (see trials/models/vibe-mistral-5-nano-low.json):

- the request is {"model", "system", "messages"}; its key is the start of the SHA-256 of that object;
- when `<spool>/<model>/replies/<key>.json` exists, its reply and token counts are printed: the attempt is answered;
- otherwise the request is written to `<spool>/<model>/requests/<key>.json` and the program prints
  {"pending": true}, which the profile names as its `errorFlag`: the harness records the attempt as not answered
  and asks again when the same `run` command is repeated.

So a run goes in passes: `run` (every request is spooled), the other machine answers them (vibe_answer.py), `run`
again (every answer is read and graded). <spool> is $FROG_EVALS_SPOOL, or ~/evals-out/spool. Standard library only.
"""
import hashlib
import json
import os
import sys


def request_key(request):
    text = json.dumps(request, sort_keys=True, ensure_ascii=False, separators=(",", ":"))
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:24]


def main():
    request = json.loads(sys.stdin.read())
    model = str(request.get("model") or "model")
    if not all(c.isalnum() or c in "-._" for c in model):
        print("spool_model.py: the model name must be letters, digits, '-', '.' or '_'", file=sys.stderr)
        return 64
    root = os.environ.get("FROG_EVALS_SPOOL") or os.path.expanduser("~/evals-out/spool")
    spool = os.path.join(root, model)
    key = request_key(request)
    reply_path = os.path.join(spool, "replies", key + ".json")
    if os.path.isfile(reply_path):
        with open(reply_path, encoding="utf-8") as f:
            stored = json.load(f)
        print(json.dumps({"reply": stored["reply"], "inputTokens": int(stored.get("inputTokens", 0)),
                          "outputTokens": int(stored.get("outputTokens", 0)), "pending": False}))
        return 0
    requests = os.path.join(spool, "requests")
    os.makedirs(requests, exist_ok=True)
    os.makedirs(os.path.join(spool, "replies"), exist_ok=True)
    path = os.path.join(requests, key + ".json")
    if not os.path.isfile(path):
        temporary = "%s.%d.tmp" % (path, os.getpid())
        with open(temporary, "w", encoding="utf-8") as f:
            json.dump(request, f, ensure_ascii=False)
        os.replace(temporary, path)
    print(json.dumps({"reply": "", "inputTokens": 0, "outputTokens": 0, "pending": True}))
    return 0


if __name__ == "__main__":
    sys.exit(main())
