/* Private to fletllvm-lib.c. A library may be destroyed and restarted, even
 * from a pressure callback on the old call's stack. No worker may still
 * use the module's types, the parent's futures or the image after shutdown. */
#if defined(_WIN32)
typedef HANDLE FletLibThread;
static bool fletllvm_thread_begin(FletLibThread *thread, LPTHREAD_START_ROUTINE run, void *arg) {
    *thread = CreateThread(NULL, FROGLET_WORKER_STACK_BYTES, run, arg, STACK_SIZE_PARAM_IS_A_RESERVATION, NULL);
    return *thread != NULL;
}
static void fletllvm_thread_join(FletLibThread thread) {
    if (WaitForSingleObject(thread, INFINITE) != WAIT_OBJECT_0)
        abort();
    CloseHandle(thread);
}
#else
typedef pthread_t FletLibThread;
static bool fletllvm_thread_begin(FletLibThread *thread, void *(*run)(void *), void *arg) {
    pthread_attr_t attributes;
    if (pthread_attr_init(&attributes) != 0)
        return false;
    pthread_attr_setstacksize(&attributes, FROGLET_WORKER_STACK_BYTES);
    bool started = pthread_create(thread, &attributes, run, arg) == 0;
    pthread_attr_destroy(&attributes);
    return started;
}
static void fletllvm_thread_join(FletLibThread thread) {
    if (pthread_join(thread, NULL) != 0)
        abort();
}
#endif

typedef struct FletLibChild {
    FletLibThread thread;
    FrogletWorkerShared *start;
    FrogletInbox *inbox;
    struct FletLibChild *parent;
    size_t owners; /* this thread and its immediate children */
    struct FletLibChild *next, *previous;
    FrogletLock *lock;
    FrogletCond *signal;
} FletLibChild;

static FROGLET_RT_TLS FletLibChild *fletllvm_crew_self;
static FrogletLock fletllvm_crew_lock = FROGLET_LOCK_STATIC;
static FrogletCond fletllvm_crew_empty;
static bool fletllvm_crew_has_last;
static FletLibThread fletllvm_crew_last;
static FletLibChild *fletllvm_crew;
static _Atomic bool fletllvm_crew_closing;

/* A parent failing before its children leaves no reader for later end
 * notifications. The last of the parent and its children owns the inbox
 * here. Native cancellation and drain already disposed of all futures. */
static void fletllvm_crew_drop(FletLibChild *child) {
    if (child == NULL || --child->owners != 0)
        return;
    FrogletInbox *inbox = child->inbox;
    while (inbox->first != NULL) {
        FrogletWaiter *ended = inbox->first;
        if (ended->kind != FROGLET_WAIT_CHILD_ENDED)
            abort();
        inbox->first = ended->next;
        froglet_inbox_release(ended->inbox);
        free(ended);
    }
    froglet_inbox_release(inbox);
    free(child);
}

