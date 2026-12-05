/// @file frog_memory.h
/// @brief frog-memory: a soft memory budget shared by the LilyFrame, FrogEngine, Froglet hosts and the games.
///
/// The library keeps a **budget tree** (app → window → page → subsystem, with no depth limit).
/// **Accounts** attached to nodes report their usage, either live (`fm_account_add`, lock-free) or on
/// demand (a `usage()` probe). When a node's usage exceeds its soft limit, or when the system signals memory
/// pressure, the **governor** (`fm_govern`) calls the accounts' **releasers**, from cheapest to most
/// expensive, until usage is back under the soft limit. As a last resort, beyond the hard limit, it stops a node
/// (a page), never the process.
///
/// Rules common to the whole API:
/// - No function aborts the process. Invalid input returns a negative error code.
/// - Handles (`fm_gov`, `fm_node`, `fm_account`) are 64-bit integers carrying a generation: a bogus,
///   destroyed or wrong-type handle is rejected with `FM_E_HANDLE`, without any memory access outside the library.
/// - Sizes are `int64_t` in bytes. A negative size is rejected (`FM_E_INVAL`).
/// - Output structures start with a `size` field that the caller fills with `sizeof`: the library
///   never writes beyond it, which keeps the ABI stable when a structure grows.
/// - Host callbacks are never called with an internal lock held: they may call back into
///   the API (except `fm_govern`, which returns `FM_E_BUSY` during a pass).
///
/// ABI: C11, the platform's default C calling convention, `fm_` prefix. Version: `FM_ABI_VERSION`.
#ifndef FROG_MEMORY_H
#define FROG_MEMORY_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32) && defined(FM_BUILD_SHARED)
#define FM_API __declspec(dllexport)
#elif defined(_WIN32) && defined(FM_USE_SHARED)
#define FM_API __declspec(dllimport)
#elif defined(__GNUC__) && defined(FM_BUILD_SHARED)
#define FM_API __attribute__((visibility("default")))
#else
#define FM_API
#endif

/// ABI version. It is bumped on every incompatible change to a public signature or structure.
#define FM_ABI_VERSION 1u

/// Maximum size of a node or account name, including the terminating zero. A longer name is truncated.
#define FM_NAME_MAX 32

/// Largest size accepted in one call (2^60 bytes). Beyond that: `FM_E_INVAL`.
#define FM_BYTES_MAX ((int64_t)1 << 60)

/// @name Handles
/// Opaque integers. `0` is never a valid handle.
/// @{
typedef uint64_t fm_gov;     ///< A governor: a budget tree and its policy.
typedef uint64_t fm_node;    ///< A node of the tree (app, window, page, subsystem…).
typedef uint64_t fm_account; ///< An account: a memory consumer attached to a node.
/// @}

/// Return codes. `0` and positive values are successes; negative ones are refusals.
typedef enum fm_status {
    FM_OK = 0,              ///< Success.
    FM_PRESSURE = 1,        ///< Success, but the account crossed its threshold: the governor was woken.
    FM_E_INVAL = -1,        ///< Invalid argument (negative or too large size, null pointer, percentage out of range).
    FM_E_HANDLE = -2,       ///< Bogus, destroyed or wrong-type handle.
    FM_E_OVERFLOW = -3,     ///< The counter would overflow: nothing was added.
    FM_E_LIMIT = -4,        ///< `fm_account_try_add`: the hard limit would be exceeded; nothing was added.
    FM_E_BUSY = -5,         ///< A governor pass is already running (or reentrant call).
    FM_E_NOMEM = -6,        ///< The library could not allocate its own memory.
    FM_E_FULL = -7,         ///< No room left: too many governors, nodes or accounts.
    FM_E_UNSUPPORTED = -8,  ///< Not available on this platform.
    FM_E_STATE = -9,        ///< Not possible in the current state (e.g. destroying the root, watcher already running).
    FM_E_OS = -10           ///< The system call failed.
} fm_status;

/// Cost of rebuilding what a releaser gives back.
typedef enum fm_cost {
    FM_COST_CHEAP = 0,      ///< Cheap: a cache that is quick to recompute (glyphs, layouts).
    FM_COST_EXPENSIVE = 1   ///< Expensive: a decode, a download, state that is slow to rebuild.
} fm_cost;

/// What the user would see if the memory were given back.
typedef enum fm_visibility {
    FM_HIDDEN = 0,          ///< Hidden: off screen, background tab, unused level of detail.
    FM_VISIBLE = 1          ///< Visible: on screen; releasing it shows (blur, reload).
} fm_visibility;

