# Examples of `frog_memory`, one per public declaration

Every example of the package's doc comments, as a program: put the two imports below before it and run
it with `frog run` in a project that added the package (they call the C library, so they need the `ffi`
capability and do not run in the browser playground). `tools/test.sh` runs each one and compares what it
prints with the output shown, so this page cannot drift from the code. It is written by
`tools/examples.py` from the sources: change the doc comment, not this page.

```froglet
import frog_memory.{Governor, Node, Account, Event, EventKind, Pressure, Cost, Visibility};
import frog_memory.{NodeStats, AccountStats, ProcessMemory, statusText, processMemory, currentThread};
```

## `the module`

<!-- frog_memory.flet:10 -->
```froglet
var gov = Governor(1000);                 // a budget of 1000 bytes: soft limit 800
var cache = gov.root().account("cache");
cache.setReleaser(fun(max: Int): Int {
    cache.sub(max);                       // drop `max` bytes of cache
    return max;
});
cache.add(950);
gov.govern();                             // 150 over the soft limit: a release is posted
print(gov.runJobs(), cache.usage());      // 1 800
gov.dispose();
```

```output
1 800
```

## `enum Cost { Cheap, Expensive }`

<!-- frog_memory.flet:81 -->
```froglet
print(Cost.Cheap, Cost.Expensive);   // Cheap Expensive
```

```output
Cheap Expensive
```

## `enum Visibility { Hidden, Visible }`

<!-- frog_memory.flet:88 -->
```froglet
print(Visibility.Hidden, Visibility.Visible);   // Hidden Visible
```

```output
Hidden Visible
```

## `enum Pressure { None, Low, Moderate, Critical }`

<!-- frog_memory.flet:96 -->
```froglet
var gov = Governor(0);
gov.signalPressure(Pressure.Moderate);
gov.tick();
print(gov.pressure());   // Moderate
gov.dispose();
```

```output
Moderate
```

## `enum EventKind { SoftOver, SoftClear, HardOver, Release, Stop, Pressure, Underflow, JobLost, NoDispatcher }`

<!-- frog_memory.flet:107 -->
```froglet
print(EventKind.SoftOver, EventKind.Release);   // SoftOver Release
```

```output
SoftOver Release
```

## `record Event`

<!-- frog_memory.flet:116 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("images");
a.add(900);
gov.govern();
for (e in gov.events()) {
    print(e.kind, e.name, e.bytes, e.limit);   // SoftOver app 900 800
}
gov.dispose();
```

```output
SoftOver app 900 800
```

## `record NodeStats`

<!-- frog_memory.flet:134 -->
```froglet
var gov = Governor(1000);
var page = gov.root().child("page", sharePct: 50);
page.account("a").add(120);
gov.govern();
var s = page.stats();
print(s.name, s.depth, s.usage, s.hardLimit, s.softLimit);   // page 1 120 500 400
gov.dispose();
```

```output
page 1 120 500 400
```

## `record AccountStats`

<!-- frog_memory.flet:151 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("decoded");
a.add(300);
a.sub(500);
var s = a.stats();
print(s.name, s.usage, s.peak, s.underflows, s.thread);   // decoded 0 300 1 1
gov.dispose();
```

```output
decoded 0 300 1 1
```

## `record ProcessMemory`

<!-- frog_memory.flet:169 -->
```froglet
var m = processMemory();
print(m.rss > 0 || m.workingSet > 0);   // true
```

```output
true
```

## `fun statusText(code: Int): String`

<!-- frog_memory.flet:179 -->
```froglet
print(statusText(-2));   // invalid or destroyed handle
```

```output
invalid or destroyed handle
```

## `fun processMemory(): ProcessMemory`

<!-- frog_memory.flet:188 -->
```froglet
print(processMemory().peakWorkingSet >= 0);   // true
```

```output
true
```

## `fun currentThread(): Int`

<!-- frog_memory.flet:200 -->
```froglet
print(currentThread() == currentThread());   // true
```

