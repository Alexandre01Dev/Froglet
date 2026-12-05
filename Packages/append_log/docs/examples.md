# Examples of `append_log`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `fun logErrorText(code: Int): String`

<!-- append_log/append_log.flet:28 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

print(logErrorText(-11));   // a block's checksum does not match its content
```

```output
a block's checksum does not match its content
```

## `fun logError(code: Int): Error`

<!-- append_log/append_log.flet:76 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

print(logError(-15));   // Error(LogError): no record at this position (-15)
```

```output
Error(LogError): no record at this position (-15)
```

## `class LogOptions`

<!-- append_log/append_log.flet:85 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var options = LogOptions();
options.blockBytes = 4096;
options.compress = false;
var log = AppendLog(MemoryStorage(), "events", options);
print(log.start());   // 0
```

```output
0
```

## `class AppendLog`

<!-- append_log/append_log.flet:106 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.open();
List<UInt8> record = [1, 2, 3];
log.append(record);
print(log.length, log.read(0));   // 1 Ok([1, 2, 3])
```

```output
1 Ok([1, 2, 3])
```

## `init(storage: Storage, name: String, options: LogOptions)`

<!-- append_log/append_log.flet:173 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
print(log.opened, log.length);   // false 0
```

```output
false 0
```

## `fun segmentName(number: Int): String`

<!-- append_log/append_log.flet:186 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
print(log.segmentName(7));   // events.000007.seg
```

```output
events.000007.seg
```

## `fun start(): Int`

<!-- append_log/append_log.flet:226 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
print(log.start());   // 0
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
log.close();
var again = AppendLog(storage, "events", LogOptions());
print(again.start());   // 1
```

```output
0
1
```

## `fun put(record: List<UInt8>, key: Int): Int`

<!-- append_log/append_log.flet:362 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
print(log.put(record, 100), log.put(record, 105));   // 0 1
print(log.put(record, 99));   // -18
```

```output
0 1
-18
```

## `fun sync(): Int`

<!-- append_log/append_log.flet:404 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
print(storage.totalBytes());   // 0
print(log.sync(), log.sync(), storage.totalBytes() > 0);   // 1 0 true
```

```output
0
1 0 true
```

## `fun forgetCachedBlock()`

<!-- append_log/append_log.flet:506 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
log.sync();
List<UInt8> into = [];
log.fetch(0, into);
Int reads = storage.reads;
log.fetch(0, into);
print(storage.reads - reads);   // 0
log.forgetCachedBlock();
log.fetch(0, into);
print(storage.reads - reads);   // 1
```

```output
0
1
```

## `fun fetch(position: Int, into: List<UInt8>): Int`

<!-- append_log/append_log.flet:615 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
List<UInt8> into = [];
print(log.fetch(0, into), into);   // 3 [1, 2, 3]
print(log.fetch(5, into), into);   // -15 [1, 2, 3]
```

```output
3 [1, 2, 3]
-15 [1, 2, 3]
```

## `fun fetchRange(start: Int, end: Int, into: List<List<UInt8>>): Int`

<!-- append_log/append_log.flet:661 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
List<UInt8> first = [1, 2, 3];
List<UInt8> second = [4, 5];
log.put(first, 0);
log.put(second, 1);
List<List<UInt8>> into = [];
print(log.fetchRange(0, 2, into), into);   // 2 [[1, 2, 3], [4, 5]]
```

```output
2 [[1, 2, 3], [4, 5]]
```

## `fun fetchKey(position: Int, into: List<Int>): Int`

<!-- append_log/append_log.flet:698 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 100);
List<Int> key = [];
print(log.fetchKey(0, key), key);   // 0 [100]
```

```output
0 [100]
```

## `fun seekKey(key: Int): Int`

<!-- append_log/append_log.flet:745 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 100);
log.put(record, 105);
log.put(record, 110);
print(log.seekKey(101), log.seekKey(110), log.seekKey(111));   // 1 2 3
```

```output
1 2 3
```

## `fun storedBytes(): Int`

<!-- append_log/append_log.flet:797 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
print(log.storedBytes());   // 0
log.sync();
print(log.storedBytes() == storage.totalBytes(), log.storedBytes() > 0);   // true true
```

```output
0
true true
```

## `fun segmentCount(): Int`

<!-- append_log/append_log.flet:817 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
print(log.segmentCount());   // 0
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
log.sync();
print(log.segmentCount());   // 1
```

```output
0
1
```

## `fun firstRecordAfterOldestSegment(): Int`