/// System memory pressure level.
typedef enum fm_pressure {
    FM_PRESSURE_NONE = 0,     ///< No pressure.
    FM_PRESSURE_LOW = 1,      ///< Low: the governor aims to release 10 % of total usage (default).
    FM_PRESSURE_MODERATE = 2, ///< Moderate: 25 % (default).
    FM_PRESSURE_CRITICAL = 3  ///< Critical: 50 % (default).
} fm_pressure;

/// Value of an `fm_pressure_config` field that turns that rule off.
#define FM_PRESSURE_OFF (-1)

/// How a governor turns system readings into a pressure level, and how much it releases at each level
/// (`fm_gov_set_pressure`). Every field at 0 keeps its default; `FM_PRESSURE_OFF` turns the rule off.
/// Versioned by `size`: fields are only ever added at the end.
/// @since 0.2.0
typedef struct fm_pressure_config {
    uint32_t size;                 ///< `sizeof(fm_pressure_config)`, filled by the caller.
    uint32_t refire_ms;            ///< The OS watcher signals the same level again after this delay (default 5000).
    int32_t release_low_pct;       ///< Share of the root's usage released at `FM_PRESSURE_LOW` (1 to 100; default 10).
    int32_t release_moderate_pct;  ///< At `FM_PRESSURE_MODERATE` (default 25).
    int32_t release_critical_pct;  ///< At `FM_PRESSURE_CRITICAL` (default 50).
    int32_t psi_some_low;          ///< Linux PSI `some avg10`, in hundredths of a percent (1 to 10000), from which
                                   ///< the level is LOW (default 1000: 10 % of the time a task waits for memory).
    int32_t psi_full_moderate;     ///< PSI `full avg10` from which the level is MODERATE (default 500: 5 %).
    int32_t psi_full_critical;     ///< PSI `full avg10` from which the level is CRITICAL (default 2000: 20 %).
    int32_t cgroup_low_pct;        ///< cgroup v2 `memory.current` in % of `memory.high` (else `memory.max`) from
                                   ///< which the level is LOW (1 to 100; default 90).
    int32_t cgroup_moderate_pct;   ///< Same, for MODERATE (default 95).
} fm_pressure_config;

/// Type of an event sent to the black box (`fm_gov_set_events`).
typedef enum fm_event_type {
    FM_EV_SOFT_OVER = 1,    ///< A node crossed its soft limit (upward).
    FM_EV_SOFT_CLEAR = 2,   ///< A node went back under its soft limit.
    FM_EV_HARD_OVER = 3,    ///< A node crossed its hard limit.
    FM_EV_RELEASE = 4,      ///< A releaser gave back `bytes` bytes out of `limit` requested.
    FM_EV_STOP = 5,         ///< Last resort: the node is stopped (its stop callback was requested).
    FM_EV_PRESSURE = 6,     ///< A system pressure of level `level` was taken into account.
    FM_EV_UNDERFLOW = 7,    ///< An account received more `fm_account_sub` than additions (caller bug).
    FM_EV_JOB_LOST = 8,     ///< A job handed to the dispatcher was not run in time; it is dropped.
    FM_EV_NO_DISPATCHER = 9 ///< A thread-bound releaser could not be called: no dispatcher.
} fm_event_type;

/// Limits of a node. A field set to 0 means "no limit of its own"; the node stays bounded by its ancestors.
typedef struct fm_limits {
    uint32_t size;          ///< `sizeof(fm_limits)`, filled by the caller.
    uint32_t soft_pct;      ///< Soft limit, in % of the effective hard limit (1 to 100; 0 = default of 80).
    int64_t hard_bytes;     ///< Own hard limit, in bytes (0 = none).
    uint32_t share_pct;     ///< Share of the parent's effective hard limit, in % (0 = none, 1 to 100).
    uint32_t reserved;      ///< Set to 0.
} fm_limits;

/// Figures of an account, read by `fm_account_get_stats`.
typedef struct fm_account_stats {
    uint32_t size;          ///< `sizeof(fm_account_stats)`, filled by the caller.
    uint32_t thread;        ///< Thread tag of the account (0 = any).
    int64_t usage;          ///< Current usage, in bytes (never negative).
    int64_t peak;           ///< Highest usage observed.
    int64_t released;       ///< Total given back by its releaser.
    int64_t release_calls;  ///< Number of calls to its releaser.
    int64_t underflows;     ///< Subtractions beyond the usage (caller bug, clamped to 0).
    int64_t overflows;      ///< Additions refused due to overflow.
    int64_t refused;        ///< Additions refused by `fm_account_try_add`.
    fm_node node;           ///< Node of the account.
    char name[FM_NAME_MAX]; ///< Name, zero-terminated.
} fm_account_stats;

