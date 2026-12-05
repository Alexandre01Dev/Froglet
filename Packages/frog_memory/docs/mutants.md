# Mutation pass of frog_memory

`python3 -I tools/mutate.py --frog <frog> --jobs 2 --report <file>` mutates the Froglet functions of
`frog_memory.flet` named in its `FUNCTIONS` list (41 of them) and every code line of `csrc/ffm.c` (not the text of a
trailing `/* comment */`), and runs `frog_memory_test.flet` against each mutant. frog-memory's own sources
(`csrc/fm/`) are mutated in the frog-memory repository (its `docs/MUTANTS.md`).

## Results

| Run | Code | `frog_memory.flet` | `csrc/ffm.c` | Total |
|---|---|---|---|---|
| 2026-12-04 00:46 | 4f9cedf (19 tests, 24 functions) | 79 / 88 | 74 / 136 | 153 / 224 (68.3 %) |
| 2026-12-05 12:47 | 4f9cedf + 10 tests (29) | 82 / 88 | 101 / 136 | 183 / 224 (81.7 %) |
| 2026-12-05 (last) | after both independent reviews (33 tests, 41 functions) | 102 / 113 | 104 / 146 | 206 / 259 (79.5 %) |

The last run covers more code than the first two (17 more Froglet functions, the review fixes in `ffm.c`), so its
score is not comparable with theirs. The line numbers below are the last run's.

What the tests added since 4f9cedf aim at: arguments beyond 32 bits that the adapter narrows (2^32 + 50 would become
a valid 50), tag 0 for nodes and releasers, tags beyond 32 bits, handle 0 (the adapter's free slots hold 0), the
first governor's slot, `ffm_jobs_waiting` for tag 0, the longest name (31 characters) in node, account and event
figures, the event ring after a partial read up to its last slot, a thread taking its jobs from behind another
thread's in a full queue, an expired job replaced in the queue, the thread (-1) of a node reached by handle, handles
of another governor, a view's dispose, a node's destroy forgetting its subtree's stops, and two threads governing at
once (a busy pass is `false`, never an error).

## The 53 survivors of the last run

### `frog_memory.flet` (11): equivalent

| Line | Mutant | Why it cannot change behaviour |
|---|---|---|
| 337 | `Int root = 1` in `root` | out parameter: `fm_gov_root` writes it, and a failure throws before it is used |
| 471, 472 | `Int target = 1`, `Int ticket = 1` in `runJobs` | out parameters: `ffm_job_take` writes both before anything reads them |
| 708, 723 | `Int made = 1` in `child`, `account` | out parameters: `ffm_node_create` and `fm_account_create` set them to 0 first, and a failure throws before `made` is used |
| 651 | `this.handle != 0 \|\| !this.owner` | adds two cases: an owner, whose governor is destroyed just before (the calls on its accounts then refuse, and their status is not checked), and a disposed view, whose maps are already empty |
| 651 | `this.handle != 1` | no governor handle is 1 |
| 655 (×2), 985 (×2) | `dispose` and `clearReleaser` pass cost 1 or visibility 1 when removing a releaser | frog-memory accepts 0 and 1 for both and keeps them only for a releaser; removing it makes them irrelevant, and the next `setReleaser` sets both again |

### `csrc/ffm.c` (42)

Equivalent: the value is overwritten, or frog-memory refuses the same input itself.

| Line | Mutant | Why |
|---|---|---|
| 134 | `e->size <= sizeof slot->ev` | at equality both branches copy the same size |
| 162, 277 | `fm_gov g = 1`, `fm_node n = 1` | `fm_gov_create` and `fm_node_create` write their out parameter (to 0 first, on failure) |
| 214 | `uint32_t mine = 1` in `ffm_govern` | overwritten whenever the governor has a slot; without one, the restore after `FM_E_BUSY` finds no slot either |
| 245, 246, 247 (×2) | `v[10]`, last element 1, `i <= 8`, `i < 9` | `v[8]` is a padding element: checking it, or giving it 1, checks a constant within bounds |
| 248 (×2) | `<= INT32_MIN`, `>= INT32_MAX` | frog-memory takes -1, 0 or 1 to 100 (10000 for PSI fields): it refuses INT32_MIN and INT32_MAX itself |
| 250 | `memset(&c, 1, …)` | every field of `fm_pressure_config` is assigned after the memset |
| 269 (×2), 284 (×2) | `soft_pct > 101`, `share_pct > 101` | frog-memory refuses 101 % itself; the adapter's check is there for values that would wrap, which the tests cover |
| 305, 334 | `memset(&s, 1, …)` of the frog-memory stats | `fm_node_get_stats` and `fm_account_get_stats` build a zeroed record and copy it over `s` |
| 357 (×4) | `<=`/`>=` at the INT32 bounds of cost and visibility | frog-memory accepts only 0 and 1: INT32_MIN and INT32_MAX are refused either way |
| 386 | `sizeof s->jobs[1]` | the same size as `s->jobs[0]` |
| 414 | `memset(&i, 1, …)` of `fm_job_info` | on success `fm_job_begin` writes every field the adapter reads; on failure they are not read |
| 488 | `memset(&f, 1, …)` in `ffm_process_memory` | every field of the result is assigned after it |
| 490 | `memset(&m, 1, …)` in `ffm_process_memory` | on Linux frog-memory copies a zeroed record over `m` (the zero-or-real test would see the bytes on a platform that leaves a field untouched) |
| 167 (×3), 174 | in `ffm_gov_create`: `i <= FFM_GOVS`, `\|\|` for `&&`, `i = 1`, and `if (false)` for "no slot" | 32 slots for frog-memory's 16 governors: a free slot is always found before the end (`<=` never reaches it), `\|\|` only picks another free slot, skipping slot 0 leaves 31, and "no slot" is unreachable |

Not observable from Froglet: the Froglet side is the adapter's only caller, and it never passes or reads these.

| Line | Mutant | Why |
|---|---|---|
| 149 | the placeholder releaser returns 1 | never called: with a dispatcher and a non-zero tag frog-memory only posts the job |
| 303, 332, 411 | `memset(&f, 1, …)` of the node, account and job figures | only on failure do fields keep the memset's bytes, and on failure the Froglet side reads only `status` |
| 446 | `found = 2` | the Froglet side compares `found` with 0 only. The test file cannot call `ffm_event_take` itself: a record it declares is another type than the module's (FLET1856) |

A race the tests cannot reproduce on demand:

| Line | Mutant | Why |
|---|---|---|
| 223, 226 (×4) | in `ffm_govern`, the level put back after `FM_E_BUSY`: never, or with its conditions changed | only reached when another thread's pass is running at that moment; `testAConcurrentPassIsFalseNotAnError` produces thousands of busy passes but cannot tell which level each one should leave. Checked by reading in both reviews |

Undefined behaviour that the tests cannot see without a sanitizer (the package's native build has none):

| Line | Mutant | Why |
|---|---|---|
| 88 | `i <= FFM_GOVS` in `ffm_find_locked` | reads one slot past the table when a handle is unknown; the bytes there never equal a live handle |
| 322, 348 | `ffm_name[FM_NAME_MAX + 1] = 0` | writes a zero one byte past the thread's name buffer. The line is defensive: frog-memory always terminates names within `FM_NAME_MAX` |
