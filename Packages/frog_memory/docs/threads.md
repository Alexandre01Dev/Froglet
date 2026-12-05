# Threads: where releasers and stops run

A releaser or a stop is a Froglet function. A Froglet function belongs to one runtime, and a runtime to one
thread at a time: the main program's, or a worker's (`Worker.spawn`, an OS thread with a runtime of its own). So
frog_memory never calls one from the C library's side. This page says how the calls reach the right thread, and
what a program must do for them to run.

## The dispatcher model

frog-memory has one way to call a host function on a given thread: the **dispatcher**. Every account and node
carries a *thread tag*; when a pass needs an account's releaser or a node's stop, it does not call it, it posts a
**job** to the dispatcher with the tag, and the host runs the job on that thread. Tag 0 means "any thread": such a
call is made in place, on the thread that runs the pass. The contract with Froglet worlds
(frog-memory's `docs/FROGLET-CONTRACT.md`) uses the same model: the world's trim runs on the world's thread,
between two calls into the world.

In this package:

1. `csrc/ffm.c` is the dispatcher: it puts each job in its governor's queue, with its tag.
2. Each `Governor` object is **one thread's view**, with a tag: `Governor(budget)` is tag 1 unless you give another,
   `Governor.attach(handle, 2)` is tag 2. Nodes and accounts made through a view get its tag, and their
   releasers and stops are registered in that view.
3. `view.runJobs()` takes the jobs of its own tag only, oldest first, and runs each one in two steps:
   `fm_job_begin` (what does it ask?), the Froglet function, `fm_job_end` (what came back). `tick()` is a pass
   when one was asked for, then `runJobs()`.
4. Tag 0 is refused for anything that has a releaser or a stop (`Governor(…, thread: 0)` throws, the root has no
   stop), so nothing is ever called in place.

```text
 any thread                     the C library                       the view's thread (tag 2)
 account.add(…)  ── threshold ─► wake flag (ffm_gov_woken)
 gov.tick() ─────────────────►  pass: posts job (tag 2, ticket) ─►  queue of the governor
                                                                     view.runJobs():
                                                                       ffm_job_take(tag 2)
                                                                       fm_job_begin → asks 100 bytes
                                                                       your releaser(100) → 100
                                                                       fm_job_end(100) → counted, event
```

## Rules

- **Register on the owner's thread.** `setReleaser` and `setStop` throw when the view's tag is not the account's
  or the node's: a job for tag 2 is only run by a view of tag 2, so a function registered elsewhere would never
  run. An account reached by handle (`gov.account(handle)`) knows its tag; a node reached by handle does not
  (frog-memory's node figures do not carry it), so it cannot take a stop: register stops on the `Node` that
  `child` returned.
- **Drain regularly.** A job not run within the job timeout (5 s by default, `setTimeouts`) is dropped and reported
  as `EventKind.JobLost`; the next pass asks again if memory is still tight. Call `tick()` once per frame, or per
  turn of the worker's loop.
- **Any thread may add, subtract, signal.** The counters are frog-memory's lock-free atomics; `add` and `set` on
  any thread only raise the wake flag when the account crosses its threshold. `signalPressure` and the system
  watcher's thread do the same. The pass itself runs where `tick()` or `govern()` is called.
- **One pass at a time.** `govern()` returns false when another thread's pass is running; `tick()` on that thread
  will post the jobs.
- **One working view per tag.** Jobs are queued by tag, and the view that takes a job runs the function registered
  through it: two views of the same tag that run jobs or register functions take each other's jobs, and a job taken
  by the view that does not have its function gives nothing back (a stop taken that way is lost). Give each worker
  its own tag. A view used only to read (`waiting()`, `stats()`) takes nothing and is harmless.
- **Dispose a view on every exit path.** Its `dispose()` removes the releasers and stops registered through it, in
  frog-memory too (the accounts and nodes stay, without them). A view never disposed, say by a worker that stops on
  an error, leaves them registered: frog-memory goes on asking those accounts, and their jobs wait for a tag nobody
  drains, so they take the deficit from the live releasers until each job times out, pass after pass. Catch,
  dispose, and throw again, as below.
- **The owner outlives its views.** `Governor.dispose()` on the owner destroys the governor; a worker's view must be
  done with it first (`examples/worker.flet` joins the worker before disposing).
- **An error in a releaser** ends its job with 0 bytes given back (so the account is asked again at a later pass),
  then comes out of `runJobs()`.

## A worker

```froglet
fun decoder(gov: Int, ready: WorkerChannel<Int>, go: WorkerChannel<Int>): Int {
    var view = Governor.attach(gov, 2);          // this thread's tag
    try {
        var tiles = view.root().account("tiles"); // tag 2
        tiles.setReleaser(fun(max: Int): Int { tiles.sub(max); return max; });
        tiles.add(900);
        ready.sendBlocking(1);
        go.receiveBlocking();
        Int ran = view.runJobs();                 // runs here, on the worker's OS thread
        view.dispose();                           // removes the releaser it registered
        return ran;
    } catch (error: Error) {
        view.dispose();                           // on every exit path
        throw error;
    }
}
```

The main thread runs the pass (`gov.govern()`), and its own `runJobs()` returns 0: the job waits for tag 2. The
whole program is `examples/worker.flet`; `testAReleaserRunsOnItsWorkerThread` checks that the releaser ran on the
worker's OS thread (`currentThread()`), not on the main one.

## Why not call the Froglet function from C?

Because `extern` cannot hand a Froglet function to C yet (`Docs/froglet/ffi-ownership.md`, "What extern cannot
express yet"), and because it would be wrong even if it could: a pass may run on the system watcher's thread or on
another thread's `govern()`, where the function's runtime is not running. Jobs drained by their own thread are the
model frog-memory already had for UI threads; this package only adds the two-step run (`fm_job_begin`,
`fm_job_end`) so the thread can do the work itself.