/// Figures of a node, read by `fm_node_get_stats`.
typedef struct fm_node_stats {
    uint32_t size;          ///< `sizeof(fm_node_stats)`, filled by the caller.
    uint32_t depth;         ///< Depth (root = 0).
    int64_t usage;          ///< Usage of the whole subtree, computed at call time.
    int64_t peak;           ///< Highest usage seen by a governor pass.
    int64_t hard_limit;     ///< Effective hard limit (0 = none).
    int64_t soft_limit;     ///< Effective soft limit (0 = none).
    int64_t soft_overs;     ///< Soft limit crossings.
    int64_t hard_overs;     ///< Hard limit crossings.
    int64_t released;       ///< Bytes given back by the subtree's releasers, because of this node.
    int64_t stops;          ///< Last-resort stops.
    uint32_t accounts;      ///< Directly attached accounts.
    uint32_t children;      ///< Direct child nodes.
    fm_node parent;         ///< Parent (0 for the root).
    char name[FM_NAME_MAX]; ///< Name, zero-terminated.
} fm_node_stats;

/// Event sent to the black box callback. Valid only during the call.
typedef struct fm_event {
    uint32_t size;          ///< The library's `sizeof(fm_event)`.
    uint32_t type;          ///< An `fm_event_type`.
    uint64_t time_ms;       ///< Governor clock (monotonic, or fake in tests).
    fm_node node;           ///< Node concerned (0 if none).
    fm_account account;     ///< Account concerned (0 if none).
    int64_t bytes;          ///< Usage, or bytes given back for `FM_EV_RELEASE`.
    int64_t limit;          ///< Limit crossed, or bytes requested for `FM_EV_RELEASE`.
    int32_t level;          ///< Pressure level for `FM_EV_PRESSURE`.
    uint32_t reserved;      ///< 0.
    const char *name;       ///< Name of the node or account (never null).
} fm_event;

/// A job handed to the host's dispatcher: a call to a releaser or a stop callback on its thread.
/// Passed by value; the host hands it back to `fm_job_run` (or to `fm_job_begin` then `fm_job_end`), only once, on
/// the right thread.
typedef struct fm_job {
    uint64_t target;        ///< Account (releaser) or node (stop).
    uint64_t ticket;        ///< Job number; a stale ticket is ignored.
} fm_job;

/// Process memory, read from the system. A field unknown on the platform is 0.
typedef struct fm_process_memory {
    uint32_t size;          ///< `sizeof(fm_process_memory)`, filled by the caller.
    uint32_t reserved;
    int64_t private_bytes;  ///< Windows: PrivateUsage (private bytes). Linux: Private_Clean + Private_Dirty.
    int64_t working_set;    ///< Windows: WorkingSetSize.
    int64_t peak_working_set; ///< Windows: PeakWorkingSetSize. Linux: VmHWM.
    int64_t rss;            ///< Linux, macOS: resident memory.
    int64_t pss;            ///< Linux: PSS (proportional share of shared pages).
    int64_t footprint;      ///< macOS, iOS: phys_footprint (what Jetsam counts).
} fm_process_memory;

/// @name Host callbacks
/// All receive the `user` pointer given at registration.
/// @{

/// Releaser: gives back at most `max_bytes` bytes and returns what it gave back. It must also reflect the memory
/// given back in its account (`fm_account_sub`, or its probe will see it). Never called reentrantly.
typedef int64_t (*fm_release_fn)(void *user, fm_account account, int64_t max_bytes);
/// Probe: returns the measured usage of the account (JS heap, GPU memory…). Called by `fm_govern`, on its thread.
typedef int64_t (*fm_probe_fn)(void *user, fm_account account);
/// Last-resort stop callback of a node (close the page, show "page stopped: memory").
typedef void (*fm_stop_fn)(void *user, fm_node node, int64_t usage, int64_t hard_limit);
/// Dispatcher: posts `job` to thread `thread`; the host will call `fm_job_run(job)` there (or the two steps,
/// `fm_job_begin` and `fm_job_end`).
/// It may also call it right away if it is already on that thread.
typedef void (*fm_dispatch_fn)(void *user, uint32_t thread, fm_job job);
/// Wake: an account crossed its threshold or pressure arrived; the host must call `fm_govern` soon.
/// Called from any thread, at most once between two passes: it must only post.
typedef void (*fm_wake_fn)(void *user, fm_gov gov);
/// Black box: receives the events, on the pass's thread, with no lock held.
typedef void (*fm_event_fn)(void *user, const fm_event *event);
/// Monotonic clock in milliseconds. For tests: a fake clock. Called with no lock held.
typedef uint64_t (*fm_clock_fn)(void *user);
/// @}

