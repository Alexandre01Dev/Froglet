# greeting

One Froglet library over the phone's own language (FROGLET_SPEC.md §15.4.15):

- on **Android**, a JVM class called through the JNI glue Froglet generates;
- on **iOS**, a Swift type called through the C ABI shims Froglet generates.

The Froglet code is written once. Both glues also run on a desktop machine: that is how `ForeignBindingsTests`
checks this example, on a JVM and with Swift on Linux.

## The files

| File | What it is |
|---|---|
| `greeter.flet` | the contract: `greet(name)` and `isQuiet(hour)`, abstract |
| `greeter.android.flet` | android's implementation: `extern "kotlin:dev.froglet.greeting.Greeter"` |
| `greeter.ios.flet` | ios's implementation: `extern "swift:Greeter"` |
| `greeting.flet` | the library: `welcome(name, hour)`, Froglet code over the contract, shared by both phones |
| `android/dev/froglet/greeting/Greeter.java` | the JVM class the android externs call |
| `ios/Greeter.swift` | the Swift type the ios externs call |
| `host/main.c` | a stand-in for the application that loads the library and calls `greeting_welcome` |

On each platform, `greeter.android.flet` or `greeter.ios.flet` replaces `greeter.flet`, because the most precise file
wins (§15.4.4).

An extern names the class or type after `kotlin:` or `swift:`. `as` names the function when the Froglet name differs:

```froglet
extern "kotlin:dev.froglet.greeting.Greeter" fun jvmGreet(name: String): String as "greet"
extern "swift:Greeter" fun swiftGreet(name: String): String as "greet"
```

The extern's parameter names are the Swift argument labels, so the second line calls `Greeter.greet(name:)`.

## Building it

```bash
frog build --lib greeting.flet --target android --cc <ndk>/toolchains/llvm/prebuilt/<host>/bin/aarch64-linux-android24-clang
frog build --lib greeting.flet --target ios
```

`build/` then holds the library (`greeting.h`, `libgreeting.so` for Android) with the glue's C compiled in. It also
holds, under `bindings/`, the files that go to the application's own project:

- **android**:
  - `FrogletBindingsCheck.kt` fails the application's build when a function does not have the extern's types.
  - `FrogletBindingsStaticCheck.java` fails it when a function is not static. In Kotlin, `Greeter` is an `object` with
    `@JvmStatic` on each function.
- **ios**:
  - `FrogletBindings.swift` holds the shims.
  - The application's bridging header imports `froglet_foreign.h`.

## What it prints

`host/main.c` calls `welcome` four times. `welcome("Ada", 9)` returns `Hello, Ada!` from the platform's `greet`.
At 23:00 the platform's `isQuiet` is true, so Froglet's own code adds `(quietly)`. An empty name makes the
platform's code throw: Froglet sees FLET3106 with the exception's text, and the library reports it through its C API.

On a JVM (android's glue):

```text
welcome("Ada", 9) = Hello, Ada!
welcome("Grace", 23) = (quietly) Hello, Grace!
welcome("Zoë 🐸", 12) = Hello, Zoë 🐸!
welcome("", 9) failed: FLET3106 dev.froglet.greeting.Greeter.greet threw java.lang.IllegalArgumentException: a name is needed
```

With Swift (ios's glue):

```text
welcome("Ada", 9) = Hello, Ada!
welcome("Grace", 23) = (quietly) Hello, Grace!
welcome("Zoë 🐸", 12) = Hello, Zoë 🐸!
welcome("", 9) failed: FLET3106 Greeter.greet threw emptyName
```

`expected-jvm.txt` and `expected-swift.txt` hold these outputs, and the tests compare each run with them.
- The JVM run uses the JDK's `libjvm`, `-Xcheck:jni`, AddressSanitizer and UndefinedBehaviorSanitizer.
- The Swift run uses `swiftc`, found through `FROGLET_SWIFTC` or the PATH, with AddressSanitizer and LeakSanitizer.

Without these tools, the tests only check that the example compiles for both phones and gets its glue.
