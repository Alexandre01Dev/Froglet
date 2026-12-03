#!/usr/bin/env bash
# End-to-end check of `frog diagnose` with the real Tracy: runs Examples/Froglet/tracy/diagnose.flet instrumented
# under Tracy's capture tool, then checks the report folder — the capture exists, and its export (trace.json) holds
# the program's zones with their Froglet names, file and lines, std.trace's measures, messages, plot and frames, and
# memory events with call stacks that reach Froglet lines.
#
#   scripts/tracy-check.sh <frog> [output-folder]
#
# <frog> is a built frog (Tools/FrogCli/bin/<configuration>/net10.0/frog). Needs what frog diagnose needs: a C and
# a C++ compiler, cmake, and either the network (Tracy v0.14.1 is fetched from its official repository) or
# FROG_TRACY_DIR, FROG_TRACY_CAPTURE and FROG_TRACY_EXPORT naming what was built elsewhere. No screen: nothing here
# opens Tracy's viewer (Docs/froglet/tracy.md lists what to look at in it).
set -euo pipefail

frog=${1:?usage: scripts/tracy-check.sh <frog> [output-folder]}
root=$(cd "$(dirname "$0")/.." && pwd)
program="$root/Examples/Froglet/tracy/diagnose.flet"
out=${2:-$(mktemp -d)}/report

"$frog" diagnose "$program" --output "$out" --plain

for file in capture.tracy trace.json resume.md logs.txt .frog-trace-report; do
    [ -s "$out/$file" ] || { echo "FAIL: $out/$file is missing or empty" >&2; exit 1; }
done

python3 -I - "$out/trace.json" "$program" <<'PY'
import json, re, sys

trace = json.load(open(sys.argv[1], encoding="utf-8"))
program = sys.argv[2]
source = open(program, encoding="utf-8").read().split("\n")
events = trace["traceEvents"]
failures = []

def check(condition, text):
    if not condition:
        failures.append(text)

def declared(name):
    for number, line in enumerate(source, 1):
        if re.match(r"\s*fun " + re.escape(name) + r"\(", line):
            return number
    raise SystemExit("the sample has no function " + name)

other = trace["otherData"]
check(other.get("source") == "tracy", "otherData.source is not tracy")
check(other.get("reason") == "diagnosis", "otherData.reason: %r" % other.get("reason"))

zones = [e for e in events if e["ph"] == "X" and e.get("cat") == "froglet"]
expected = {"fib": None, "spawn": 1, "step": 40, "labels": 4, "main": 1}
for name, count in expected.items():
    mine = [z for z in zones if z["name"] == name]
    check(mine, "no zone named %s" % name)
    if not mine:
        continue
    check(count is None or len(mine) == count, "%s: %d zones, expected %s" % (name, len(mine), count))
    args = mine[0]["args"]
    check(args["file"] == program, "%s: file %r" % (name, args["file"]))
    check(args["line"] == declared(name), "%s: line %s, declared at %s" % (name, args["line"], declared(name)))
    check("function" not in args, "%s: a function named as its zone needs no args.function" % name)
# fib(12) makes 465 calls, 40 times.
check(len([z for z in zones if z["name"] == "fib"]) == 465 * 40, "fib: %d zones" % len([z for z in zones if z["name"] == "fib"]))
check(any(z["name"] == "<top level>" and z["args"]["line"] == 1 for z in zones), "no <top level> zone at line 1")

measures = [e for e in events if e["ph"] == "X" and e.get("cat") == "measure"]
check(sorted(set(m["name"] for m in measures)) == ["simulate", "think"], "measures: %r" % sorted(set(m["name"] for m in measures)))
check(len(measures) == 80, "%d measures, expected 80" % len(measures))
check(all(m["args"].get("function") == "trace.measure" for m in measures), "a measure does not say args.function")

frames = [e for e in events if e["ph"] == "X" and e.get("cat") == "frame"]
check(len(frames) == 40, "%d frames, expected 40" % len(frames))

plots = [e for e in events if e["ph"] == "C" and e["name"] == "farthest"]
used = [e for e in events if e["ph"] == "C" and e["name"] == "memory.default"]
check(len(used) > 50 and max(e["args"]["value"] for e in used) > 0, "no memory.default counter")
check(len(plots) == 40, "%d points of the plot 'farthest', expected 40" % len(plots))
check(all(isinstance(p["args"]["value"], (int, float)) for p in plots), "a plot point is not a number")
check(plots and plots[-1]["args"]["value"] > plots[0]["args"]["value"], "the plot does not grow")