/// ABI version of the loaded library. The host compares it with `FM_ABI_VERSION`.
FM_API uint32_t fm_abi_version(void);
/// Short text (English, static) for a return code.
FM_API const char *fm_status_str(int32_t status);

/// @name Governor
/// @{

/// Creates a governor and its root. `budget_bytes` is the root's hard limit; 0 turns the budget off
/// (accounts still count, nothing is released except under system pressure). At most 16 governors per process.
FM_API int32_t fm_gov_create(int64_t budget_bytes, fm_gov *out);
/// Destroys the governor, its nodes and its accounts; their handles become invalid.
/// No other thread may call the API on this governor during or after the call (host shutdown).
/// Called from a callback run by this governor's OS watcher: `FM_E_STATE`.
/// @threadsafety Not concurrent: last call on this governor.
/// @ownership Frees the tree; handles remain integers, rejected afterwards (`FM_E_HANDLE`).
FM_API int32_t fm_gov_destroy(fm_gov gov);
/// Root of the tree.
FM_API int32_t fm_gov_root(fm_gov gov, fm_node *out);
/// Changes the global budget (hard limit of the root). 0 turns it off.
FM_API int32_t fm_gov_set_budget(fm_gov gov, int64_t budget_bytes);
/// Dispatcher that posts thread-bound releasers and stops (non-zero tag).
/// Without a dispatcher, these calls are skipped (`FM_EV_NO_DISPATCHER`); those for thread 0 are made in place.
FM_API int32_t fm_gov_set_dispatcher(fm_gov gov, fm_dispatch_fn fn, void *user);
/// Wake callback. Without it, system pressure runs `fm_govern` directly on the thread that signals it.
FM_API int32_t fm_gov_set_wake(fm_gov gov, fm_wake_fn fn, void *user);
/// Event callback (black box).
FM_API int32_t fm_gov_set_events(fm_gov gov, fm_event_fn fn, void *user);
/// Clock (tests). A null `fn` restores the system monotonic clock.
FM_API int32_t fm_gov_set_clock(fm_gov gov, fm_clock_fn fn, void *user);
/// Timeouts: `job_timeout_ms` (a job not run is dropped, default 5000) and `stop_grace_ms` (wait for
/// in-flight releases before the last-resort stop, default 1000).
FM_API int32_t fm_gov_set_timeouts(fm_gov gov, uint32_t job_timeout_ms, uint32_t stop_grace_ms);
/// Pressure thresholds and release shares (see `fm_pressure_config`). A null `config` restores every default.
/// The PSI and cgroup thresholds are read by the Linux watcher only; the release shares apply on every platform,
/// whoever calls `fm_os_pressure`. A running watcher picks the new values up at its next reading.
/// @retval FM_E_INVAL `size` too small, or a field out of range.
/// @threadsafety Safe from any thread.
/// @since 0.2.0
FM_API int32_t fm_gov_set_pressure(fm_gov gov, const fm_pressure_config *config);
/// Effective pressure settings: defaults resolved, rules turned off shown as `FM_PRESSURE_OFF`.
/// `out->size` is set by the caller; at most that many bytes are written.
/// @since 0.2.0
FM_API int32_t fm_gov_get_pressure(fm_gov gov, fm_pressure_config *out);
/// One pass: probes, sums, releases in order (hidden, cheap, largest), last-resort
/// stops, new thresholds. Returns `FM_E_BUSY` if a pass is already running.
/// @retval FM_OK       pass done.
/// @retval FM_E_BUSY   a pass is already running (another thread, or a call from a callback).
/// @retval FM_E_HANDLE invalid governor.
/// @retval FM_E_NOMEM  the library could not allocate its pass arrays; nothing is released.
/// @threadsafety Safe from any thread; one pass at a time per governor.
FM_API int32_t fm_govern(fm_gov gov);
/// Signals system pressure. Single entry point: the OS watchers (`fm_os_watch_start`) call it,
/// and so does the mobile host (`onTrimMemory`, `didReceiveMemoryWarning`). Taken into account at the next pass, once.
/// @threadsafety Safe from any thread, including a mobile OS signal handler (not a
/// POSIX signal handler: it takes a lock).
FM_API int32_t fm_os_pressure(fm_gov gov, int32_t level);
/// @}

