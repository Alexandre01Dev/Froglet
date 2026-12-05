#!/usr/bin/env python3
"""Turns measure.py's results.jsonl into the Markdown tables of the compile-times report.

    summarize.py [results.jsonl] > tables.md

Every cell is the median of the runs, with the range (min–max) beside it. Samples that failed (exit code != 0) are
left out and counted in a note under the table.
"""
import collections
import json
import os
import statistics
import sys

sys.stdout.reconfigure(encoding="utf-8")  # the ranges' dashes, whatever the console's code page
PATH = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser("~/build/compile-times/results.jsonl")
rows = [json.loads(line) for line in open(PATH, encoding="utf-8") if line.strip()]
process_rows = [r for r in rows if "wall_s" in r]
iterations = [r for r in rows if r.get("tier") == "inprocess-iteration"]


def fmt_s(values):
    if not values:
        return "—"
    m = statistics.median(values)
    lo, hi = min(values), max(values)
    if m < 1:
        return f"{m * 1000:.0f} ms ({lo * 1000:.0f}–{hi * 1000:.0f})"
    return f"{m:.2f} s ({lo:.2f}–{hi:.2f})"


def fmt_ms(values):
    if not values:
        return "—"
    m = statistics.median(values)
    lo, hi = min(values), max(values)
    if m >= 1000:
        return f"{m / 1000:.2f} s ({lo / 1000:.2f}–{hi / 1000:.2f})"
    if m >= 10:
        return f"{m:.0f} ms ({lo:.0f}–{hi:.0f})"
    return f"{m:.1f} ms ({lo:.1f}–{hi:.1f})"


def table(headers, body):
    out = ["| " + " | ".join(headers) + " |", "|" + "|".join("---" for _ in headers) + "|"]
    out += ["| " + " | ".join(str(c) for c in line) + " |" for line in body]
    return "\n".join(out)


failed = collections.Counter()
groups = collections.defaultdict(list)
for r in process_rows:
    key = (r["label"], r["lang"], r["tier"], r["scenario"])
    if r["rc"] != 0:
        failed[key] += 1
        continue
    groups[key].append(r)


def walls(key):
    return [r["wall_s"] for r in groups.get(key, [])]


def cpus(key):
    return [r["cpu_s"] for r in groups.get(key, [])]


labels = sorted({r["label"] for r in process_rows})

# ── Load per label ──
print("## Load during each input\n")
print("Linux: the one-minute load average before each sample. Windows: the cores the rest of the machine kept busy "
      "during each sample (16 logical cores on the reference PC).\n")
body = []
for label in labels:
    loads = [r["load1"] for r in process_rows if r["label"] == label]
    body.append([label, len(loads), f"{min(loads):.1f}", f"{statistics.median(loads):.1f}", f"{max(loads):.1f}"])
print(table(["input", "samples", "load min", "load median", "load max"], body))
print()

# ── Process-level, every group ──
print("## Whole processes (wall time, then CPU time = user + system of the process and its children)\n")
body = []
for key in sorted(groups):
    label, lang, tier, scenario = key
    body.append([label, lang, tier, scenario, fmt_s(walls(key)), fmt_s(cpus(key)),
                 f"{statistics.median(r.get('maxrss_mb', r.get('peak_commit_mb', 0)) for r in groups[key]):.0f} MB"])
print(table(["input", "language", "tool / tier", "scenario", "wall: median (range)", "CPU: median (range)",
             "peak memory"], body))
print("\nPeak memory: RSS of the largest process on Linux; on Windows the largest peak committed private memory of "
      "one process of the tree (a different measure, not comparable with the Linux figures).")
if failed:
    print("\nFailed samples (left out): " + ", ".join(f"{'/'.join(k)} ×{n}" for k, n in sorted(failed.items())))
print()

# ── In-process Froglet phases ──
print("## Froglet in one process: phases (ms)\n")
fields = [("hostMs", "host creation"), ("vmCompileMs", "whole compile (VM tier)"), ("parseEntryMs", "parse entry"), ("setupMs", "manifest+setup"),
          ("lowerEntryMs", "lower entry"), ("moduleGraphMs", "read+parse imports"),
          ("checkAndEmitMs", "type-check + emit bytecode"), ("analyzersMs", "analyzers"),
          ("ilMs", "IL tier (lowering + IL emit)"), ("cEmitMs", "C backend (lowering + C emit)")]
by_label = collections.defaultdict(list)
for r in iterations:
    by_label[r["label"]].append(r)
for label in sorted(by_label):
    its = by_label[label]
    sample = its[0]
    info = []
    for k in ("modules", "functions", "instructions", "cLines"):
        if k in sample:
            info.append(f"{k} {sample[k]}")
    for k in ("ilOk", "cOk"):
        if sample.get(k) is False:
            info.append(f"{k}=false: {sample.get('ilRefusal') or sample.get('cRefusal')}")
    if "phasesSkipped" in sample:
        info.append("breakdown skipped: " + sample["phasesSkipped"])
    print(f"### {label}\n\n{'; '.join(info)}\n")
    body = []
    profiled = any("vmCompileJitMs" in r for r in its)
    for field, title in fields:
        cold_official = [r[field] for r in its if r["iteration"] == 0 and r["order"] == "official-first" and field in r]
        cold_phases = [r[field] for r in its if r["iteration"] == 0 and r["order"] == "phases-first" and field in r]
        # The first compilation in a process is cold for whichever ran first: the real compilation in
        # official-first processes, the replica's phases in phases-first ones. IL and C always follow both.
        cold = cold_phases if field not in ("vmCompileMs", "ilMs", "cEmitMs") else cold_official
        warm = [r[field] for r in its if r["iteration"] >= 2 and field in r]
        if not warm and not cold:
            continue
        line = [title, fmt_ms(cold), fmt_ms(warm)]
        if profiled:
            # The runtime's own counters (CompileTimesCommand's Probe): the JIT's share of the cold figure, what the
            # phase allocates once warm.
            jit_field, alloc_field = field[:-2] + "JitMs", field[:-2] + "AllocMB"
            cold_order = "phases-first" if field not in ("vmCompileMs", "ilMs", "cEmitMs") else "official-first"
            jit = [r[jit_field] for r in its if r["iteration"] == 0 and r["order"] == cold_order and jit_field in r]
            alloc = [r[alloc_field] for r in its if r["iteration"] >= 2 and alloc_field in r]
            line += [fmt_ms(jit), f"{statistics.median(alloc):.0f}" if alloc else "—"]
        body.append(line)
    headers = ["phase", "first in a fresh process (JIT cold)", "warm (iterations 2 on)"]
    if profiled:
        headers += ["of which JIT, cold", "allocated MB, warm"]
    print(table(headers, body))
    print()
