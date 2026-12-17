# std.system

Source: Bundled/std.system/project.pad. Read the machine's processes and their memory, never change them. Modules: `std.system`. Capabilities: system.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/SystemInfo/StandardSystemModule.cs (Froglet.StandardLibrary.SystemInfo.StandardSystemModule: the Froglet text it generates, exported declarations):

- `record Process`: A process of the table. `started` is when it started, in ms since 1970; `cpuNs` the CPU time it used; `rss` its resident bytes; `privateBytes` its private bytes (Windows: the commit charge); `privateWorkingSet` the private pages in RAM now (Windows: Task Manager's Memory column); `command` its command line.
  - `pid: Int, ppid: Int, started: Int?, cpuNs: Int?, rss: Int?, privateBytes: Int?, threads: Int?`
  - `name: String, executable: String, command: String, privateWorkingSet: Int?`
- `record Variable { pid: Int, name: String, value: String }`: One of the two variables of a process's environment std.system answers (UNBOUND_ELECTRON_HEAP_STATS, FROGLIGHT_STATS: where it writes its heaps and frames).
- `record Category { category: String, dirty: Int, clean: Int, regions: Int }`: Part of a footprint: the bytes of one kind of memory, dirty (and swapped) and clean, in how many mappings.
- `record Footprint { pid: Int, name: String, categories: List<Category> }`: What a process holds, by category.
- `record Memory { pid: Int, footprint: Int, gpu: Int?, resident: Int? }`: A process's figure in a list: its footprint, its GPU memory when it was asked for, and what of its own memory is in RAM now where the system says it (Windows: the private working set; null elsewhere).
- `record Counters`: A process's counters, each null where the system did not give it.
  - `pid: Int, cpuNs: Int?, threads: Int?, diskRead: Int?, diskWritten: Int?, gpuNs: Int?`
- `record Bridge { pid: Int, path: String }`: The JavaScript bridge library a process maps.
- `record Machine { cpu: String?, cores: Int?, memory: Int?, gpus: List<String> }`: The machine: its processor, its cores, its memory in bytes, its display adapters.
- `record Clock { epochMs: Int, offsetMinutes: Int }`: Now, in ms since 1970, and the local time's offset from UTC in minutes.
- `fun available(): Bool`: Whether this program may read the machine: false in a web build, without a host, or where the host did not grant it. Every other function fails with FLET3006 when this is false.
- `fun pid(): Int`: This program's process id (its host's, natively).
- `fun processes(): List<Process>`: Every process the system shows this program.
- `fun environments(pids: List<Int>): List<Variable>`: The two variables std.system answers of each of `pids`' environments (the others are never read).
- `fun footprints(pids: List<Int>): List<Footprint>`: What each of `pids` holds, by category; a process gone or not readable is left out.
- `fun memory(pids: List<Int>, gpu: List<Int>): List<Memory>`: Each of `pids`' footprint as a list shows it, with the GPU's memory of those of `gpu` added.
- `fun counters(pids: List<Int>): List<Counters>`: Each of `pids`' counters: CPU time, threads, disk, GPU time.
- `fun bridges(pids: List<Int>): List<Bridge>`: The JavaScript bridge each of `pids` maps, for those that map one.
- `fun machine(): Machine`: The machine.
- `fun stats(folder: String): Map<String, Json>`: The heap and window files of a stats folder (an absolute path), by file name: `<pid>-<n>.json` and `<pid>-window.json`, each as its JSON.
- `fun running(pid: Int): Bool`: Whether the process `pid` runs (one the system will not open counts: it is there).
- `fun clock(): Clock`: Now, and the local time's offset from UTC.
- `fun setting(name: String): String`: The text this application kept under `name` (1 to 32 of a-z, 0-9 and -), empty when none.
- `fun keep(name: String, text: String)`: Keeps `text` (64 KiB at most) under `name` for this application, for its next run.
- `fun later(verb: String, argument: String, done: fun(Bool, String): Void)`: Asks `verb` of the machine without waiting for it: the host reads it on a thread of its own and `done` gets the answer (true and its text, or false and why) at a later turn, through `settle`. A page's first frame never waits for the machine this way (Scalpel's list of processes took 0.2 to 0.7 s). The page hands std.system the host's messages once: `onMessage(system.settle)` (std.dom).
- `fun processesLater(done: fun(List<Process>?, String): Void)`: `processes()` without waiting: `done` gets the table, or null and why.
- `fun memoryLater(pids: List<Int>, gpu: List<Int>, done: fun(List<Memory>?, String): Void)`: `memory(pids, gpu)` without waiting: `done` gets the figures, or null and why.
- `fun machineLater(done: fun(Machine?, String): Void)`: `machine()` without waiting: `done` gets the machine, or null and why.
- `fun pending(): Bool`: Whether a read asked `later` has not been answered yet.
- `fun settle(channel: String, payload: String)`: A message of the host's: an answer to a read asked `later` (on the channel "std.system": its ticket, 1 or 0, then its text, a line each) goes to its `done`; any other message is left alone.

No verified example includes this package.
