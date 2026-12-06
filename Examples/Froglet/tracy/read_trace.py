#!/usr/bin/env python3
"""Reads back what `frog diagnose` captured: prints the trace.json of a diagnosis report as a short text.

    frog diagnose Examples/Froglet/tracy/diagnose.flet --output report
    python3 Examples/Froglet/tracy/read_trace.py report/trace.json

trace.json is the capture (capture.tracy) written as Chrome trace events, the format of FrogEngine's black box
(Docs/froglet/tracy.md, "The trace.json of a diagnosis"). Only the standard library is needed: this is also the
shortest example of reading that format from a tool of your own.
"""
import json
import sys


def read(path):
    with open(path, encoding="utf-8") as file:
        return json.load(file)


def describe(trace):
    """The lines this script prints for one trace."""
    events = trace["traceEvents"]
    summary = trace.get("summary", {})
    other = trace["otherData"]
    lines = []

    lines.append("%s, captured with Tracy %s: %.1f ms, %d zones" % (
        other.get("app", "?"), other.get("tracyVersion", "?"),
        summary.get("duration_us", 0) / 1000, summary.get("zone_count", 0)))

    # Every Froglet function is a zone (cat "froglet") that carries its file and the line of its declaration.
    # summary.zones counts every zone of the capture, even those the export had no room to write one by one.
    lines.append("")
    lines.append("Froglet functions, the most time in their own code first:")
    for zone in summary.get("zones", []):
        if zone["cat"] != "froglet":
            continue
        lines.append("  %-10s %s:%d  %6d calls  %9.3f ms in itself" % (
            zone["name"], zone["file"], zone["line"], zone["count"], zone["self_us"] / 1000))

    # trace.measure("name") ... is a zone of the category "measure", counted in the summary like the functions.
    lines.append("")
    lines.append("trace.measure:")
    for zone in summary.get("zones", []):
        if zone["cat"] == "measure":
            lines.append("  %-10s %4d times  %9.3f ms" % (zone["name"], zone["count"], zone["total_us"] / 1000))

    # trace.frame() cuts the run into frames.
    lines.append("")
    lines.append("trace.frame:")
    for frames in summary.get("frames", []):
        lines.append("  %-10s %4d frames, median %.3f ms, longest %.3f ms" % (
            frames["name"], frames["count"], frames["median_us"] / 1000, frames["max_us"] / 1000))

    # trace.plot(name, value) is a counter event; counters named "memory.<pool>" are the profiler's, not the program's.
    plots = {}
    for event in events:
        if event["ph"] == "C" and not event["name"].startswith("memory."):
            plots.setdefault(event["name"], []).append(event["args"]["value"])
    lines.append("")
    lines.append("trace.plot:")
    for name in sorted(plots):
        values = plots[name]
        lines.append("  %-10s %4d points, from %g to %g" % (name, len(values), values[0], values[-1]))

    # trace.mark and each printed line are instant events of the category "log"; Tracy's own notes are "debug".
    lines.append("")
    lines.append("Messages (trace.mark and what the program printed):")
    for event in events:
        if event["ph"] == "i" and event.get("cat") == "log" and event["args"].get("level") != "debug":
            lines.append("  %9.3f ms  %s" % (event["ts"] / 1000, event["args"]["text"]))

    # Where the memory still held at the end was allocated: a Froglet function and line, from the call stack.
    memory = summary.get("memory", {})
    lines.append("")
    lines.append("Memory: %d allocations, %d bytes at the peak, %d bytes still held at the end by:" % (
        memory.get("allocs", 0), memory.get("peak_bytes", 0), memory.get("not_freed_bytes", 0)))
    for place in trace.get("memory", [])[:5]:
        lines.append("  %-10s %s:%d  %6d bytes in %d blocks" % (
            place["zone"], place["file"], place["line"], place["bytes"], place["count"]))
    return lines


def main():
    if len(sys.argv) != 2:
        print("usage: read_trace.py <report>/trace.json", file=sys.stderr)
        return 2
    print("\n".join(describe(read(sys.argv[1]))))
    return 0


if __name__ == "__main__":
    sys.exit(main())