<!-- append_log/append_log.flet:833 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var options = LogOptions();
options.blockBytes = 64;
options.segmentBytes = 256;
var log = AppendLog(MemoryStorage(), "events", options);
log.start();
List<UInt8> record = [1, 2, 3, 4, 5, 6, 7, 8];
for (position in 0..100) {
    log.put(record, position);
}
log.sync();
Int next = log.firstRecordAfterOldestSegment();
log.dropOldestSegment();
print(next > 0, log.firstAvailable == next);   // true true
```

```output
true true
```

## `fun dropOldestSegment(): Int`

<!-- append_log/append_log.flet:865 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var options = LogOptions();
options.blockBytes = 64;
options.segmentBytes = 256;
var log = AppendLog(MemoryStorage(), "events", options);
log.start();
List<UInt8> record = [1, 2, 3, 4, 5, 6, 7, 8];
for (position in 0..100) {
    log.put(record, position);
}
log.sync();
Int segments = log.segmentCount();
print(log.dropOldestSegment() > 0, segments - log.segmentCount());   // true 1
List<UInt8> into = [];
print(log.fetch(0, into), log.fetch(99, into));   // -17 8
```

```output
true 1
-17 8
```

## `fun close(): Int`

<!-- append_log/append_log.flet:919 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 0);
print(log.close(), log.closed);   // 0 true
List<UInt8> into = [];
print(log.fetch(0, into));   // -16
```

```output
0 true
-16
```

## `fun open(): Result<Int, Error>`

<!-- append_log/append_log.flet:947 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
print(log.open());   // Ok(0)
```

```output
Ok(0)
```

## `fun append(record: List<UInt8>): Result<Int, Error>`

<!-- append_log/append_log.flet:961 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.open();
List<UInt8> record = [1, 2, 3];
print(log.append(record), log.append(record));   // Ok(0) Ok(1)
```

```output
Ok(0) Ok(1)
```

## `fun appendWithKey(record: List<UInt8>, key: Int): Result<Int, Error>`

<!-- append_log/append_log.flet:977 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.open();
List<UInt8> record = [1, 2, 3];
print(log.appendWithKey(record, 100));   // Ok(0)
print(log.appendWithKey(record, 99));   // Err(Error(LogError): a record too large for a block, or a key lower than the previous one (-18))
```

```output
Ok(0)
Err(Error(LogError): a record too large for a block, or a key lower than the previous one (-18))
```

## `fun flush(): Result<Int, Error>`

<!-- append_log/append_log.flet:994 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.open();
List<UInt8> record = [1, 2, 3];
log.append(record);
print(log.flush());   // Ok(1)
```

```output
Ok(1)
```

## `fun read(position: Int): Result<List<UInt8>, Error>`

<!-- append_log/append_log.flet:1011 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.open();
List<UInt8> record = [1, 2, 3];
log.append(record);
print(log.read(0));   // Ok([1, 2, 3])
print(log.read(1));   // Err(Error(LogError): no record at this position (-15))
```

```output
Ok([1, 2, 3])
Err(Error(LogError): no record at this position (-15))
```

## `fun readRange(start: Int, end: Int): Result<List<List<UInt8>>, Error>`

<!-- append_log/append_log.flet:1030 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var log = AppendLog(MemoryStorage(), "events", LogOptions());
log.open();
List<UInt8> first = [1, 2, 3];
List<UInt8> second = [4, 5];
log.append(first);
log.append(second);
print(log.readRange(0, 2));   // Ok([[1, 2, 3], [4, 5]])
```

```output
Ok([[1, 2, 3], [4, 5]])
```

## `class BlockHeader`

<!-- append_log/append_log.flet:1051 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 100);
log.put(record, 105);
log.sync();
List<UInt8> file = storage.files["events.000001.seg"];
var header = BlockHeader();
header.parse(file, 8, 1000000);
print(header.recordCount, header.firstRecord, header.firstKey, header.lastKey);   // 2 0 100 105
```

```output
2 0 100 105
```

## `fun parse(bytes: List<UInt8>, start: Int, maxBlockBytes: Int): Int`

<!-- append_log/append_log.flet:1085 -->
```froglet run
import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.start();
List<UInt8> record = [1, 2, 3];
log.put(record, 100);
log.sync();
List<UInt8> file = storage.files["events.000001.seg"];
var header = BlockHeader();
print(header.parse(file, 8, 1000000), header.recordCount);   // 0 1
print(header.parse(file, 9, 1000000));   // -10
```

```output
0 1
-10
```
