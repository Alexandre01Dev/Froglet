# Examples

One example per public declaration of `lilyframe.jsbridge`, each a whole program with what it prints. They call the
native library, so frogpkg shows them without a Run button: run one with `frog run` in a project that added the
package. `Packages/lilyframe/run-tests.sh` runs every one on each Froglet tier and compares what it prints with the
output shown.

## `open`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(32 * 1024 * 1024, 0, false)) {   // 32 MiB of heap, the default stack, no DOM
    Ok(made) => {
        using var world = made {
            print("a world");
        }
    },
    Err(message) => { print(message); }
}
match (open(-1, 0, false)) {
    Ok(made) => { made.dispose(); },
    Err(message) => { print(message); }
}
```

```output
a world
a memory limit or a stack size is a number of bytes, 0 or more
```

## `World.eval`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            match (world.eval("[1, 2, 3].map(x => x * 2)")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
            match (world.eval("({ pond: 'lily' })")) {
                Ok(value) => { print(value); },          // String() of an object
                Err(message) => { print(message); }
            }
            match (world.eval("null.frog")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message.contains("TypeError")); }
            }
        }
    },
    Err(message) => { print(message); }
}
```

```output
2,4,6
[object Object]
true
```

## `World.evalModule`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            match (world.evalModule("export const frogs = 12; globalThis.counted = frogs;", "pond.js")) {
                Ok(value) => { print("module ran"); },
                Err(message) => { print(message); }
            }
            match (world.eval("counted")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
        }
    },
    Err(message) => { print(message); }
}
```

```output
module ran
12
```

## `World.call`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            world.eval("globalThis.croak = name => name + ' says ribbit'");
            match (world.call("croak", "Ada")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
            match (world.call("sing", "")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
        }
    },
    Err(message) => { print(message); }
}
```

```output
Ada says ribbit
no such function
```

## `World.setBudget`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            world.setBudget(50);                      // 50 ms a call
            match (world.eval("for (;;) {}")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
            match (world.eval("'still here'")) {      // the world goes on
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
        }
    },
    Err(message) => { print(message); }
}
```

```output
the time budget ran out
still here
```

## `World.grant`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            match (world.grant("{\"net\": {\"allow\": [\"https://example.com\"]}}")) {
                Ok(granted) => { print(granted); },
                Err(message) => { print(message); }
            }
            world.eval("1 + 1");
            match (world.grant("{}")) {                 // something ran: grants never change after
                Ok(granted) => { print(granted); },
                Err(message) => { print(message); }
            }
        }
    },
    Err(message) => { print(message); }
}
```

```output
true
too late: something already ran in this world
```

## `World.runJobs`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            world.eval("globalThis.log = []; Promise.resolve('hop').then(v => log.push(v))");
            match (world.eval("log.length")) { Ok(value) => { print(value); }, Err(message) => { print(message); } }
            match (world.runJobs()) { Ok(ran) => { print(ran); }, Err(message) => { print(message); } }
            match (world.eval("log.join()")) { Ok(value) => { print(value); }, Err(message) => { print(message); } }
        }
    },
    Err(message) => { print(message); }
}
```

```output
0
1
hop
```

## `World.memoryUsed`, `World.pending`, `World.bytecodeHits`

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, false)) {
    Ok(made) => {
        using var world = made {
            Int before = world.memoryUsed();
            world.eval("globalThis.pads = new Array(50000).fill('lily')");
            print(world.memoryUsed() > before);
            print(world.pending());                   // no worker has news
            print(world.bytecodeHits());              // nothing was compiled to bytecode
        }
    },
    Err(message) => { print(message); }
}
```

```output
true
false
0
```

## A world with the DOM

```froglet run
import lilyframe.jsbridge.{World, open};

match (open(0, 0, true)) {
    Ok(made) => {
        using var world = made {
            // No page is loaded: document.body is null, elements are made and read on their own.
            world.eval("globalThis.p = document.createElement('p'); p.textContent = 'twelve frogs'");
            match (world.eval("p.tagName + ': ' + p.textContent")) {
                Ok(value) => { print(value); },
                Err(message) => { print(message); }
            }
        }
    },
    Err(message) => { print(message); }
}
```

```output
P: twelve frogs
```

## `abiVersion`, `engineVersion`, `sourceStamp`

```froglet run
import lilyframe.jsbridge.{abiVersion, engineVersion, sourceStamp};

print(abiVersion());
print(engineVersion().indexOf(".") > 0);          // "0.18.0" for quickjs-ng 0.18.0
print(sourceStamp() == "unknown" || sourceStamp().length >= 40);
```

```output
1
true
true
```

## The C API underneath

```froglet run
import lilyframe.jsbridge.lilyframe_jsbridge_raw.*;

print(lfjs_abi_version() == LFJS_ABI_VERSION);
```

```output
true
```
