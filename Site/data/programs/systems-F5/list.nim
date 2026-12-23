var seen: seq[int]

proc fill(n: int) {.thread.} =
  for i in 0 ..< n: seen.add(i)

var a, b: Thread[int]
createThread(a, fill, 1000)
createThread(b, fill, 1000)
joinThreads(a, b)
echo seen.len
