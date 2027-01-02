"""Model command for the evals harness: one chat request to an OpenAI-compatible server (Ollama, on this machine
unless "base" names another). Reads {"model", "base", "system", "messages", "num_ctx"?} on stdin, writes
{"reply", "inputTokens", "outputTokens", "seconds", "failed", "error"} on stdout. Standard library only."""
import json
import sys
import time
import urllib.request


def main() -> int:
    request = json.load(sys.stdin)
    base = request.get("base", "http://127.0.0.1:11434/v1").rstrip("/")
    messages = []
    if request.get("system"):
        messages.append({"role": "system", "content": request["system"]})
    messages.extend(request.get("messages", []))
    body = {"model": request["model"], "messages": messages, "stream": False}
    if request.get("num_ctx"):
        # Ollama reads options from an OpenAI request too; without it the server's default context may cut the prompt.
        body["options"] = {"num_ctx": int(request["num_ctx"])}
    started = time.monotonic()
    out = {"reply": "", "inputTokens": 0, "outputTokens": 0, "seconds": 0.0, "failed": False, "error": ""}
    try:
        http = urllib.request.Request(base + "/chat/completions", data=json.dumps(body).encode("utf-8"),
                                      headers={"Content-Type": "application/json"}, method="POST")
        with urllib.request.urlopen(http, timeout=float(request.get("timeout", 570))) as response:
            answer = json.load(response)
        choice = answer["choices"][0]["message"]
        out["reply"] = choice.get("content") or ""
        usage = answer.get("usage") or {}
        out["inputTokens"] = int(usage.get("prompt_tokens") or 0)
        out["outputTokens"] = int(usage.get("completion_tokens") or 0)
        out["reasoningChars"] = len(choice.get("reasoning") or choice.get("reasoning_content") or "")
    except Exception as error:  # the harness counts a failed call as not answered
        out["failed"] = True
        out["error"] = type(error).__name__ + ": " + str(error)[:300]
        print(out["error"], file=sys.stderr)  # the harness keeps stderr, not the JSON, when errorFlag is set
    out["seconds"] = round(time.monotonic() - started, 1)
    json.dump(out, sys.stdout)
    return 0


if __name__ == "__main__":
    sys.exit(main())
