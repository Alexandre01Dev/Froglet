# Send values from a worker thread over a WorkerChannel

`WorkerChannel<T>(capacity: n)` is the one object two workers may share: the worker sends, the parent reads with `for await`, which ends once the sender calls `close()`. A channel never closed is a deadlock, which the run reports.

Signatures:
```froglet
// built in, described with std.workers
WorkerChannel<T>(capacity: n)
channel.send(value): Future<Void>
channel.close()
```

Output:
```text
[0, 1, 4, 9, 16, 25]
```

Not: `produce without out.close()` — the run fails with `FLET2042: Deadlock: every runtime of this program waits — for a WorkerChannel value or a worker's end — and none of them can make progress. Close the channels a 'for await' reads once nothing more will be sent, and check that every receive has a sender.`.

Keywords: WorkerChannel, channel between threads, Go channel, mpsc, BlockingQueue, deadlock, worker, std.workers
