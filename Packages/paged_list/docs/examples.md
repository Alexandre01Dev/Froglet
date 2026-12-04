# Examples of `paged_list`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `class PageCodec`

<!-- paged_list/paged_list.flet:26 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var codec = PageCodec(
    fun(items: List<Int>): List<UInt8> {
        List<UInt8> bytes = [];
        for (item in items) {
            bytes.add(item);
        }
        return bytes;
    },
    fun(bytes: List<UInt8>): List<Int> {
        List<Int> items = [];
        for (byte in bytes) {
            items.add(byte);
        }
        return items;
    });
var list = PagedList(MemoryStorage(), codec, PagedListOptions());
list.add(7);
list.add(200);
list.sync();
print(list.get(0), list.get(1));   // 7 200
```

```output
7 200
```

## `init(encode: Any, decode: Any)`

<!-- paged_list/paged_list.flet:56 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var numbers = intCodec();
var codec = PageCodec(numbers.encode, numbers.decode);
var list = PagedList(MemoryStorage(), codec, PagedListOptions());
list.add(7);
print(list.get(0));   // 7
```

```output
7
```

## `class DeltaTransform`

<!-- paged_list/paged_list.flet:75 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var delta = DeltaTransform(
    fun(previous: Int, current: Int): Int { return current - previous; },
    fun(previous: Int, stored: Int): Int { return previous + stored; });
var options = PagedListOptions();
options.delta = delta;
var list = PagedList(MemoryStorage(), intCodec(), options);
list.add(1000);
list.add(1005);
list.sync();
print(list.get(0), list.get(1));   // 1000 1005
```

```output
1000 1005
```

## `init(forward: Any, backward: Any)`

<!-- paged_list/paged_list.flet:95 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var options = PagedListOptions();
options.delta = DeltaTransform(
    fun(previous: Int, current: Int): Int { return current - previous; },
    fun(previous: Int, stored: Int): Int { return previous + stored; });
var list = PagedList(MemoryStorage(), intCodec(), options);
list.add(1000);
list.add(1005);
print(list.slice(0, 2));   // [1000, 1005]
```

```output
[1000, 1005]
```

## `class PagedListOptions`

<!-- paged_list/paged_list.flet:113 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "history";
options.maxMemoryBytes = 65536;
options.pageElements = 64;
var list = PagedList(storage, intCodec(), options);
list.add(1);
list.sync();
print(storage.names());   // [history.000001.seg]
```

```output
[history.000001.seg]
```

## `class PagedList`

<!-- paged_list/paged_list.flet:167 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
list.add(30);
print(list.length, list.get(0), list.get(-1), list.slice(0, 2));   // 3 10 30 [10, 20]
```

```output
3 10 30 [10, 20]
```

## `init(storage: Storage, codec: PageCodec, options: PagedListOptions)`

<!-- paged_list/paged_list.flet:223 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var list = PagedList(storage, intCodec(), PagedListOptions());
list.add(7);
list.close();
var again = PagedList(storage, intCodec(), PagedListOptions());
print(again.length, again.status, again.get(0));   // 1 0 7
```

```output
1 0 7
```

## `fun statusText(code: Int): String`

<!-- paged_list/paged_list.flet:282 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
print(list.statusText(-31));   // index out of range
```

```output
index out of range
```

## `fun failure(code: Int): Error`

<!-- paged_list/paged_list.flet:298 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
print(list.failure(-31));   // Error(PagedListError): index out of range (-31)
```

```output
Error(PagedListError): index out of range (-31)
```

## `fun firstAvailable(): Int`

<!-- paged_list/paged_list.flet:308 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
print(list.firstAvailable());   // 0
```

```output
0
```

## `fun add(value: Any)`

<!-- paged_list/paged_list.flet:324 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(5);
list.add(6);
print(list.length, list.last());   // 2 6
```

```output
2 6
```

## `fun dropBefore(index: Int): Int`

<!-- paged_list/paged_list.flet:473 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var options = PagedListOptions();
options.pageElements = 16;
options.segmentBytes = 1024;
var list = PagedList(MemoryStorage(), intCodec(), options);
for (i in 0..5000) {
    list.add(i * 1000);
}
Int first = list.dropBefore(3000);
print(first > 0, first <= 3000, list.firstAvailable() == first, list.get(3000));   // true true true 3000000
```