```output
true
```

## `class Governor : Disposable`

<!-- frog_memory.flet:264 -->
```froglet
var gov = Governor(64 * 1024 * 1024);   // 64 MiB: soft limit at 80 %, 51.2 MiB
gov.govern();
print(gov.thread, gov.root().stats().softLimit);   // 1 53687091
gov.dispose();
```

```output
1 53687091
```

## `init(budget: Int, thread: Int = 1)`

<!-- frog_memory.flet:287 -->
```froglet
var gov = Governor(1000, thread: 7);
print(gov.handle != 0, gov.thread, gov.owner);   // true 7 true
gov.dispose();
```

```output
true 7 true
```

## `init attach(handle: Int, thread: Int)`

<!-- frog_memory.flet:305 -->
```froglet
var gov = Governor(1000);
var view = Governor.attach(gov.handle, 2);
print(view.thread, view.owner, view.root().stats().usage);   // 2 false 0
gov.dispose();
```

```output
2 false 0
```

## `fun root(): Node`

<!-- frog_memory.flet:330 -->
```froglet
var gov = Governor(1000);
gov.govern();
print(gov.root().stats().name, gov.root().stats().hardLimit);   // app 1000
gov.dispose();
```

```output
app 1000
```

## `fun node(handle: Int): Node`

<!-- frog_memory.flet:346 -->
```froglet
var gov = Governor(0);
var page = gov.root().child("page");
print(gov.node(page.handle).stats().name);   // page
gov.dispose();
```

```output
page
```

## `fun account(handle: Int): Account`

<!-- frog_memory.flet:375 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.add(5);
print(gov.account(a.handle).usage());   // 5
gov.dispose();
```

```output
5
```

## `fun setBudget(bytes: Int)`

<!-- frog_memory.flet:391 -->
```froglet
var gov = Governor(1000);
gov.setBudget(2000);
gov.govern();
print(gov.root().stats().softLimit);   // 1600
gov.dispose();
```

```output
1600
```

## `fun setTimeouts(jobTimeoutMs: Int, stopGraceMs: Int)`

<!-- frog_memory.flet:405 -->
```froglet
var gov = Governor(1000);
gov.setTimeouts(5000, 0);
print("ok");   // ok
gov.dispose();
```

```output
ok
```

## `fun setPressureSettings(refireMs: Int = 0, low: Int = 0, moderate: Int = 0, critical: Int = 0, psiSomeLow: Int = 0, psiFullModerate: Int = 0, psiFullCritical: Int = 0, cgroupLow: Int = 0, cgroupModerate: Int = 0)`

<!-- frog_memory.flet:418 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.setReleaser(fun(max: Int): Int { a.sub(max); return max; });
a.add(1000);
gov.setPressureSettings(low: 40);
gov.signalPressure(Pressure.Low);
gov.tick();
print(a.usage());   // 600
gov.dispose();
```

```output
600
```

## `fun govern(): Bool`

<!-- frog_memory.flet:437 -->
```froglet
var gov = Governor(1000);
gov.root().account("a").add(900);
print(gov.govern(), gov.waiting());   // true 0
gov.dispose();
```

```output
true 0
```

## `fun runJobs(): Int`

<!-- frog_memory.flet:456 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("a");
a.setReleaser(fun(max: Int): Int {
    print("asked", max);   // asked 100
    a.sub(max);
    return max;
});
a.add(900);
gov.govern();
print(gov.runJobs(), gov.runJobs());   // 1 0
gov.dispose();
```

```output
asked 100
1 0
```

## `fun waiting(): Int`

<!-- frog_memory.flet:503 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("a");
a.setReleaser(fun(max: Int): Int { a.sub(max); return max; });
a.add(900);
gov.govern();
print(gov.waiting());   // 1
gov.dispose();
```

```output
1
```

## `fun tick(): Int`

