/* ==== std.workers natively (FROGLET_SPEC.md §10.6) ===================================================
 *
 * froglet-rt-workers.h, spliced into froglet-rt.h. A worker is an OS thread running a runtime of its own: with
 * FROGLET_RT_WORKERS the cell pool, the collector, the counters, the futures queue and the program's globals are
 * per thread (FROGLET_RT_TLS), so a worker shares no mutable memory with any other thread and no reference count
 * is ever touched by two threads.
 *
 * What crosses between two runtimes — a spawn's arguments, the statics a worker starts with, a value sent on a
 * WorkerChannel, a worker's result — is written by the sender into a parcel, plain bytes with no Froglet value in
 * them, and read back by the receiver into its own heap, on its own thread. Copy and move are both that copy (the
 * compiler has made the sender's variable dead after a move). A function value crosses as its definition and its
 * captured cells, since every thread runs the same compiled program.
 *
 * Worker and WorkerChannel handles live outside every heap, each with a lock and a count; a runtime refers to one
 * through a counted proxy object of its own. A runtime waiting in its settle loop for what another thread will do
 * — a worker's end, a channel's value — sleeps on its inbox, into which the other thread posts the completion.
 * ===================================================================================================== */

/* cpuCount(): the logical cores of this machine. Needs no worker. */
FROGLET_RT_API int64_t froglet_cpu_count(void);

#ifdef FROGLET_RT_WORKERS

/* Bytes that hold a value between two runtimes: no pointer in them refers to a heap. */
typedef struct FrogletParcel {
    unsigned char *bytes;
    size_t length;
    size_t capacity;
} FrogletParcel;

/*
 * What a worker's thread needs from the program it runs, registered by the program's entry point: the unit's
 * own start (the Result variants its Futures are made of), the statics a worker may read, written into a parcel
 * by froglet_parcel_put_global and set back by index, and the release of every global as the worker ends.
 */
typedef struct FrogletWorkerProgram {
    void (*start)(void);
    void (*export_globals)(FrogletParcel *parcel);
    void (*import_global)(int32_t index, FrogletValue value, FrogletStatus *status);
    void (*release)(void);
} FrogletWorkerProgram;

FROGLET_RT_API void froglet_workers_program(const FrogletWorkerProgram *program);
/* Writes global `index` when its value can be shared between runtimes; leaves the parcel unchanged when not. */
FROGLET_RT_API void froglet_parcel_put_global(FrogletParcel *parcel, int32_t index, FrogletValue value);

/* The runtime's classes of the three handles a program sees. */
FROGLET_RT_DATA const FrogletClassDef froglet_worker_class;
FROGLET_RT_DATA const FrogletClassDef froglet_channel_class;
FROGLET_RT_DATA const FrogletClassDef froglet_worker_step_class;
FROGLET_RT_DATA const FrogletClassSet froglet_worker_class_set;
FROGLET_RT_DATA const FrogletClassSet froglet_channel_class_set;
FROGLET_RT_DATA const FrogletClassSet froglet_worker_step_class_set;

/* Worker.spawn(entry, affinity, moved mask, trusted mask, [arguments]): every value borrowed. */
FROGLET_RT_API FrogletValue froglet_worker_spawn(FrogletValue entry, FrogletValue affinity, int64_t moved,
    int64_t trusted, FrogletValue arguments, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_worker_join(FrogletValue worker, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_worker_join_blocking(FrogletValue worker, FrogletStatus *status);
FROGLET_RT_API bool froglet_worker_is_running(FrogletValue worker, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_worker_placement(FrogletValue worker, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_worker_tier(FrogletValue worker, FrogletStatus *status);

/* WorkerChannel<T>(capacity:), 0 for no bound. */
FROGLET_RT_API FrogletValue froglet_channel_new(int64_t capacity, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_channel_new_idle(int64_t capacity, bool close_when_idle, FrogletStatus *status);
/* send and sendBlocking take the compiler's flags: bit 0 the value was written `move x`, bit 1 its contents are
   proved shareable. */
FROGLET_RT_API FrogletValue froglet_channel_send(FrogletValue channel, FrogletValue value, int64_t flags,
    FrogletStatus *status);
FROGLET_RT_API bool froglet_channel_try_send(FrogletValue channel, FrogletValue value, FrogletStatus *status);
FROGLET_RT_API void froglet_channel_send_blocking(FrogletValue channel, FrogletValue value, int64_t flags,
    FrogletStatus *status);
/* receive() (for_await false) or next(), what `for await` reads (true): a Future. */
FROGLET_RT_API FrogletValue froglet_channel_receive(FrogletValue channel, bool for_await, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_channel_receive_blocking(FrogletValue channel, FrogletStatus *status);
FROGLET_RT_API void froglet_channel_close(FrogletValue channel, FrogletStatus *status);
FROGLET_RT_API bool froglet_channel_is_closed(FrogletValue channel, FrogletStatus *status);
FROGLET_RT_API int64_t froglet_channel_size(FrogletValue channel, FrogletStatus *status);

/* A WorkerStep's `value` (counted) and `done`. */
FROGLET_RT_API FrogletValue froglet_worker_step_value(FrogletValue step, FrogletStatus *status);
FROGLET_RT_API bool froglet_worker_step_done(FrogletValue step, FrogletStatus *status);

/* A program's settle loop with workers: waits for posted completions too, and finds a deadlock (FLET2042). */
FROGLET_RT_API void froglet_workers_settle(FrogletStatus *status);
/* A proxy dying: froglet-rt.c's release of an object calls it for the runtime's classes. */
FROGLET_RT_API void froglet_workers_object_dead(FrogletObject *object);

#endif /* FROGLET_RT_WORKERS */

/* ==== end of std.workers ================================================================================ */