```output
true true true 3000000
```

## `fun memoryBytes(): Int`

<!-- paged_list/paged_list.flet:503 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var options = PagedListOptions();
options.maxMemoryBytes = 16384;
options.pageElements = 64;
var list = PagedList(MemoryStorage(), intCodec(), options);
for (i in 0..20000) {
    list.add(i);
}
print(list.memoryBytes() <= 16384, list.get(0), list.memoryBytes() <= 16384);   // true 0 true
```

```output
true 0 true
```

## `fun segmentCount(): Int`

<!-- paged_list/paged_list.flet:523 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.sync();
print(list.segmentCount());   // 1
```

```output
1
```

## `fun loadedPages(): Int`

<!-- paged_list/paged_list.flet:535 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var list = PagedList(storage, intCodec(), PagedListOptions());
list.add(10);
list.close();
var again = PagedList(storage, intCodec(), PagedListOptions());
print(again.loadedPages());   // 0
again.get(0);
print(again.loadedPages());   // 1
```

```output
0
1
```

## `fun storedBytes(): Int`

<!-- paged_list/paged_list.flet:551 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var list = PagedList(storage, intCodec(), PagedListOptions());
list.add(10);
list.sync();
print(list.storedBytes() == storage.totalBytes(), list.storedBytes() > 0);   // true true
```

```output
true true
```

## `fun get(index: Int): Any`

<!-- paged_list/paged_list.flet:667 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
list.add(30);
print(list.get(0), list.get(-1));   // 10 30
```

```output
10 30
```

## `fun tryGet(index: Int): Result<Any, Error>`

<!-- paged_list/paged_list.flet:685 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
print(list.tryGet(0));   // Ok(10)
print(list.tryGet(1));   // Err(Error(PagedListError): index out of range (-31))
```

```output
Ok(10)
Err(Error(PagedListError): index out of range (-31))
```

## `fun last(): Any`

<!-- paged_list/paged_list.flet:702 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
print(list.last());   // 20
```

```output
20
```

## `fun sliceBounds(start: Int, end: Int): List<Int>`

<!-- paged_list/paged_list.flet:715 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
for (i in 0..5) {
    list.add(i);
}
print(list.sliceBounds(-2, 99));   // [3, 5]
```

```output
[3, 5]
```

## `fun beginRange(start: Int, end: Int): RangeLoad`

<!-- paged_list/paged_list.flet:746 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
list.add(30);
var range = list.beginRange(0, 2);
Bool finished = range.step();
while (!finished) {
    finished = range.step();       // one page at most per call: do something else in between
}
print(range.code, range.items);   // 0 [10, 20]
```

```output
0 [10, 20]
```

## `fun slice(start: Int, end: Int): List`

<!-- paged_list/paged_list.flet:766 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
list.add(30);
print(list.slice(1, 3), list.slice(-2, 99));   // [20, 30] [20, 30]
```

```output
[20, 30] [20, 30]
```

## `fun trySlice(start: Int, end: Int): Result<List, Error>`

<!-- paged_list/paged_list.flet:785 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
print(list.trySlice(0, 2));   // Ok([10, 20])
```

```output
Ok([10, 20])
```

## `fun toList(): List`

<!-- paged_list/paged_list.flet:803 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
print(list.toList());   // [10, 20]
```

```output
[10, 20]
```

## `fun each(action: Any)`

<!-- paged_list/paged_list.flet:816 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
List<Int> doubled = [];
list.each(fun(element: Int) { doubled.add(element * 2); });
print(doubled);   // [20, 40]
```

```output
[20, 40]
```

## `fun eachInRange(start: Int, end: Int, action: Any)`

<!-- paged_list/paged_list.flet:830 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
list.add(30);
List<Int> seen = [];
list.eachInRange(1, 3, fun(element: Int) { seen.add(element); });
print(seen);   // [20, 30]
```

```output
[20, 30]
```