<!-- frog_memory.flet:519 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("a");
a.setReleaser(fun(max: Int): Int { a.sub(max); return max; });
print(a.add(900), gov.tick(), a.usage());   // true 1 800
gov.dispose();
```

```output
true 1 800
```

## `fun signalPressure(level: Pressure)`

<!-- frog_memory.flet:537 -->
```froglet
var gov = Governor(0);
gov.signalPressure(Pressure.Critical);
gov.tick();
print(gov.pressure());   // Critical
gov.dispose();
```

```output
Critical
```

## `fun pressure(): Pressure`

<!-- frog_memory.flet:551 -->
```froglet
var gov = Governor(0);
print(gov.pressure());   // None
gov.dispose();
```

```output
None
```

## `fun watchSystem(periodMs: Int = 1000)`

<!-- frog_memory.flet:563 -->
```froglet
var gov = Governor(0);
gov.watchSystem(500);
gov.stopWatching();
print("watched");   // watched
gov.dispose();
```

```output
watched
```

## `fun stopWatching()`

<!-- frog_memory.flet:576 -->
```froglet
var gov = Governor(0);
gov.watchSystem();
gov.stopWatching();
print("stopped");   // stopped
gov.dispose();
```

```output
stopped
```

## `fun events(): List<Event>`

<!-- frog_memory.flet:590 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("a");
a.setReleaser(fun(max: Int): Int { a.sub(max); return max; });
a.add(900);
gov.tick();
for (e in gov.events()) {
    print(e.kind, e.bytes, e.limit);   // SoftOver 900 800 | Release 100 100
}
gov.dispose();
```

```output
SoftOver 900 800
Release 100 100
```

## `fun droppedJobs(): Int`

<!-- frog_memory.flet:617 -->
```froglet
var gov = Governor(0);
print(gov.droppedJobs());   // 0
gov.dispose();
```

```output
0
```

## `fun droppedEvents(): Int`

<!-- frog_memory.flet:628 -->
```froglet
var gov = Governor(0);
print(gov.droppedEvents());   // 0
gov.dispose();
```

```output
0
```

## `fun dispose()`

<!-- frog_memory.flet:641 -->
```froglet
var gov = Governor(0);
gov.dispose();
gov.dispose();
print(gov.handle);   // 0
```

```output
0
```

## `class Node`

<!-- frog_memory.flet:672 -->
```froglet
var gov = Governor(10000);
var page = gov.root().child("page", hard: 3000);
page.account("images").add(1200);
page.child("frame").account("dom").add(300);
print(page.stats().usage, gov.root().stats().usage);   // 1500 1500
gov.dispose();
```

```output
1500 1500
```

## `fun child(name: String, hard: Int = 0, softPct: Int = 0, sharePct: Int = 0): Node`

<!-- frog_memory.flet:699 -->
```froglet
var gov = Governor(1000);
var page = gov.root().child("page", hard: 300, softPct: 50);
gov.govern();
var s = page.stats();
print(s.hardLimit, s.softLimit, page.thread);   // 300 150 1
gov.dispose();
```

```output
300 150 1
```

## `fun account(name: String): Account`

