# platform_tour

One Froglet code base for Windows, macOS, Linux, Android and iOS (`platforms desktop mobile`), calling each system
natively, the way Kotlin Multiplatform does with `expect`/`actual` and cinterop:

- **native APIs**: `system.flet` declares `ticks()` once, abstract, and binds it to Win32 (`GetTickCount64`) on
  `windows`, to Apple's Mach (`mach_absolute_time`) on `apple`, and to the C library (`clock`) on the other `unix`
  systems. `apple` is more precise than `unix`, so macOS and iOS take the Apple variant;
- **native commands**: `systemName()` runs one command per system, chosen by `when platform`, through `std.process`.
  `froglet.fletproj` requests it with `capability process`: without that line, `include std.process` is FLET4202.
  iOS starts no other program, so its arm answers without one;
- **device capabilities**: `locationStatus()` asks `std.permissions` about the position, which `froglet.fletproj`
  requests with a reason; `frog build --print-native-files` writes that reason into each system's files;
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

## Asking for a device capability

`froglet.fletproj` asks for the position with `capability location "Shows the weather where you are."`. At run time,
`std.permissions` says what the system answers:
- on a desktop, which asks nothing, `"granted"`;
- on a phone, `"prompt"` until the user has been asked, then `"granted"` or `"denied"`.

```froglet run surface=native
import system.{locationStatus};
var status = locationStatus()
print("location: " + status)
```

```output
location: granted
```

## The systems' files

`frog build --target ios --print-native-files` writes `.frog/build/ios/Info.plist`. Among its keys are the app's
identity and the reason the user is shown:

```xml ios Info.plist
<key>CFBundleIdentifier</key>
<string>dev.froglet.platformtour</string>
<key>NSLocationWhenInUseUsageDescription</key>
<string>Shows the weather where you are.</string>
```

`--target android` writes `.frog/build/android/AndroidManifest.xml`, with the permissions the position needs:

```xml android AndroidManifest.xml
<uses-permission android:name="android.permission.ACCESS_COARSE_LOCATION" />
<uses-permission android:name="android.permission.ACCESS_FINE_LOCATION" />
```

## Requesting what the code uses

Remove `capability process` from `froglet.fletproj` and `frog check` says, at the include:

```text
system.flet:1:9 FLET4202: 'std.process' uses the system's programs, started by std.process: add
'capability process "<why your app uses it>"' to froglet.fletproj.
```

Remove the `ios` arm of `systemName()`: `frog check` says that the `when platform` misses ios (FLET4140), on a Linux
machine, before anyone builds for iOS.