#if defined(_WIN32)
static DWORD WINAPI fletllvm_crew_run(LPVOID arg) {
#else
static void *fletllvm_crew_run(void *arg) {
#endif
    FletLibChild *child = (FletLibChild *)arg;
    fletllvm_crew_self = child;
    froglet_worker_main(child->start);
    fletllvm_crew_self = NULL;

    /* Each finishing thread joins its predecessor in completion order.
     * The library joins the last one. Never wait with the lock held. */
    froglet_lock(&fletllvm_crew_lock);
    if (child->previous == NULL)
        fletllvm_crew = child->next;
    else
        child->previous->next = child->next;
    if (child->next != NULL)
        child->next->previous = child->previous;
    bool join = fletllvm_crew_has_last;
    FletLibThread last = fletllvm_crew_last;
    fletllvm_crew_last = child->thread;
    fletllvm_crew_has_last = true;
    fletllvm_crew_drop(child->parent);
    fletllvm_crew_drop(child);
    if (fletllvm_crew == NULL && atomic_load(&fletllvm_crew_closing))
        froglet_cond_broadcast(&fletllvm_crew_empty);
    froglet_unlock(&fletllvm_crew_lock);
    if (join)
        fletllvm_thread_join(last);
    return 0;
}

/* A synchronous caller may spawn and join indefinitely without ever
 * settling futures. Retire only child notifications: all completions and
 * their relative order belong to the normal dispatcher. */
static void fletllvm_crew_retire(FrogletInbox *inbox) {
    FrogletWaiter *discard = NULL;
    froglet_lock(&inbox->lock);
    FrogletWaiter **at = &inbox->first;
    inbox->last = NULL;
    while (*at != NULL) {
        FrogletWaiter *event = *at;
        if (event->kind != FROGLET_WAIT_CHILD_ENDED) {
            inbox->last = event;
            at = &event->next;
            continue;
        }
        *at = event->next;
        event->next = discard;
        discard = event;
        inbox->count--;
        froglet_pending_external--;
    }
    froglet_unlock(&inbox->lock);
    while (discard != NULL) {
        FrogletWaiter *next = discard->next;
        froglet_inbox_release(discard->inbox);
        free(discard);
        discard = next;
    }
}

/* During synchronous calls the host never enters a family wait. Retire
 * closed channels and those whose only owner is the family's idle list.
 * The family already uses this lock order when registering a channel. */
static void fletllvm_crew_trim_idle(void) {
    FrogletChannelShared *local[32], **retired = local;
    size_t room = sizeof local / sizeof *local, count = 0;
    froglet_lock(&froglet_family.lock);
    size_t kept = 0;
    for (size_t i = 0; i < froglet_family.idle_count; i++) {
        FrogletChannelShared *channel = froglet_family.idle[i];
        froglet_lock(&channel->lock);
        bool unused = channel->closed || channel->references == 1;
        froglet_unlock(&channel->lock);
        if (unused && count == room && retired == local) {
            size_t need = froglet_family.idle_count - i + count;
            FrogletChannelShared **more = (FrogletChannelShared **)malloc(need * sizeof *more);
            if (more != NULL) {
                memcpy(more, local, sizeof local);
                retired = more;
                room = need;
            } else {
                /* Leave the rest in order for the next trim or shutdown. */
                size_t rest = froglet_family.idle_count - i;
                memmove(froglet_family.idle + kept, froglet_family.idle + i, rest * sizeof *retired);
                kept += rest;
                break;
            }
        }
        if (unused)
            retired[count++] = channel;
        else
            froglet_family.idle[kept++] = channel;
    }
    froglet_family.idle_count = kept;
    froglet_unlock(&froglet_family.lock);
    /* Each removed entry still owns its family reference. Destroying a
     * parcel can release other channels and workers and take their locks. */
    for (size_t i = 0; i < count; ++i)
        froglet_channel_shared_release(retired[i]);
    if (retired != local)
        free(retired);
}

static bool fletllvm_crew_start(FrogletWorkerShared *worker) {
    fletllvm_crew_retire(worker->parent);
    fletllvm_crew_trim_idle();
    FletLibChild *child = (FletLibChild *)calloc(1, sizeof *child);
    if (child != NULL) {
        child->start = worker;
        child->parent = fletllvm_crew_self;
        child->inbox = worker->inbox;
        child->owners = 1;
        froglet_inbox_retain(child->inbox);
        froglet_lock(&fletllvm_crew_lock);
        if (!atomic_load(&fletllvm_crew_closing) &&
                fletllvm_thread_begin(&child->thread, fletllvm_crew_run, child)) {
            if (child->parent != NULL)
                child->parent->owners++;
            child->next = fletllvm_crew;
            if (child->next != NULL)
                child->next->previous = child;
            fletllvm_crew = child;
            froglet_unlock(&fletllvm_crew_lock);
            return true;
        }
        froglet_unlock(&fletllvm_crew_lock);
        froglet_inbox_release(child->inbox);
        free(child);
    }
    /* The failed native spawn drops the start buffer but there is no
     * worker to release the handles that were copied into it. */
    froglet_start_release_handles(&worker->start, worker->argument_count);
    return false;
}

/* Publish the target before acquiring its lock; remove it only after
 * unlocking. Shutdown takes the locks in that order. The receiver keeps
 * the target alive until the call returns. */
static void fletllvm_crew_enter(FrogletLock *lock, FrogletCond *signal) {
    froglet_lock(&fletllvm_crew_lock);
    fletllvm_crew_self->lock = lock;
    fletllvm_crew_self->signal = signal;
    froglet_unlock(&fletllvm_crew_lock);
    froglet_lock(lock);
}
static void fletllvm_crew_leave(FrogletLock *lock) {
    froglet_unlock(lock);
    froglet_lock(&fletllvm_crew_lock);
    fletllvm_crew_self->lock = NULL;
    fletllvm_crew_self->signal = NULL;
    froglet_unlock(&fletllvm_crew_lock);
}

static void fletllvm_crew_timer(double seconds) {
    if (!atomic_load(&fletllvm_crew_closing))
        froglet_workers_wait(seconds);
    if (atomic_load(&fletllvm_crew_closing))
        froglet_workers_note_failure(&(FrogletStatus){ "WorkerError", "The library is shutting down." });
}

static FrogletClosure *fletllvm_crew_callback(FrogletValue callback, int32_t count, FrogletStatus *status) {
    if (fletllvm_crew_self != NULL && atomic_load(&fletllvm_crew_closing)) {
        froglet_fail(status, "WorkerError", "The library is shutting down.");
        return NULL;
    }
    return froglet_function_target(callback, count, status);
}

/* The caller owns a worker reference. Once ended, its result bytes are
 * immutable. Retaining a handle while decoding may lock this very worker
 * or another worker joining it. Only the ownership decision needs a lock.
 * A thread's inbox address can be recycled before a later join. Use a
 * unique token for the identity comparison, never as an inbox address. */
static FrogletValue fletllvm_crew_result(FrogletWorkerShared *worker, FrogletStatus *status) {
    static _Atomic uintptr_t serial;
    static FROGLET_RT_TLS uintptr_t identity;
    if (worker->failed)
        return froglet_worker_take_result(worker, status);
    if (!worker->result_shareable) {
        if (identity == 0)
            identity = atomic_fetch_add_explicit(&serial, 1, memory_order_relaxed) + 1;
        froglet_lock(&worker->lock);
        bool taken = worker->result_owner != NULL && worker->result_owner != (FrogletInbox *)identity;
        if (!taken)
            worker->result_owner = (FrogletInbox *)identity;
        froglet_unlock(&worker->lock);
        if (taken) {
            snprintf(froglet_worker_message, sizeof froglet_worker_message,
                "Worker #%lld returned a mutable value, and another runtime already took it: a mutable value has one "
                "owner. Join the worker from one runtime, or return an immutable value (a record, a PersistentList) "
                "that every joiner can share.", (long long)worker->number);
            froglet_fail(status, "FLET2044", froglet_keep_text(froglet_worker_message));
            return froglet_null();
        }
    }
    if (worker->result.length == 0)
        return froglet_null();
    FrogletReader reader = { worker->result.bytes, worker->result.bytes + worker->result.length, NULL, 0, 0 };
    FrogletValue result = froglet_read_value(&reader, status);
    froglet_reader_end(&reader);
    return result;
}

static FrogletValue fletllvm_crew_join(FrogletValue receiver, FrogletStatus *status) {
    if (fletllvm_crew_self == NULL)
        return froglet_worker_join_blocking(receiver, status);
    FrogletWorkerShared *worker = froglet_as_worker(receiver, status);
    if (worker == NULL)
        return froglet_null();
    if (worker == froglet_running_as)
        return froglet_worker_join_blocking(receiver, status);
    fletllvm_crew_enter(&worker->lock, &worker->ended_signal);
    worker->observed = true;
    while (!worker->ended && !atomic_load(&fletllvm_crew_closing))
        froglet_cond_wait(&worker->ended_signal, &worker->lock);
    bool ended = worker->ended;
    fletllvm_crew_leave(&worker->lock);
    if (ended)
        return fletllvm_crew_result(worker, status);
    froglet_fail(status, "WorkerError", froglet_keep_text("The library is shutting down."));
    return froglet_null();
}

/* Remove only this blocking wait. Never discard a parcel under a channel
 * lock: it can contain a handle to the same channel or to another waiter. */
static bool fletllvm_crew_wait(FrogletChannelShared *channel, FrogletWaiter *waiter) {
    while (!waiter->done && !atomic_load(&fletllvm_crew_closing))
        froglet_cond_wait(&channel->changed, &channel->lock);
    if (waiter->done)
        return waiter->outcome == FROGLET_OUTCOME_DONE;
    bool removed = waiter->kind == FROGLET_WAIT_SEND
        ? froglet_queue_remove(&channel->senders, &channel->senders_last, waiter)
        : froglet_queue_remove(&channel->receivers, &channel->receivers_last, waiter);
    if (!removed)
        abort();
    return false;
}

/* Refuse every waiter before another receiver can take a buffered item
 * and admit a sender. Move parcels out before waking their owners. If
 * scratch space runs out, the sender or its inbox still owns the parcel
 * and releases it after waking. Neither path drops handles under lock. */
static void fletllvm_crew_close(FrogletChannelShared *channel) {
    FrogletParcel local[8], *parcels = local;
    size_t count = 0, room = sizeof local / sizeof *local;
    froglet_lock(&channel->lock);
    channel->closed = true;
    FrogletWaiter *waiter;
    while ((waiter = froglet_queue_take(&channel->receivers, &channel->receivers_last)) != NULL)
        froglet_waiter_fire(waiter, FROGLET_OUTCOME_REFUSED, &channel->changed);
    while ((waiter = froglet_queue_take(&channel->senders, &channel->senders_last)) != NULL) {
        if (count == room && parcels == local) {
            size_t need = room + 1;
            for (FrogletWaiter *next = channel->senders; next != NULL; next = next->next)
                need++;
            FrogletParcel *more = (FrogletParcel *)calloc(need, sizeof *more);
            if (more != NULL) {
                memcpy(more, local, sizeof local);
                parcels = more;
                room = need;
            } else {
                room = 0;
            }
        }
        if (count < room) {
            parcels[count++] = waiter->parcel;
            waiter->parcel = (FrogletParcel){0};
        }
        froglet_waiter_fire(waiter, FROGLET_OUTCOME_REFUSED, &channel->changed);
    }
    froglet_unlock(&channel->lock);
    for (size_t i = 0; i < count; i++)
        froglet_parcel_discard(&parcels[i]);
    if (parcels != local)
        free(parcels);
}

static void fletllvm_crew_send(FrogletValue receiver, FrogletValue value, int64_t flags, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(receiver, status);
    FrogletParcel parcel = {0};
    if (channel == NULL || !froglet_channel_parcel(value, flags, &parcel, status))
        return;
    FrogletWaiter waiter = { .kind = FROGLET_WAIT_SEND };
    if (fletllvm_crew_self == NULL)
        froglet_lock(&channel->lock);
    else
        fletllvm_crew_enter(&channel->lock, &channel->changed);
    int outcome = froglet_channel_offer(channel, &parcel, &waiter);
    if (outcome == FROGLET_SEND_WAITING)
        outcome = fletllvm_crew_wait(channel, &waiter) ? FROGLET_SENT : FROGLET_SEND_CLOSED;
    if (fletllvm_crew_self == NULL)
        froglet_unlock(&channel->lock);
    else
        fletllvm_crew_leave(&channel->lock);
    froglet_parcel_discard(&parcel);
    froglet_parcel_discard(&waiter.parcel);
    if (outcome == FROGLET_SEND_CLOSED)
        froglet_fail(status, "ChannelClosed", froglet_keep_text("This WorkerChannel is closed."));
    else if (outcome == FROGLET_SEND_FAILED)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel could not grow.");
}

static FrogletValue fletllvm_crew_receive(FrogletValue receiver, FrogletStatus *status) {
    if (fletllvm_crew_self == NULL)
        return froglet_channel_receive_blocking(receiver, status);
    FrogletChannelShared *channel = froglet_as_channel(receiver, status);
    if (channel == NULL)
        return froglet_null();
    FrogletWaiter waiter = { .kind = FROGLET_WAIT_RECEIVE };
    bool received = false;
    fletllvm_crew_enter(&channel->lock, &channel->changed);
    if (channel->count > 0) {
        froglet_channel_pop(channel, &waiter.parcel);
        froglet_channel_admit(channel);
        received = true;
    } else if (!channel->closed) {
        froglet_queue_add(&channel->receivers, &channel->receivers_last, &waiter);
        received = fletllvm_crew_wait(channel, &waiter);
    }
    fletllvm_crew_leave(&channel->lock);
    if (received)
        return froglet_parcel_take(&waiter.parcel, status);
    froglet_fail(status, "ChannelClosed", froglet_keep_text("This WorkerChannel is closed and empty."));
    return froglet_null();
}

static void fletllvm_crew_stop(void) {
    froglet_cond_init(&fletllvm_crew_empty);
    froglet_lock(&fletllvm_crew_lock);
    atomic_store(&fletllvm_crew_closing, true);
    /* New spawns can no longer succeed. Wake both sorts of blocking
     * calls, and interrupt timers even if family registration failed. */
    for (FletLibChild *child = fletllvm_crew; child != NULL; child = child->next) {
        if (child->lock != NULL) {
            froglet_lock(child->lock);
            froglet_cond_broadcast(child->signal);
            froglet_unlock(child->lock);
        }
        froglet_lock(&child->inbox->lock);
        child->inbox->deadlocked = true;
        froglet_cond_broadcast(&child->inbox->wake);
        froglet_unlock(&child->inbox->lock);
    }
    froglet_unlock(&fletllvm_crew_lock);
    froglet_lock(&froglet_family.lock);
    froglet_family.deadlocked = true;
    froglet_unlock(&froglet_family.lock);
    froglet_lock(&fletllvm_crew_lock);
    while (fletllvm_crew != NULL)
        froglet_cond_wait(&fletllvm_crew_empty, &fletllvm_crew_lock);
    froglet_unlock(&fletllvm_crew_lock);
    if (fletllvm_crew_has_last) {
        fletllvm_thread_join(fletllvm_crew_last);
        fletllvm_crew_has_last = false;
    }
    froglet_cond_destroy(&fletllvm_crew_empty);

    /* The library thread can be reused by the next create. Discard its
     * pending operations now, with the old definitions and world intact. */
    froglet_workers_cancel();
    froglet_inbox_drain();
    for (size_t i = 0; i < froglet_spawned_count; i++)
        froglet_worker_shared_release(froglet_spawned[i]);
    free(froglet_spawned);
    froglet_spawned = NULL;
    froglet_spawned_count = froglet_spawned_capacity = 0;
    froglet_pending_external = 0;
    if (froglet_in_family)
        froglet_family_leave(froglet_inbox_now);
    froglet_in_family = false;
    froglet_inbox_release(froglet_inbox_now);
    froglet_inbox_now = NULL;
    for (size_t i = 0; i < froglet_family.idle_count; i++)
        froglet_channel_shared_release(froglet_family.idle[i]);
    free(froglet_family.idle);
    froglet_family.idle = NULL;
    froglet_family.idle_count = froglet_family.idle_capacity = 0;
    if (froglet_family.count != 0 || froglet_family.blocked != 0)
        abort();
    free(froglet_family.members);
    froglet_family.members = NULL;
    froglet_family.capacity = 0;
    froglet_family.deadlocked = false;
    froglet_family.next_number = 0;
    froglet_taken_failure = FROGLET_OK;
    froglet_taken_site = froglet_continuation_site = -1;
    froglet_workers_program(NULL);
}