logs = [e for e in events if e["ph"] == "i" and e.get("cat") == "log"]
texts = [e["args"]["text"] for e in logs]
check("start: 40 frames of 200 particles" in texts, "no message for trace.mark('start', ...)")
check("done" in texts, "no message for trace.mark('done')")
if sys.platform.startswith("linux"):
    check("frame 0 labels 50" in texts, "no message for the program's print (glibc tee)")
check(all(e["args"]["level"] in ("debug", "info", "warn", "error") for e in logs), "a message has no level")

memory = [e for e in events if e["ph"] == "i" and e.get("cat") == "memory"]
allocs = [e for e in memory if e["name"] == "alloc"]
frees = [e for e in memory if e["name"] == "free"]
check(len(allocs) > 100, "%d allocations" % len(allocs))
check(len(frees) > 0, "%d frees" % len(frees))
check(all(e["args"]["ptr"].startswith("0x") and e["args"]["bytes"] >= 0 for e in memory), "a memory event has no ptr or bytes")
frames_table = trace["stackFrames"]
def stack(event):
    rows, node = [], str(event.get("sf", ""))
    while node in frames_table:
        rows.append(frames_table[node])
        node = frames_table[node].get("parent", "")
    return rows
with_stack = [e for e in allocs if "sf" in e]
check(len(with_stack) > 100, "%d allocations with a call stack" % len(with_stack))
check(any(any(row["category"].startswith(program + ":") for row in stack(e)) for e in with_stack),
      "no allocation's call stack reaches a line of the Froglet file")
check(any(any(row["name"].startswith("flet_labels") for row in stack(e)) for e in with_stack),
      "no allocation's call stack goes through labels()")

threads = [e for e in events if e["ph"] == "M" and e["name"] == "thread_name"]
check(any(t["args"]["name"] == "Main thread" for t in threads), "no thread named 'Main thread'")

held = trace["memory"]
check(all(set(row) == {"zone", "file", "line", "bytes", "count", "grew"} for row in held), "a row of memory has other fields")
check(held == sorted(held, key=lambda row: -row["bytes"]), "memory is not ordered by bytes")
for key in ("app", "captureName", "tracyVersion"):
    check(isinstance(other.get(key), str) and other[key], "otherData.%s is missing" % key)
for key in ("firstUs", "lastUs", "events"):
    check(isinstance(other.get(key), (int, float)), "otherData.%s is not a number" % key)
check(other["events"] >= len([e for e in events if e["ph"] != "M"]), "otherData.events is below the events written")
# Scalpel's limits for one file.
check(len(events) <= 200000, "%d events: more than Scalpel reads" % len(events))
check(__import__("os").path.getsize(sys.argv[1]) <= 32 * 1024 * 1024, "trace.json is over 32 MiB")

summary = trace["summary"]
check(summary["zone_count"] >= len(zones), "summary.zone_count is below the zones exported")
check(summary["zones"] and all(k in summary["zones"][0] for k in ("name", "file", "line", "count", "total_us", "self_us", "max_us")),
      "summary.zones is empty or incomplete")
check(summary["memory"]["allocs"] >= len(allocs), "summary.memory.allocs is below the allocations exported")
check(program in summary["sources"], "the capture does not carry the Froglet source (summary.sources)")

if failures:
    print("FAIL:")
    for failure in failures:
        print("  - " + failure)
    sys.exit(1)
print("trace.json: %d events; %d Froglet zones, %d measures, %d frames, %d plot points, %d messages, %d memory events"
      % (len(events), len(zones), len(measures), len(frames), len(plots), len(logs), len(memory)))
PY

grep -q '^# Black box: diagnose — diagnosis$' "$out/resume.md" || { echo "FAIL: resume.md has no title" >&2; exit 1; }
grep -q '^- froglet: fib (diagnose.flet:' "$out/resume.md" || { echo "FAIL: resume.md does not list fib" >&2; exit 1; }
grep -q '\[stdout\] frame 0 labels 50' "$out/logs.txt" || { echo "FAIL: logs.txt has no printed line" >&2; exit 1; }

# The example's reader reads the capture back (Examples/Froglet/tracy/read_trace.py).
read_back=$(python3 -I "$root/Examples/Froglet/tracy/read_trace.py" "$out/trace.json")
echo "$read_back" | grep -q '^  fib  *.*diagnose.flet:10  *18600 calls' || { echo "FAIL: read_trace.py does not show fib" >&2; exit 1; }
echo "$read_back" | grep -q '^  farthest  *40 points' || { echo "FAIL: read_trace.py does not show the plot" >&2; exit 1; }
echo "OK: $out"
