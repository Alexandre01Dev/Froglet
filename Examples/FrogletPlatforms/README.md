# platform_tour

One Froglet code base for Windows, macOS, Linux, Android and iOS (`platforms desktop mobile`), calling each system
natively, the way Kotlin Multiplatform does with `expect`/`actual` and cinterop:

- **native APIs**: `system.flet` declares `ticks()` once, abstract, and binds it to Win32 (`GetTickCount64`) on
  `windows`, to Apple's Mach (`mach_absolute_time`) on `apple`, and to the C library (`clock`) on the other `unix`
  systems. `apple` is more precise than `unix`, so macOS and iOS take the Apple variant;
- **native commands**: `systemName()` runs one command per system, chosen by `when platform`, through `std.process`.
  `froglet.fletproj` requests it with `capability process`: without that line, `include std.process` is FLET4202.
  iOS starts no other program, so its arm answers without one;
- **every platform is checked at every compilation**: building on Linux also checks the Windows, macOS, Android and
  iOS programs, so a missing variant is an error on any machine.

The examples below run natively (`frog run`); they are on the `native` surface, which a browser does not run.

## Ticks from the system's own API

```froglet run surface=native
import system.{ticks};
print(ticks() >= 0)
```

```output
true
```

## The system's own command

On Linux:

```froglet run surface=native
import system.{systemName};
print(systemName())
```

```output
Linux
```

## The kernel family

```froglet run surface=native
import system.{kernel};
print(kernel())
```

```output
Linux
```

## Requesting what the code uses

Remove `capability process` from `froglet.fletproj` and `frog check` says, at the include:

```text
system.flet:1:9 FLET4202: 'std.process' uses the system's programs, started by std.process: add
'capability process "<why your app uses it>"' to froglet.fletproj.
```

Remove the `ios` arm of `systemName()`: `frog check` says that the `when platform` misses ios (FLET4140), on a Linux
machine, before anyone builds for iOS.
