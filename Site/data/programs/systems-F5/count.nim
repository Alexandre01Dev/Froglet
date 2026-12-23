var count = 0

proc bump(n: int) {.thread.} =
  for i in 0 ..< n: count += 1

var threads: array[4, Thread[int]]
for t in threads.mitems: createThread(t, bump, 200_000)
joinThreads(threads)
echo count, " of 800000"
