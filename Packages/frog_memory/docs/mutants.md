# Mutation pass of frog_memory

`python3 -I tools/mutate.py --frog <frog> --jobs 2 --report <file>` mutates the Froglet functions of
`frog_memory.flet` named in its `FUNCTIONS` list and every code line of `csrc/ffm.c` (not the text of a trailing `/* comment */`), and runs
`frog_memory_test.flet` against each mutant. frog-memory's own sources (`csrc/fm/`) are mutated in the frog-memory
repository.

## Results

| Run | Code | `frog_memory.flet` | `csrc/ffm.c` | Total |
|---|---|---|---|---|
| 2026-12-04 00:46 | 4f9cedf (19 tests) | 79 / 88 | 74 / 136 | 153 / 224 (68.3 %) |
| 2026-12-05 12:47 | 4f9cedf + 10 tests (29) | 82 / 88 | 101 / 136 | 183 / 224 (81.7 %) |

The 136 adapter mutants of both runs are not the same set: the second run no longer mutates comment text (two
mutants of the first, at lines 70 and 163, changed a number inside a comment) and mutates the `!s` of line 163 instead.

The ten tests added for the second run aim at what the first left alive: arguments beyond 32 bits that the adapter
narrows (2^32 + 50 would become a valid 50), tag 0 for nodes and releasers, handle 0 (the adapter's free slots hold 0),
`ffm_jobs_waiting` for tag 0, the longest name (31 characters) in node, account and event figures, the event ring after a
partial read up to its last slot, a thread taking its jobs from behind another thread's in a full queue, the thread
(-1) of a node reached by handle, and two threads governing at once (a busy pass is `false`, never an error).

## The 41 survivors, one by one

### `frog_memory.flet` (6): equivalent

| Line | Mutant | Why it cannot change behaviour |
|---|---|---|
| 447, 448 | `Int target = 1`, `Int ticket = 1` in `runJobs` | out parameters: `ffm_job_take` writes both before anything reads them |
| 673, 688 | `Int made = 1` in `child`, `account` | out parameters: `ffm_node_create` and `fm_account_create` set them to 0 first, and a failure throws before `made` is used |
| 941 (×2) | `clearReleaser` passes cost 1 or visibility 1 | frog-memory accepts 0 and 1 for both and keeps them only for a releaser; clearing removes the releaser, and the next `setReleaser` sets both again |

### `csrc/ffm.c` (35)

Equivalent: the value is overwritten, or frog-memory refuses the same input itself.

| Line | Mutant | Why |
|---|---|---|
| 123 | `e->size <= sizeof slot->ev` | at equality both branches copy the same size |
| 151, 254 | `fm_gov g = 1`, `fm_node n = 1` | `fm_gov_create` and `fm_node_create` write their out parameter (to 0 first, on failure) |
| 222, 223, 224 (×2) | `v[10]`, last element 1, `i <= 8`, `i < 9` | `v[8]` is a padding element: checking it, or giving it 1, checks a constant within bounds |
| 225 (×2) | `<= INT32_MIN`, `>= INT32_MAX` | frog-memory takes -1, 0 or 1 to 100 (10000 for PSI fields): it refuses INT32_MIN and INT32_MAX itself |
| 227 | `memset(&c, 1, …)` | every field of `fm_pressure_config` is assigned after the memset |
| 246 (×2), 261 (×2) | `soft_pct > 101`, `share_pct > 101` | frog-memory refuses 101 % itself; the adapter's check is there for values that would wrap, which the tests cover |
| 282, 311 | `memset(&s, 1, …)` of the frog-memory stats | `fm_node_get_stats` and `fm_account_get_stats` build a zeroed record and copy it over `s` |
| 334 (×4) | `<=`/`>=` at the INT32 bounds of cost and visibility | frog-memory accepts only 0 and 1: INT32_MIN and INT32_MAX are refused either way |
| 363 | `sizeof s->jobs[1]` | the same size as `s->jobs[0]` |
| 391 | `memset(&i, 1, …)` of `fm_job_info` | on success `fm_job_begin` writes every field the adapter reads; on failure they are not read |
| 465 | `memset(&f, 1, …)` in `ffm_process_memory` | every field of the result is assigned after it |
| 467 | `memset(&m, 1, …)` in `ffm_process_memory` | on Linux frog-memory copies a zeroed record over `m` (the test of zero-or-real figures would see the bytes on a platform that leaves a field untouched) |

Not observable from Froglet: the Froglet side is the adapter's only caller, and it never passes or reads these.

| Line | Mutant | Why |
|---|---|---|
| 138 | the placeholder releaser returns 1 | never called: with a dispatcher and a non-zero tag frog-memory only posts the job |
| 156 (×2) | `i <= FFM_GOVS`, `i < FFM_GOVS \|\| !s` | frog-memory refuses a 17th governor before the adapter looks for a slot, so a free slot is always found among 16; `\|\|` only picks another free slot |
| 163 | `if (false)` for "no slot" | the same: unreachable while frog-memory has 16 governors at most |
| 280, 309, 388 | `memset(&f, 1, …)` of the node, account and job figures | only on failure do fields keep the memset's bytes, and on failure the Froglet side reads only `status` |
| 423 | `found = 2` | the Froglet side compares `found` with 0 only. The test file cannot call `ffm_event_take` itself: a record it declares is another type than the module's (FLET1856) |

Undefined behaviour that the tests cannot see without a sanitizer (the package's native build has none):

| Line | Mutant | Why |
|---|---|---|
| 86 | `i <= FFM_GOVS` in `ffm_find_locked` | reads one slot past the table when a handle is unknown; the bytes there never equal a live handle |
| 299, 325 | `ffm_name[FM_NAME_MAX + 1] = 0` | writes a zero one byte past the thread's name buffer. The line is defensive: frog-memory always terminates names within `FM_NAME_MAX` |