/// @name Nodes
/// @{

/// Creates a node under `parent`. `limits` may be null (no limit of its own). `thread` is the tag of the thread
/// on which to call its stop callback (0 = any).
FM_API int32_t fm_node_create(fm_node parent, const char *name, const fm_limits *limits, uint32_t thread,
                              fm_node *out);
/// Destroys the node, its descendants and their accounts. The root cannot be destroyed (`FM_E_STATE`).
FM_API int32_t fm_node_destroy(fm_node node);
/// Changes the node's limits.
FM_API int32_t fm_node_set_limits(fm_node node, const fm_limits *limits);
/// Last-resort stop callback, called at most once per hard limit crossing.
FM_API int32_t fm_node_set_stop(fm_node node, fm_stop_fn fn, void *user);
/// Figures of the node.
FM_API int32_t fm_node_get_stats(fm_node node, fm_node_stats *out);
/// @}

/// @name Accounts
/// @{

/// Creates an account under `node`. `thread` is the tag of the owning thread, on which to call its releaser
/// (0 = any).
FM_API int32_t fm_account_create(fm_node node, const char *name, uint32_t thread, fm_account *out);
/// Destroys the account; its usage leaves the tree.
FM_API int32_t fm_account_destroy(fm_account account);
/// Adds `bytes` to the usage. No lock, no allocation: one atomic addition and two reads.
/// Returns `FM_PRESSURE` when the account crosses its threshold (the governor is woken).
/// @retval FM_OK          added.
/// @retval FM_PRESSURE    added; threshold crossed, governor woken.
/// @retval FM_E_HANDLE    invalid handle; nothing is changed.
/// @retval FM_E_INVAL     `bytes` < 0 or > `FM_BYTES_MAX`.
/// @retval FM_E_OVERFLOW  usage would exceed 2^62; nothing is added.
/// @threadsafety Safe from any thread, lock-free. Concurrent with `fm_account_destroy` of the same account:
/// the addition may be lost, never an invalid access.
/// @since 0.1.0
FM_API int32_t fm_account_add(fm_account account, int64_t bytes);
/// Subtracts `bytes` from the usage. A subtraction beyond the usage is counted (`underflows`) and the usage read
/// stays ≥ 0.
/// @threadsafety Safe from any thread, lock-free.
FM_API int32_t fm_account_sub(fm_account account, int64_t bytes);
/// Adds `bytes` only if the account's share of the hard limit allows it; otherwise `FM_E_LIMIT`, nothing is added,
/// and the governor is woken. For a consumer that can refuse (an image too large, with its reason).
/// @threadsafety Safe from any thread, lock-free (compare-exchange loop).
FM_API int32_t fm_account_try_add(fm_account account, int64_t bytes);
/// Sets the usage to `bytes` (the owner measured it itself).
FM_API int32_t fm_account_set(fm_account account, int64_t bytes);
/// Usage probe, called at every pass; it replaces the account's usage. A null `fn` removes it.
FM_API int32_t fm_account_set_probe(fm_account account, fm_probe_fn fn, void *user);
/// Releaser of the account, with its cost and visibility. A null `fn` removes it.
FM_API int32_t fm_account_set_releaser(fm_account account, fm_release_fn fn, void *user, int32_t cost,
                                       int32_t visibility);
/// Figures of the account.
FM_API int32_t fm_account_get_stats(fm_account account, fm_account_stats *out);
/// @}

/// Runs a job posted by the dispatcher, on the current thread. A stale ticket (account destroyed, job
/// dropped, already run) returns `FM_E_HANDLE` without calling anything.
/// @threadsafety Call on the thread the dispatcher received (`thread`), once.
FM_API int32_t fm_job_run(fm_job job);

/// Kind of a job, in `fm_job_info`.
typedef enum fm_job_kind {
    FM_JOB_RELEASE = 1, ///< Give back at most `max_bytes` from account `target`, then `fm_job_end`.
    FM_JOB_STOP = 2     ///< Last resort for node `target` (usage `usage` over `hard_limit`).
} fm_job_kind;

