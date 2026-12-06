# Examples

One example per public declaration of `lilyframe.webview`. They call the native library, so frogpkg shows them
without a Run button; `Packages/lilyframe/run-tests.sh` runs each on every Froglet tier and compares what it prints
with the output shown.

## `newLife`, `Life.step`, `Life.state`, `Life.deadline`

```froglet run
import lilyframe.webview.{Life, newLife};

match (newLife()) {
    Ok(made) => {
        using var life = made {
            print(life.step(0.0, false), life.state());     // hidden: nothing is made
            print(life.step(1.0, true), life.state());      // first shown: make it
            print(life.step(2.0, false), life.deadline() ?? -1.0);  // hidden at 2: suspended at 7
            print(life.step(7.0, false), life.state());
        }
    },
    Err(message) => { print(message); }
}
```

```output
Nothing Cold
Create Live
Nothing 7
Suspend Suspending
```

## `Life.note`

```froglet run
import lilyframe.webview.{Life, LifeEvent, newLife};

match (newLife()) {
    Ok(made) => {
        using var life = made {
            life.step(0.0, true);
            life.step(1.0, false);
            life.step(6.0, false);                          // Suspend
            life.note(6.0, LifeEvent.SuspendFailed);
            print(life.state(), life.step(7.0, false));     // tried again 5 s later, not at once
            print(life.step(11.0, false));
            life.note(11.0, LifeEvent.Suspended);
            life.note(12.0, LifeEvent.Navigate);            // a script needs it
            print(life.step(12.0, false));
        }
    },
    Err(message) => { print(message); }
}
```

```output
Live Nothing
Suspend
Resume
```

## `Life.remember`, `Life.address`, `Life.scroll`

```froglet run
import lilyframe.webview.{Life, Command, LifeEvent, Scroll, newLife};

match (newLife()) {
    Ok(made) => {
        using var life = made {
            life.step(0.0, true);
            life.step(1.0, false);
            life.step(6.0, false);
            life.note(6.0, LifeEvent.Suspended);
            Command c = life.step(61.0, false);             // hidden 60 s: unload it
            print(c);
            life.remember("https://example.com/pond", Scroll(x: 0.0, y: 420.0));
            print(life.step(90.0, true));                   // shown again
            print(life.address(), life.scroll().y);
        }
    },
    Err(message) => { print(message); }
}
```

```output
Unload
Restore
https://example.com/pond 420
```

## `Life.watching`

```froglet run
import lilyframe.webview.{Life, newLife};

match (newLife()) {
    Ok(made) => {
        using var life = made {
            print(life.watching());     // cold: nothing to watch until it is shown
            life.step(0.0, true);
            print(life.watching());
        }
    },
    Err(message) => { print(message); }
}
```

```output
false
true
```

## `unavailable`, `abiVersion`

```froglet run
import lilyframe.webview.{unavailable, abiVersion};

String? why = unavailable();
print(why == null || why != "");    // null where a view can start, a reason elsewhere
print(abiVersion());
```

```output
true
1
```