## `fun sync(): Int`

<!-- paged_list/paged_list.flet:866 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var list = PagedList(storage, intCodec(), PagedListOptions());
list.add(10);
print(storage.totalBytes());   // 0
print(list.sync(), storage.totalBytes() > 0);   // 1 true
```

```output
0
1 true
```

## `fun flush(): Result<Int, Error>`

<!-- paged_list/paged_list.flet:889 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
print(list.flush());   // Ok(1)
```

```output
Ok(1)
```

## `fun close(): Int`

<!-- paged_list/paged_list.flet:905 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
print(list.close());   // 0
print(list.tryGet(0));   // Err(Error(PagedListError): the log is closed (-16))
```

```output
0
Err(Error(PagedListError): the log is closed (-16))
```

## `class RangeLoad`

<!-- paged_list/paged_list.flet:939 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
var range = list.beginRange(0, 2);
Bool finished = range.step();
while (!finished) {
    finished = range.step();
}
print(range.done, range.code, range.items);   // true 0 [10, 20]
```

```output
true 0 [10, 20]
```

## `init(list: PagedList, start: Int, end: Int)`

<!-- paged_list/paged_list.flet:968 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
var range = RangeLoad(list, 0, 2);
print(range.done, range.next, range.end);   // false 0 2
```

```output
false 0 2
```

## `fun step(): Bool`

<!-- paged_list/paged_list.flet:983 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
var range = list.beginRange(0, 2);
print(range.step(), range.items);   // true [10, 20]
```

```output
true [10, 20]
```

## `fun result(): Result<List, Error>`

<!-- paged_list/paged_list.flet:1050 -->
```froglet run
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
var range = list.beginRange(0, 2);
range.step();
print(range.result());   // Ok([10, 20])
```

```output
Ok([10, 20])
```

## `fun intCodec(): PageCodec`

<!-- paged_list/paged_list/codecs.flet:9 -->
```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec, floatCodec, bytesCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(-5);
list.sync();
print(list.get(0));   // -5
```

```output
-5
```

## `fun floatCodec(): PageCodec`

<!-- paged_list/paged_list/codecs.flet:39 -->
```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec, floatCodec, bytesCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), floatCodec(), PagedListOptions());
list.add(1.5);
list.sync();
print(list.get(0));   // 1.5
```

```output
1.5
```

## `fun bytesCodec(): PageCodec`

<!-- paged_list/paged_list/codecs.flet:69 -->
```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec, floatCodec, bytesCodec, intDelta};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), bytesCodec(), PagedListOptions());
List<UInt8> value = [1, 2, 3];
list.add(value);
list.sync();
print(list.get(0));   // [1, 2, 3]
```

```output
[1, 2, 3]
```

## `fun intDelta(): DeltaTransform`

<!-- paged_list/paged_list/codecs.flet:101 -->
```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec, floatCodec, bytesCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.delta = intDelta();
var list = PagedList(storage, intCodec(), options);
for (second in 0..256) {
    list.add(1764763200 + second * 5);
}
list.sync();
print(list.get(255), storage.totalBytes() < 256);   // 1764764475 true
```

```output
1764764475 true
```

## `fun loadRange(list: PagedList, start: Int, end: Int): List`

<!-- paged_list/paged_list/future.flet:9 -->
```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec};
import paged_list.future.{loadRange, loadRangeThen};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
fun show(list: PagedList) {
    var rows = await loadRange(list, 0, 2);     // an await makes the function asynchronous
    print(rows);   // [10, 20]
}
show(list);
```

```output
[10, 20]
```

## `fun loadRangeThen(list: PagedList, start: Int, end: Int, done: Any)`

<!-- paged_list/paged_list/future.flet:35 -->
```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec};
import paged_list.future.{loadRange, loadRangeThen};
import block_storage.{MemoryStorage};

var list = PagedList(MemoryStorage(), intCodec(), PagedListOptions());
list.add(10);
list.add(20);
loadRangeThen(list, 0, 2, fun(result: Result<List, Error>) {
    print(result);   // Ok([10, 20])
});
```

```output
Ok([10, 20])
```
