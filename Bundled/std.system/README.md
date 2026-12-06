# std.system: reading the machine a program runs on

`std.system` lets a program read the processes of the machine it runs on, what memory each holds, their counters and
the machine itself. It never changes them: no function starts, stops or signals a process, and the only thing it
writes is the program's own settings. Scalpel, the inspector of trees of processes, is built on it.

```flet
include std.system as system;

if (system.available()) {
    for (p in system.processes()) {
        print("${p.pid} ${p.name} ${p.rss ?? -1}");
    }
    const mine = system.footprints([system.pid()])[0];
    for (c in mine.categories) { print("${c.category}: ${c.dirty} dirty, ${c.clean} clean"); }
}
```

## Who answers

| Where | What answers | Without it |
|---|---|---|
| a native library (`frog build --lib`) attached to a page | the page host, operation 190 ([c-abi.md](c-abi.md)); LilyFrame's host answers only an app launched with FrogLight's `--app --grant froglet-native --grant system` (never a manifest's request, never a site's page, never inferred) | FLET3006 |
| the virtual machine and typed IL | the `IFletSystemHost` the host installs on `NativeSystemModule` (`std` registers one that refuses) | FLET3006 |
| a web build | nothing: a page in a browser cannot read the machine | FLET3006 |

`available()` says beforehand whether calls will be answered. The module stands for the `system` capability: a package
whose code includes it declares `capabilities system`, and an application requests it with
`capability system "why"` in `froglet.fletproj`.

## Functions

Every figure the system did not give is `null`, never a plausible zero.

| Function | Answers |
|---|---|
| `available(): Bool` | whether this program may read the machine |
| `pid(): Int` | this program's process id (its host's, natively) |
| `processes(): List<Process>` | every process: `pid`, `ppid`, `started` (ms since 1970), `cpuNs`, `rss`, `privateBytes` (Windows: the commit charge), `threads`, `name`, `executable`, `command`, `privateWorkingSet` (Windows: the private pages in RAM now, Task Manager's Memory column; null elsewhere) |
| `environments(pids): List<Variable>` | of each process's environment, only `UNBOUND_ELECTRON_HEAP_STATS` and `FROGLIGHT_STATS` (where it writes its heaps and frames) |
| `footprints(pids): List<Footprint>` | what each holds by category (`dirty`, `clean`, `regions`); a process gone is left out |
| `memory(pids, gpu): List<Memory>` | each footprint as a list shows it, with the GPU's memory of the pids of `gpu`, and `resident`: what of it is in RAM now (Windows: the private working set; null elsewhere) |
| `counters(pids): List<Counters>` | CPU time, threads, disk read and written, GPU time |
| `bridges(pids): List<Bridge>` | the JavaScript bridge library each maps (Linux; none on Windows, where listing a process's modules needs a right that reads its memory) |
| `machine(): Machine` | the processor, its cores, the memory in bytes, the display adapters |
| `stats(folder): Map<String, Json>` | a stats folder's `<pid>-<n>.json` and `<pid>-window.json` files: only a folder an `environments` answer named (or the host's own environment), opened without following a link |
| `running(pid): Bool` | whether the process runs (one the system will not open counts) |
| `clock(): Clock` | now, in ms since 1970, and the local offset from UTC in minutes |
| `setting(name): String` / `keep(name, text)` | the program's own settings (a name of 1 to 32 of `a-z`, `0-9`, `-`, not one of Windows' device names `con`, `prn`, `aux`, `nul`, `com0`-`com9`, `lpt0`-`lpt9`; 64 KiB each, 64 settings at most), kept by library and by site |

Bounds, the host's: 4096 pids a call, an answer of 16 MiB (refused as soon as it grows past that, never cut), 256
stats files of 1 MiB each (written again as JSON from what was parsed), the last 64 stats folders named, 64 MiB a file
of /proc. Each call counts 1/200 of a page turn's work, and its answer's length: a turn makes a few hundred calls at
most. Linux reads `/proc` (smaps, DRM's fdinfo for the GPU); Windows the system's process table, PDH's GPU counters
and the display adapters; macOS the kernel's own interfaces (libproc's `proc_listallpids`, `proc_pidinfo`,
`proc_pid_rusage`, `sysctl`'s `KERN_PROCARGS2`), launching no program and taking no task port.

## What it never does (class A)

- Start, stop, signal or change a process; read another process's memory contents (Windows: every process is opened
  for `PROCESS_QUERY_LIMITED_INFORMATION` only).
- Read more of an environment than `UNBOUND_ELECTRON_HEAP_STATS` and `FROGLIGHT_STATS`: the list is fixed in the
  host's native code, not configurable from Froglet.
- Follow a link others could change: a stats folder and the settings folder are walked from `/` one folder at a time
  (`openat`, `O_NOFOLLOW`), a link on the way followed only when root or the program's user owns it in a folder only
  they may change (macOS' `/var`, `/tmp`), never as the last name; their files are opened relative to the open folder,
  without following a link, each read bounded. Windows: the folder is held open, not a reparse point and not
  renamable while held, and a file is read only when its final path is directly in the folder's.
- Answer a package that was not granted `system` in `frog.lock` (FLET1736), or an application without the
  `capability system` line (FLET4202).
