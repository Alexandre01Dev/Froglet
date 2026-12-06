# Examples

One example per public declaration of `lilyframe.host`. They call the native library, so frogpkg shows them without
a Run button; `Packages/lilyframe/run-tests.sh` runs every `froglet run` block on each Froglet tier and compares what
it prints with the output shown. A view needs a page bundle written by LilyFrameDesktop, so the example that lays one
out is shown without running.

## `openBundle`, `View.layOut`, `View.title`

```froglet
import lilyframe.host.{View, openBundle};

match (openBundle("/srv/app/pond.lfb")) {
    Ok(opened) => {
        using var view = opened {
            match (view.layOut(1280.0, 800.0, 2.0)) {      // 1280 x 800 logical pixels on a 2x screen
                Ok(frame) => { print("${frame.items} quads, ${frame.clips} clips"); },
                Err(message) => { print(message); }
            }
            match (view.title()) {
                Ok(title) => { print(title); },
                Err(message) => { print(message); }
            }
            print(view.nextFrameIn());                     // null: nothing moves on its own
        }
    },
    Err(message) => { print(message); }
}
```

What it says when it cannot open one:

```froglet run
import lilyframe.host.{View, openBundle};

match (openBundle("/no/such/pond.lfb")) {
    Ok(opened) => { opened.dispose(); },
    Err(message) => { print(message); }
}
```

```output
the bundle could not be read, or the core refused its page: /no/such/pond.lfb
```

## `setColorScheme`, `setDevice`

```froglet run
import lilyframe.host.{ColorScheme, setColorScheme, setDevice};

print(setColorScheme(ColorScheme.Dark));
print(setDevice("ios", "mobile", true, true));
print(setDevice("toaster", null, false, false));
print(setDevice("linux", "desktop", false, false));
```

```output
Ok(true)
Ok(true)
Err(invalid argument)
Ok(true)
```

## `setSafeArea`

```froglet run
import lilyframe.host.{setSafeArea};

print(setSafeArea(47.0, 0.0, 34.0, 0.0));       // a phone's notch and home indicator
print(setSafeArea(0.0, 0.0, 0.0, 20000.0));     // past 10 000: refused, nothing changed
print(setSafeArea(0.0, 0.0, 0.0, 0.0));
```

```output
Ok(true)
Err(invalid argument)
Ok(true)
```

## `setMemoryBudget`, `governMemory`

```froglet run
import lilyframe.host.{setMemoryBudget, governMemory};

print(setMemoryBudget(-5));
print(setMemoryBudget(512));     // 512 MB, governed from this thread
print(governMemory());
print(setMemoryBudget(0));       // off
```

```output
Err(a budget is a number of MB, 0 or more)
Ok(true)
Ok(true)
Ok(true)
```

## `statusText`, `abiVersion`

```froglet run
import lilyframe.host.{statusText, abiVersion};
import lilyframe.host.lilyframe_host_raw.{LFH_WRONG_THREAD};

print(statusText(LFH_WRONG_THREAD));
print(abiVersion());
```

```output
called from another thread than the one that made it
3
```