<!-- frog_memory.flet:716 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("textures");
print(a.stats().name, a.thread);   // textures 1
gov.dispose();
```

```output
textures 1
```

## `fun setLimits(hard: Int = 0, softPct: Int = 0, sharePct: Int = 0)`

<!-- frog_memory.flet:730 -->
```froglet
var gov = Governor(10000);
var page = gov.root().child("page");
page.setLimits(hard: 500);
gov.govern();
print(page.stats().softLimit);   // 400
gov.dispose();
```

```output
400
```

## `fun setStop(stop: fun(Int, Int): Bool)`

<!-- frog_memory.flet:746 -->
```froglet
var gov = Governor(10000);
gov.setTimeouts(2000, 0);
var page = gov.root().child("page", hard: 500);
page.account("world").add(700);
page.setStop(fun(usage: Int, hard: Int): Bool {
    print("stop", usage, hard);   // stop 700 500
    page.destroy();
    return true;
});
gov.govern();
print(gov.runJobs(), gov.root().stats().usage);   // 1 0
gov.dispose();
```

```output
stop 700 500
1 0
```

## `fun clearStop()`

<!-- frog_memory.flet:773 -->
```froglet
var gov = Governor(0);
var page = gov.root().child("page");
page.setStop(fun(usage: Int, hard: Int): Bool { return true; });
page.clearStop();
print("cleared");   // cleared
gov.dispose();
```

```output
cleared
```

## `fun stats(): NodeStats`

<!-- frog_memory.flet:788 -->
```froglet
var gov = Governor(0);
var page = gov.root().child("page");
page.account("a").add(10);
var s = page.stats();
print(s.name, s.usage, s.accounts, s.children);   // page 10 1 0
gov.dispose();
```

```output
page 10 1 0
```

## `fun destroy()`

<!-- frog_memory.flet:806 -->
```froglet
var gov = Governor(0);
var page = gov.root().child("page");
page.account("a").add(10);
page.destroy();
print(gov.root().stats().usage);   // 0
gov.dispose();
```

```output
0
```

## `class Account`

<!-- frog_memory.flet:843 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("decoded images");
a.add(4096);
a.sub(1024);
print(a.usage());   // 3072
gov.dispose();
```

```output
3072
```

## `fun add(bytes: Int): Bool`

<!-- frog_memory.flet:869 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("a");
gov.govern();
print(a.add(100), a.add(750));   // false true
gov.dispose();
```

```output
false true
```

## `fun sub(bytes: Int)`

<!-- frog_memory.flet:882 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.add(10);
a.sub(4);
print(a.usage());   // 6
gov.dispose();
```

```output
6
```

## `fun set(bytes: Int): Bool`

<!-- frog_memory.flet:897 -->
```froglet
var gov = Governor(1000);
var a = gov.root().account("world");
gov.govern();
print(a.set(500), a.set(900), a.usage());   // false true 900
gov.dispose();
```

```output
false true 900
```

## `fun tryAdd(bytes: Int): Bool`

<!-- frog_memory.flet:911 -->
```froglet
var gov = Governor(10000);
var page = gov.root().child("page", hard: 100);
var a = page.account("a");
gov.govern();
print(a.tryAdd(80), a.tryAdd(30), a.usage());   // true false 80
gov.dispose();
```

```output
true false 80
```

## `fun usage(): Int`

<!-- frog_memory.flet:930 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.add(42);
print(a.usage());   // 42
gov.dispose();
```

```output
42
```

## `fun setReleaser(release: fun(Int): Int, cost: Cost? = null, visibility: Visibility? = null)`

<!-- frog_memory.flet:946 -->
```froglet
var gov = Governor(1000);
var thumbnails = gov.root().account("thumbnails");
var screen = gov.root().account("on screen");
thumbnails.setReleaser(fun(max: Int): Int { thumbnails.sub(max); return max; });
screen.setReleaser(fun(max: Int): Int { screen.sub(max); return max; }, visibility: Visibility.Visible);
thumbnails.add(500);
screen.add(400);
gov.tick();
print(thumbnails.usage(), screen.usage());   // 400 400
gov.dispose();
```

```output
400 400
```

## `fun clearReleaser()`

<!-- frog_memory.flet:976 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.setReleaser(fun(max: Int): Int { return 0; });
a.clearReleaser();
print("cleared");   // cleared
gov.dispose();
```

```output
cleared
```

## `fun stats(): AccountStats`

<!-- frog_memory.flet:991 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.add(7);
print(a.stats().usage, a.stats().peak);   // 7 7
gov.dispose();
```

```output
7 7
```

## `fun destroy()`

<!-- frog_memory.flet:1008 -->
```froglet
var gov = Governor(0);
var a = gov.root().account("a");
a.add(9);
a.destroy();
print(gov.root().stats().usage);   // 0
gov.dispose();
```

```output
0
```