/// What a job asks, for a host that runs the work itself (`fm_job_begin`).
typedef struct fm_job_info {
    uint32_t size;          ///< `sizeof(fm_job_info)`, filled by the caller.
    uint32_t kind;          ///< An `fm_job_kind`.
    uint64_t target;        ///< The account (release) or the node (stop).
    fm_node node;           ///< Release: the node whose overrun asked for it. Stop: the node.
    int64_t max_bytes;      ///< Release: the bytes asked for. Stop: 0.
    int64_t usage;          ///< Release: the account's usage at begin. Stop: the node's usage.
    int64_t hard_limit;     ///< Stop: the hard limit crossed. Release: 0.
} fm_job_info;

/// First half of `fm_job_run`, for a host that cannot hand a C function to the library (a language without C
/// callbacks): takes the job and says what it asks, without calling the registered callback. For a release, the
/// host gives memory back (and updates the account), then calls `fm_job_end` with what it gave back; until then
/// the account is not asked again, unless the job expires: a release not ended within the job timeout
/// (`fm_gov_set_timeouts`) of its begin is lost (`FM_EV_JOB_LOST`) and a late `fm_job_end` returns `FM_E_HANDLE`.
/// A stop is over once begun. A stale job returns `FM_E_HANDLE`.
/// @threadsafety Call on the thread the dispatcher received (`thread`), once.
FM_API int32_t fm_job_begin(fm_job job, fm_job_info *info);

/// Second half of `fm_job_run`: `released` bytes came back (negative counts as 0, more than the usage at begin
/// as that usage; a larger drop of the account counts instead). Emits `FM_EV_RELEASE` and wakes the governor.
/// `FM_OK` for any node handle (a stop has nothing to count; the handle is not checked); `FM_E_HANDLE` if the
/// account was destroyed (the governor is woken all the same) or the job was not begun, has expired, or was ended.
/// @threadsafety Call on the thread that called `fm_job_begin`, once.
FM_API int32_t fm_job_end(fm_job job, int64_t released);

/// @name System
/// @{

/// Starts the OS pressure watcher for this governor: `CreateMemoryResourceNotification` (Windows), PSI and
/// cgroup v2 (Linux), `dispatch_source` (macOS). Android and iOS: the host calls `fm_os_pressure` itself
/// (`FM_E_UNSUPPORTED`). `period_ms`: polling period on Linux (0 = 1000).
FM_API int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms);
/// Stops the watcher. No effect if it is not running. From a callback run by the watcher itself:
/// `FM_E_STATE` (it cannot wait for itself).
FM_API int32_t fm_os_watch_stop(fm_gov gov);
/// Reads the memory of the current process.
FM_API int32_t fm_process_memory_read(fm_process_memory *out);
/// Benchmarks only: sets a hard limit on the current process, so that a benchmark fails on a memory
/// regression. Windows: Job Object `JOB_OBJECT_LIMIT_PROCESS_MEMORY`. Linux: `setrlimit(RLIMIT_DATA)`, or
/// `memory.max` of the current cgroup if `FM_BENCH_CGROUP` is in `flags` and the cgroup is delegated.
FM_API int32_t fm_bench_hard_limit(int64_t bytes, uint32_t flags);
/// Flag for `fm_bench_hard_limit`: use cgroup v2 rather than `setrlimit`.
#define FM_BENCH_CGROUP 1u
/// @}

/// @name Configuration
/// @{

/// Origin of the budget found by `fm_config_budget`.
typedef enum fm_config_source {
    FM_SRC_NONE = 0,    ///< No setting: budget off.
    FM_SRC_ARGV = 1,    ///< `--memory-budget N` or `--memory-budget=N`.
    FM_SRC_ENV = 2,     ///< `FROG_MEMORY_BUDGET_MB`.
    FM_SRC_SAVED = 3    ///< Setting saved by the host.
} fm_config_source;

/// Reads the budget, in whole MiB, in this order: command line, `FROG_MEMORY_BUDGET_MB`, saved setting
/// (`saved`, a string, may be null). `0` turns it off. A malformed value is rejected (`FM_E_INVAL`) and leaves
/// `*out_bytes` at 0: the host reports it and continues without a budget. `argv` may be null if `argc` is 0.
FM_API int32_t fm_config_budget(int argc, const char *const *argv, const char *saved, int64_t *out_bytes,
                                int32_t *out_source);
/// @}

#ifdef __cplusplus
}
#endif

#endif /* FROG_MEMORY_H */
