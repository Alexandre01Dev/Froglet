# Froglet across platforms: per-platform components and system settings

*Branch `feat/froglet-platforms`, VM `agents`, 2026-12-03. The specification is `FROGLET_SPEC.md` §15.4. This
document gives its reasons, the prior art, where it lands in the code, the capability table and the plan of lots.
Nothing is implemented: the syntax waits for the answers in `docs/platforms/QUESTIONS.md`.*

> **Names, since 2026-12-03 (QUESTIONS.md Q15, Q16):** the families `pc` and `phone` of §0 to §9 are now `desktop`
> and `mobile`, and the kernel families `apple` and `unix` join them (§11).

## 0. In short

The request (2026-12-02): declare a component per platform category, have the compiler require an implementation
only for the platforms the project targets, then set the system settings (permissions, iOS, Android, Windows) from
one place.

**What we do, starting from what exists:**

1. **Names.** `windows macos linux android ios web`, the families `pc` and `phone`, the target `native`. These are
   the values `std.platform.name()` and `data-platform` already give.
2. **The manifest.** One line, `platforms pc phone`. Without that line nothing changes for existing projects.
3. **Files.** `name.ios.flet`, `name.phone.flet` and so on. They generalize `name.web.flet` and `name.native.flet`,
   which already exist (§15.3). The most specific file wins, and the contract is checked.
4. **Declarations.** `abstract fun` in a module gives the contract. Variants carry `@platform(phone)`, and the most
   specific one wins. `abstract` is already a keyword, and it is the user's own word ("an automatic abstract
   system"). `@Name(...)` is already in the base grammar.
5. **`when platform { ios => … pc, web => … }`**, checked as exhaustive against the manifest.
6. **One compilation checks every targeted platform**, then generates code for one of them. A missing Linux
   implementation is therefore seen from Windows.
7. **Capabilities.** We take the `capability <name> …` line that LilyFrame hosts already read (`grants.rs`) and add
   the device capabilities with their reason: `capability camera "…"`. At run time, `std.permissions` asks for them.
8. **Settings.** `app <key>` lines (identity) and `<platform> <key> <value>` lines. This is the form FrogWeb already
   uses for `web route …`. Fragments go in `platforms/<platform>/`. Info.plist, AndroidManifest and the other files
   are always generated, never written by hand.

**What differs from the starting proposal, and why:**

| Proposal | Here | Why |
|---|---|---|
| families `desktop` / `mobile` | `pc` / `phone` | `mobile`, `tablet` and `desktop` already name the **form factor**, chosen at run time. They are in `std.platform.form()`, in `data-form-factor`, in the `.mobile.fletx` files of the `.fletx` plan validated on 2026-12-01, in the planned MOSS blocks and in the `froglet-mobile` variants of the language registry. One word would have had two meanings: on an iPad, `@platform(mobile)` would be true and `isMobile()` false. `pc` and `phone` are the user's own words. |
| `expect` / `actual` | `abstract fun` + `@platform(...)` | No new keyword: `abstract` already exists for methods, `@Name(...)` already exists, and extensions already attach an annotation to a declaration (`FletExtensionLowerer`). |
| a `platform android` file header | `name.android.flet` | Per-target files already exist and are implemented (`FletBuildTarget.ResolveSourceFile`). Generalizing them costs a few dozen lines. |
| `web` later | `web` now | It is already a target, a value of `name()` and a file suffix. Leaving it out would have cost extra work. |
| `capability camera "reason"` | kept as is | LilyFrame already has the `capability` line, in the same form (words, double quotes, `off`). The word `capabilities` (plural) stays the package sandbox. |
| `[ios]` sections | `ios <key> <value>` lines | The manifest is read line by line and the first word decides the line. For the web, FrogWeb already has `web target …` and `web route …`. |
| `when platform`: the most specific wins | arms are disjoint | For declarations, "the most specific wins" comes from their number. In a `when`, overlapping arms would be read top-down like a `match`, and the reader would be misled. With disjoint arms the order no longer matters. |
| two twin compilers | one Froglet compiler (C#) | `native/lilyframe-compiler` is LilyFrame's HTML/CSS compiler, not a Froglet compiler. I searched the 332 branches of LilyFrame and every repository on the VM: the Rust code only **reads** `froglet.fletproj` (`project.rs`, `grants.rs`) and loads the libraries `frog build --lib` produces. |

## 1. What already exists (read on 2026-12-03)

**Language and compiler (C#, `master` 0fd32691):**

- **`FletBuildTarget`** (`Froglet/Hosting/FletBuildTarget.cs`, 52 lines):
  - the targets `Native` and `Web`;
  - `ResolveSourceFile` (:38-52) replaces `name.flet` with `name.<target>.flet` when that file exists;
  - its caller is `SourceModuleGraph.TryLocateModule` (`Compilation/SourceModuleGraph.cs:1326`);
  - the target is chosen by `FletHostBuilder.ForTarget` (:115).
- **`std.platform`** (`StandardLibrary/Platform/StandardPlatformModule.cs`):
  - the module is Froglet source generated per target (`TextFor` :60-96, key `std.platform:2:<target>`);
  - `NativeSystem()` (:48-53) reads the OS with `OperatingSystem.Is…`;
  - in C, `FletCDom.cs:525-560` defines `FROGLET_PLATFORM_SYSTEM` from `__ANDROID__`, `_WIN32`, `TARGET_OS_IPHONE`
    and `__linux__`;
  - on the web, the module is called `webplatform` (`FletWebCompiler.cs:392`).
- **`@Name(args)` annotations**:
  - the generic parser is in `Parsing/Parser.Extensions.cs:333-383` (`ParseAnnotationStatement`); only `allow` and
    `symbol` take a positional argument there (:349-358);
  - they attach to the next declaration in `Extensions/FletExtensionLowerer.cs:140-175`; an orphan annotation is
    FLET1713;
  - `IsBuiltInAnnotation` (:434) knows only `allow` and `symbol`;
  - reserved names are in `FletPackageLimits.cs:139,146` (FLET1744);
  - each of the two built-in annotations has its own processor: `FletAllowAnnotationProcessor.cs` and
    `C/FletCLibraryExports.cs:125`.
- **`abstract`** is a lexer keyword (`SyntaxFacts.cs:35`), accepted today before `class`/`struct` (`Parser.cs:95`)
  and on methods (`Parser.cs:795-802`). Not yet at module scope.
- **The manifest** (`ProjectSystem/FletProjectManifestLoader.cs`, 567 lines):
  - read line by line, and the first word decides;
  - the built-in words are in `BuiltInKeywords` (:139-140), and an unknown word is FLET1501;
  - hosts claim their words through `IFletManifestDirectiveProvider` (FrogWeb does so for `web`).
- **Package capabilities** (`FletCapabilities.cs`):
  - `net fs process env ffi`, checked when compiling (FLET1736 and FLET1737);
  - on the module side, the field is `FletModuleInfo.Capability`.
- **`frog build`** (`Tools/FrogCli/Cli.Build.cs:17-43`, `CliArguments.cs:14-24`):
  - `--lib [--static|--shared] [--cc]`, or `--target web`;
  - `--target` accepts only `native` and `web`;
  - no Android or iOS packaging; cross-compiling goes only through `--cc`.
- **The language server**:
  - `FrogletAnalyzer.cs:57-65,233` picks the target from the file name;
  - the variants `froglet-web`, `froglet-native`, `froglet-mobile`, `froglet-tablet` and `froglet-desktop` are in
    `Editors/Languages/*/language.json`. The last three name the form factor, and only the editor uses them.
- **Corpora**: `Tests/Froglet.Corpus` (98 programs, VM against IL, `corpus.json` format 1), plus the cases
  `Tests/Froglet.Js.Tests/Web/dom/<case>/`, copied into LilyFrame (`expected.txt` line by line).

**LilyFrame (Rust, `origin/main` 4106db52):**

- **`lilyframe-host/src/project.rs`**:
  - it reads `froglet.fletproj`, but only `dependency` and `native <lib> <rid> <path>`;
  - its `platform()` returns a RID `win`, `osx` or `linux`.
- **`lilyframe-host/src/grants.rs`**:
  - it reads `capability <name> [words…]` lines (`fs`, `fs-read`, `pty`, `node`, `clipboard-*`, `trusted-bytecode`,
    `open-external`, `plugin`, `froglet-native`, plus `net` and `storage` for the JS bridge);
  - unknown names are **ignored**;
  - a line is a request, granted only after the user approves it at first start (`approvals.rs`,
    `froglight/src/main.rs:553-565`).
- **`lilyframe-host/src/froglet.rs:97-113`**: `PLATFORM` comes from `cfg!(target_os)`, and `FORM_FACTOR` is
  `"desktop"`.
- **`lilyframe-compiler/src/device.rs:35-37`**: `PLATFORMS = android ios windows macos linux web` and
  `FORM_FACTORS = mobile tablet desktop`. These are exactly the spec's names.
- **MOSS** (`src/LilyFrame.Style/Moss/Semantics/MossPlatforms.cs:15`):
  - the existing blocks are `@windows @macos @linux @windows10 @windows11 @web @native`;
  - the `.fletx` plan §3.3 adds `@mobile @tablet @desktop @android @ios`, which are form factors and OSes.

**Mobile and packaging** (no notion of permission anywhere):

| Where | What | Written how |
|---|---|---|
| `Mobile/Android/FrogEngine.Android.Sample` (C#, net10.0-android) | `AndroidManifest.xml` | by hand: GLES3, no permission |
| `Mobile/iOS/FrogEngine.iOS.Sample` (a draft, never built) | `Info.plist` | by hand: devices, orientations; no usage description, no entitlements |
| lilyframe `native/froglight/android/` | `AndroidManifest.xml` | by hand; `build_apk.sh` (aapt2, min SDK 30, target 36, apksigner) |
| `Tools/FrogEditor/app.manifest`, `Tools/LilyFrameDesktop/app.manifest`, `froglight.manifest` | Windows manifests | by hand; **none declares Common Controls 6** |
| `build/package-macos.sh:57`, `unbound-electron/lib/app-bundle.cjs` | `Info.plist` | heredoc or JS |
| `build/package-linux.sh` | — | no `.desktop` file |
| `build/package-windows.ps1` | — | Inno Setup; no MSIX, no Flatpak |

The applications' identities are hard-coded in each place. That is the problem "continuous native generation"
solves (§2, Expo).

## 2. Prior art

Every source was opened on 2026-12-03. **[NV]** means not verified on an official page.

### Kotlin Multiplatform

- **Mechanism.**
  - `expect` declares without a body in `commonMain`, and each platform source set gives an `actual`.
  - The default hierarchy template creates `native`, then `apple`, then `ios`… according to the declared targets.
    Each source set sees only the API common to its targets.
  - `expect`/`actual` classes are **in beta**. The docs advise interfaces with `expect` functions, or dependency
    injection.
- **Pain points.**
  - A missing `actual` is only seen when compiling the target concerned.
  - The IDE and the compiler can resolve one call differently. Kotlin 2.5 adds a separate compilation [NV: the
    JetBrains post returned 403].
- **We take** contract functions, completeness checked per target, and the hierarchy.
- **We refuse** varying classes, and checking limited to the target being compiled.
- Sources:
  - https://kotlinlang.org/docs/multiplatform/multiplatform-expect-actual.html
  - https://kotlinlang.org/docs/multiplatform/multiplatform-hierarchy.html
  - https://kotlinlang.org/docs/multiplatform/multiplatform-discover-project.html

### Swift

- **Mechanism.**
  - `#if os(iOS)`, `canImport(UIKit)` and `targetEnvironment(simulator)`. Inactive branches are parsed, but their
    types are not checked.
  - `@available(iOS 17, macOS 14, *)` and `if #available`: calling an API unavailable for the deployment target is a
    compile error.
- **We take** availability as a fact the compiler checks. It is the strongest idea in the prior art, and our
  FLET4123 comes from it.
- **We refuse** textual `#if`, whose dead branches rot unseen.
- Sources:
  - https://docs.swift.org/swift-book/documentation/the-swift-programming-language/statements/
  - the source: https://github.com/swiftlang/swift-book/blob/main/TSPL.docc/ReferenceManual/Statements.md
  - and `Attributes.md`, `ControlFlow.md` ("Checking API Availability")

### Rust

- **Mechanism.**
  - `#[cfg(target_os = "…")]`, combined with `all`, `any` and `not`. A false form is **removed before type
    checking**.
  - `cfg!()` is `true` or `false`, and both branches stay checked.
  - check-cfg (since Rust 1.80) reports unknown names, but only in reachable code.
- **We take** a closed, checked vocabulary with suggestions.
- **We refuse** removal before checking as the only mechanism: other targets' code is checked only when compiling
  for them.
- Sources:
  - https://doc.rust-lang.org/reference/conditional-compilation.html
  - https://doc.rust-lang.org/rustc/check-cfg.html
  - https://blog.rust-lang.org/2024/05/06/check-cfg/

### Flutter

- **Mechanism.**
  - `MethodChannel` names the method with a string. Pigeon generates typed bindings.
  - Federated plugins are split into three packages: the app-facing one, the interface and the implementations. The
    app-facing package endorses one implementation per platform (`flutter.plugin.platforms.<os>.default_package`).
  - pub.dev infers platforms from the import graph. A `platforms:` field in the pubspec overrides it.
- **Pain points.**
  - A missing platform is found at run time (`MissingPluginException`).
  - Method names are strings.
- **We take** the explicit contract, the readable list of platforms and the registry badges.
- **We refuse** string-keyed channels and finding gaps at run time.
- Sources:
  - https://docs.flutter.dev/platform-integration/platform-channels
  - https://docs.flutter.dev/packages-and-plugins/developing-packages
  - https://dart.dev/tools/pub/pubspec
  - https://pub.dev/help/scoring

### .NET MAUI

- **Mechanism.**
  - The `Platforms/<OS>/` folder is compiled only for its OS.
  - The `*.Android.cs` and `*.iOS.cs` conventions are turned on by hand with MSBuild blocks.
  - `#if ANDROID`.
  - `partial` members must be implemented "on all platforms you're targeting".
  - The shared identity of the `.csproj` is merged into the native manifest. Permissions are written by hand in
    `AndroidManifest.xml`, `Info.plist` and `Package.appxmanifest`.
- **Pain points.**
  - CS8795 only appears when compiling the framework concerned.
  - The knowledge of permissions is written three times.
  - A forgotten Windows capability fails silently.
- **We take** partial declarations refused when one half is missing, and the shared identity merged into the
  manifests.
- **We refuse** per-platform manifests edited by hand.
- Sources:
  - https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/single-project
  - https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/configure-multi-targeting
  - https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/invoke-platform-code
  - https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/appmodel/permissions

### Expo and React Native

- **Mechanism.**
  - **CNG**: `npx expo prebuild` generates `android/` and `ios/`, which are in `.gitignore`, and `--clean`
    regenerates them.
  - The config `ios.infoPlist`, `ios.entitlements`, `android.permissions` and `android.blockedPermissions`.
  - Config plugins (`withInfoPlist`, `withAndroidManifest`). The `expo-camera` plugin adds
    `NSCameraUsageDescription` and `CAMERA`.
  - On the React Native side, the files `X.ios.js`, `X.android.js` and `X.native.js`.
- **Pain points.**
  - A native edit is lost at the next prebuild.
  - "Dangerous" mods work with regular expressions.
  - TypeScript checks that `X.ios.tsx` and `X.android.tsx` agree only with one tsconfig per platform
    (`moduleSuffixes`).
- **We take** continuous generation of the manifests, and libraries that bring their own permissions.
  `android.blockedPermissions` becomes `tools:node="remove"` in a fragment here.
- **We refuse** arbitrary code as the extension point, and unchecked file pairs: here the module contract is
  checked (FLET4120).
- Sources:
  - https://docs.expo.dev/workflow/continuous-native-generation/
  - https://docs.expo.dev/versions/latest/config/app/
  - https://docs.expo.dev/config-plugins/introduction/
  - https://docs.expo.dev/versions/latest/sdk/camera/
  - https://reactnative.dev/docs/platform-specific-code

### Tauri 2

- **Mechanism.**
  - The files `src-tauri/capabilities/*.json` carry `identifier`, `windows`, `permissions` and
    `platforms: ["iOS","android"]`.
  - Permissions `<plugin>:<name>` have scopes.
  - The `bundle` section is split per OS: `macOS.entitlements`, `iOS.developmentTeam`, `android.minSdkVersion`,
    `windows.wix` or `nsis`, `linux.deb`.
  - `tauri.<os>.conf.json` is merged by JSON Merge Patch. On mobile, `gen/android` and `gen/apple` are generated,
    and `Info.ios.plist` is merged into the plist.
- **Pain points.** A maintainer writes it: "There is no automatic mapping between capability and
  AndroidManifest.xml permissions" (PR #9311, an open draft). There are two unconnected permission systems.
- **We take** per-platform scoping of capabilities, written merge rules and generated files.
- **We refuse** two separate permission systems. Here **one** `capability` line serves both the LilyFrame host's
  approval and the OS manifests.
- Sources:
  - https://v2.tauri.app/security/capabilities/
  - https://v2.tauri.app/reference/config/
  - https://v2.tauri.app/develop/configuration-files/
  - https://github.com/tauri-apps/tauri/pull/9311

### Go and Haxe

- **Go.**
  - `//go:build linux && !android`, and the suffixes `_linux.go` and `_windows_amd64.go`.
  - `android` also matches `linux`.
  - Nothing checks the other OSes.
  - https://pkg.go.dev/cmd/go#hdr-Build_constraints
- **Haxe.**
  - `#if js … #elseif cpp … #end`.
  - Inactive branches are parsed but not typed.
  - https://haxe.org/manual/lf-condition-compilation.html

### Summary

| System | Where per-platform code lives | Other platforms checked? | Missing implementation | OS manifests |
|---|---|---|---|---|
| KMP | declarations in per-platform folders | common code yes; an `actual` only when its target compiles | error, for that target | native tools, by hand |
| Swift | `#if` + `@available` | `#if` no; `@available` yes | when compiling that platform | Xcode, by hand |
| Rust | `cfg` | no | unresolved name, for that target | — |
| Flutter | federated packages | Dart yes; native no | at run time | by hand |
| .NET MAUI | folders, suffixes, `#if`, `partial` | when compiling the framework | CS8795, for that framework | by hand + merged identity |
| Expo / RN | `.ios.js` files, `Platform.select` | no (except `moduleSuffixes`) | bundler or run time | **generated** |
| Tauri 2 | `cfg`, capabilities, per-OS config | no | at run time (IPC denied) | generated, Android permissions by hand |
| **Froglet (here)** | `name.ios.flet` files, `@platform`, `when platform` | **yes, every targeted platform at every compilation** | **an error at every compilation, from any machine** | **generated** from the manifest + fragments |

Three strong ideas stand out: Swift's availability, KMP's completeness and Expo's generation. Froglet combines them
and adds what none of the systems studied has: checking every platform at every compilation. That is possible
because selection is a pure function, a program compiles in a few milliseconds, and there are only six platforms.

## 3. Design decisions

1. **Three axes, three moments.**
   - Target and platform are fixed when compiling, the form factor at run time.
   - A form factor is never a platform name (FLET4101 explains it).
   - The platform names are those the whole ecosystem already uses: `device.rs`, `froglet.rs`, `std.platform` and
     MOSS.
2. **Validity is defined by selection.** A project is valid if the program selected for each targeted platform is
   valid. The definition is declarative, and the implementation only has to honour it. It gives, for free:
   - completeness (a gap is a name absent from one platform's program);
   - availability (FLET4123);
   - an unchanged type checker: it never sees `@platform` or `when platform`.
3. **Three rules span platforms**, so that a call means the same thing everywhere: one signature per group, one
   contract per module, one type per value `when`.
4. **Without a `platforms` line, only the compiled platform is targeted.** Nothing breaks: the FrogWeb examples,
   the Studio projects and the packages compile as they are.
5. **Types are restricted, never varied**, as Kotlin advises for its `expect` classes, still in beta. A class that
   differs per platform goes through a per-platform file or an interface.
6. **"The most specific wins"** applies to declaration variants (platform, then family, then target, then base).
   For files the question does not arise: at each level, only one name covers a platform. For `when`, arms are
   disjoint.
7. **Capabilities: two words, two questions.**
   - `capabilities` says how far a package's code may reach (supply chain). The word already exists.
   - `capability` says what the application asks of the system. That word already exists too: LilyFrame hosts read
     it.
   - A package that reaches the camera declares `capabilities camera`, the lock grants it, and the project keeps
     its `capability camera "…"` line. `frog add` announces all of it.
8. **Continuous generation.**
   - Native files go in `.frog/build/<platform>/`, at every build, and come out byte-identical.
   - The manifest says the essentials. Fragments say the rest, with written merge rules (§15.4.9).
   - A fragment cannot remove what a capability requires (FLET4223).
9. **A Windows `.exe` manifest** always declares Common Controls 6, `supportedOS` Windows 10/11, `asInvoker`,
   PerMonitorV2, `longPathAware` and UTF-8. École ACE's renderer selection dialog did not appear because Common
   Controls 6 was missing. Today none of the three Windows manifests in the repository declares it (§1).
10. **There is only one compiler to change.** The Rust code only reads the manifest, and it already tolerates
    unknown capability names.

## 4. Implementing selection: N passes first, one pass later

**Version 1 (recommended): one checking compilation per targeted platform.**

- Selection is a pre-pass over the lowered tree:
  1. it resolves the files;
  2. it keeps one declaration per group;
  3. it replaces each `when`.
- Then the compilation runs as today, once per targeted platform. Code generation happens only for the compiled
  platform.
- Diagnostics are deduplicated by (code, file, span, message), with the platforms concerned appended.
- **The cost is N analyses**, with N ≤ 6. The 98-program corpus compiles in milliseconds per program. The largest
  known Froglet project, scalpel v3 (about 2,050 lines), would stay under a second for six platforms. **To be
  measured in lot P1.**
- Decisive advantage: **the type checker and the backends do not change**.

**Version 2 (later, if the language server needs it): one pass with platform sets.**

- Each declaration and each region gets a six-bit mask.
- Common code is checked once. A variant is checked under its own mask.
- A call is accepted if the region's mask is included in the callee's availability mask.
- The diagnostics must stay those of the definition. The conformance corpus is there to check it.

## 5. Where it lands in the code, file by file

Estimates are in agent-days and include the tests. Tests come with the work: unit tests, differential tests across
the VM, IL and C when selection changes the program, a regression test per bug, and seeded fuzzing for every
fragment reader.

### C# compiler and tools

| File | Change | Lot | Size |
|---|---|---|---|
| **new** `Froglet/Hosting/FletPlatform.cs` | names, the tree, levels, `Covers(name, platform)`, `Parse`, suggestions (edit distance + a table `macOS`→`macos`, `mobile`→`phone`…) | P1 | 150 lines |
| `Froglet/Hosting/FletBuildTarget.cs:38-52` | `ResolveSourceFile(path, platform)`: the chain `ios` → `phone` → `native` → base; reports a module with no file for the platform | P1 | 40 lines |
| `Froglet/Hosting/FletHostBuilder.cs:115` | `ForPlatform(name)`; `AddModuleInterface(path)`; `AddCapability(name)` | P1, P2, P4 | 80 lines |
| `Froglet/ProjectSystem/FletProjectManifestLoader.cs:139` | the `platforms` line (FLET4101, 4102, 4111); the words `platforms capability app windows macos linux android ios` reserved | P1, P4 | 120 lines |
| `Froglet/ProjectSystem/FletProjectManifest.cs` | `Platforms`, `Capabilities`, `AppSettings` | P1, P4 | 40 lines |
| `Froglet/Compilation/SourceModuleGraph.cs:1326` | `TryLocateModule` with the platform; FLET4121; listing untargeted sibling files (FLET4110); one graph per platform | P1 | 150 lines |
| `Froglet/Compilation/FletCompilation.cs` | a loop over the targeted platforms, deduplication, generation for one only; FLET4103 | P1 | 150 lines |
| **new** `Froglet/Compilation/FletModuleContract.cs` | comparing the exports of two files (FLET4120) | P1 | 250 lines |
| `Froglet/StandardLibrary/Platform/StandardPlatformModule.cs:100` | the generated module's key includes the platform; `name()` unchanged | P1 | 20 lines |
| `Tools/FrogCli/Cli.Build.cs:17-43`, `CliArguments.cs:14-24` | `--target <platform>`; `frog check` checks every platform | P1 | 80 lines |
| `Froglet/Parsing/Parser.cs:95` | `abstract fun` at module scope, and after `export` | P2 | 40 lines |
| `Froglet/Parsing/Parser.Extensions.cs:349` | `platform` takes positional arguments | P2 | 10 lines |
| `Froglet/Extensions/FletExtensionLowerer.cs:434,465-531` | `platform` becomes a built-in annotation, attached to functions, externs, variables and types; FLET4126 | P2 | 60 lines |
| `Froglet/Extensions/FletPackageLimits.cs:139,146` | `platform` reserved (FLET1744) | P2 | 5 lines |
| **new** `Froglet/Compilation/FletPlatformSelector.cs` | groups, levels, the choice (FLET4122, 4124, 4125, 4127); keeps track of what it removes, for FLET4123 | P2 | 400 lines |
| name resolution (`BytecodeCompiler.cs` and the "unknown function/variable/type" messages) | if selection removed the name, FLET4123 with its platforms instead of the generic error | P2 | 80 lines |
| `Froglet/Hosting/FletModuleInfo.cs`, `FletNativeFunctionInterface`, `FletNativeMemberInterface` | `Platforms` | P2 | 60 lines |
| `Froglet.Generators` (attributes `[FletModule]`…) | `Platforms = "phone"` → descriptors and `.fleti` | P2 | 120 lines |
| `FletLibraryInterfaceGenerator`, `Tools/FrogletLanguageServer/Engine/InterfaceFileReader.cs` | `@platform` in `.fleti` files | P2 | 80 lines |
| `Froglet/Parsing/Parser.cs` (expressions and statements) + a `WhenPlatformSyntax` node | `when platform { … }` | P3 | 150 lines |
| `FletPlatformSelector.cs` | choosing the arm, FLET4140 to 4142, the common type (FLET1299) | P3 | 120 lines |
| **new** `Froglet/ProjectSystem/FletAppSettings.cs` + `platform-settings.json` (the schema as data) | the `app` and `<platform>` lines, FLET4210 to 4214 | P4 | 350 lines |
| **new** `Froglet/ProjectSystem/FletDeviceCapabilities.cs` | the capability table, `capability`, FLET4201 to 4207; the link to `FletModuleInfo.Capability` (already there) | P4 | 300 lines |
| `Froglet/ProjectSystem/FletCapabilities.cs` | the package vocabulary extended to device names | P4 | 30 lines |
| **new** `Froglet/StandardLibrary/Permissions/` | `std.permissions` (contract; VM: `"granted"` on desktop; C and JS follow the same table, as `std.dom` does) | P4 | 250 lines |
| **new** `Tools/FrogCli/NativeFiles/` (`InfoPlistWriter`, `AndroidManifestWriter`, `WindowsManifestWriter`, `AppxManifestWriter`, `DesktopEntryWriter`, `FlatpakWriter`, `FragmentMerger`) | generation and merging (FLET4220 to 4223), `--print-native-files` | P5 | 1,500 lines |
| `Tools/FrogletLanguageServer/Analysis/FrogletAnalyzer.cs:57-65,233` | analysis per targeted platform, hover, code lenses, the three fixes | P6 | 500 lines |
| `Editors/Languages/froglet-<platform>/language.json` (×8) + `generate.mjs` | per-platform file variants | P6 | data |

### Rust (LilyFrame): readers only

| File | Change | Lot |
|---|---|---|
| `lilyframe-host/src/grants.rs:174,371` | nothing required: it already ignores device names. To add: show a device capability's reason on the first-start approval screen | P7 |
| `lilyframe-host/src/froglet.rs:97-113` | nothing: `PLATFORM` is already right. `FORM_FACTOR` will come from the mobile host | — |
| mobile hosts (to come, `LILYFRAME_MOBILE_PLAN.md` §3-4) | native `std.permissions`: JNI `requestPermissions`, `AVCaptureDevice.requestAccess`… | P7 |

### Estimate per lot

| Lot | Content | Agent-days | Risk class |
|---|---|---|---|
| **P1** | names, the `platforms` line, `--target <platform>`, per-platform files with their contract, validity in N passes, FLET4101-4121 | 4 to 6 | **C**: compiler tooling, no ABI. The contract becomes checked for existing `.web.flet` and `.native.flet` files, which may break some: run the corpus and the FrogWeb examples before merging |
| **P2** | module-scope `abstract fun`, `@platform`, groups, availability (FLET4122-4127), per-platform modules and `.fleti`, `AddModuleInterface` | 5 to 7 | **C**, but **B** for `.fleti`: the interface reader reads package files, so seeded fuzzing is required |
| **P3** | `when platform` | 2 to 3 | **C** |
| **P4** | built-in `capability`, device capabilities, `app` and `<platform>` lines, the schema, `std.permissions` (contract and desktop), package capabilities | 4 to 6 | **A**: trust model and supply chain. Bypass tests (a package reaching the camera without declaring it, a fragment removing a permission) and an independent audit before merging (rule 6b) |
| **P5** | generating and merging the native files for the six formats | 6 to 9 | **A/B**: generated entitlements and permissions are security-relevant, and fragments are inputs to parse (plist, XML, YAML, desktop entry), which need seeded fuzzing. To be validated on a real Mac, a real Android device and Windows (`VERIF-WINDOWS.md`) |
| **P6** | language server and editors | 3 to 5 | **C** |
| **P7** | `std.permissions` on the hosts (Android, iOS, macOS, Windows, Linux portals, web) and LilyFrame's approval screen | 10 to 20 | **A**: new C exports (`lf_*`) and JNI. **Blocked** until the mobile hosts exist (`LILYFRAME_MOBILE_PLAN.md` steps 2 to 6b) |
| **P8** | frogpkg: package `platforms`, the index, badges, `frog add` and `frog publish` | 2 to 3 | **A**: a public registry. In the `feat/frogpkg` branch or after it merges |

Order: P1, then P2 and P4 in parallel (disjoint files, except the manifest loader: P1 opens it, P4 extends it), then
P3, P5, P6, P8, and P7 once the mobile hosts exist. **In total, 26 to 39 agent-days without P7.**

## 6. Capability → platform table (checked in the official documentation)

What follows is what `frog` writes for each capability. The codes refer to the source list at the end of this
section. **NV** means not verified: to be confirmed before lot P5.

**Five differences from what we assumed at the start:**

1. **Location on macOS** uses `NSLocationUsageDescription` (10.14+). `NSLocationWhenInUse…` and
   `NSLocationAlways…` apply only to iOS, iPadOS and visionOS [A6, A7, A8].
2. **`NSPhotoLibraryAddUsageDescription` does not exist on macOS** [A11].
3. **The microphone on macOS has two keys.** `com.apple.security.device.audio-input` is the **Hardened Runtime**
   key [A26, A34]. `com.apple.security.device.microphone` is the **App Sandbox** key [A27, A35]. The spec always
   generates the first, and the second under `macos sandbox on`. Whether both are needed together is **NV**: to be
   checked on a Mac.
4. **Android 17 (API 37) adds `ACCESS_LOCAL_NETWORK`**, a dangerous permission. With `target-sdk 37`, the local
   network is blocked by default [D13]. `NEARBY_WIFI_DEVICES` is not the local-network permission.
5. **Bluetooth under Flatpak** needs `--allow=bluetooth` **and** `--share=network` [F2].
   `--system-talk-name=org.bluez` is NV.

| Capability | iOS | Android | macOS | Windows MSIX | Windows .exe | Flatpak | Native Linux |
|---|---|---|---|---|---|---|---|
| `camera` | `NSCameraUsageDescription`; without it, "the system terminates your app" [A4, A3] | `CAMERA` (dangerous); `uses-feature android.hardware.camera.any` and `android.hardware.camera`, `required="false"`, or Play hides the app from devices without a back camera [D2, D3] | `NSCameraUsageDescription` + `com.apple.security.device.camera` (sandbox and hardened runtime) [A4, A25] | `<DeviceCapability Name="webcam"/>`, after every `Capability` [M1, M3] | nothing; global setting "Let desktop apps access your camera" [M12] | the `org.freedesktop.portal.Camera` portal (PipeWire), no finish-arg; `--device=all` as a fallback, "not ideal" [F5, F1] | nothing |
| `microphone` | `NSMicrophoneUsageDescription` [A5] | `RECORD_AUDIO`; `uses-feature android.hardware.microphone` `required="false"` [D2, D3] | `NSMicrophoneUsageDescription` + `audio-input` (hardened runtime) / `microphone` (sandbox) [A5, A26, A27] | `<DeviceCapability Name="microphone"/>` [M1] | nothing; "Let desktop apps access your microphone" [M13] | `--socket=pulseaudio` (includes sound input) [F1] | nothing |
| `location` | `NSLocationWhenInUseUsageDescription`; without it the request fails at once [A6, A9] | `ACCESS_COARSE_LOCATION` always, `ACCESS_FINE_LOCATION` unless `approximate`; `uses-feature android.hardware.location.gps` `required="false"` [D2, D9, D3] | `NSLocationUsageDescription` + `com.apple.security.personal-information.location` [A8, A28] | `<DeviceCapability Name="location"/>` [M1] | nothing; no per-app control on Windows 11 [M14] | the Location portal [F6] | nothing (GeoClue: NV) |
| `location-background` | `NSLocationAlwaysAndWhenInUseUsageDescription` **and** `NSLocationWhenInUseUsageDescription`; `UIBackgroundModes` `location` [A7, A9, A19] | `ACCESS_BACKGROUND_LOCATION` (API 29, "hard restricted", requested in addition to COARSE/FINE; on Android 11+ the user turns it on in settings) [D2, D10] | as `location`; no background modes on macOS [A19] | `location` | nothing | Location + Background (combination NV) [F6, F8] | nothing |
| `photos` | `NSPhotoLibraryUsageDescription`; limited access since iOS 14 (`.limited`) [A10, A12] | `READ_MEDIA_IMAGES`, `READ_MEDIA_VIDEO` (33), `READ_MEDIA_VISUAL_USER_SELECTED` (34), `READ_EXTERNAL_STORAGE` `maxSdkVersion="32"` [D2, D6] | `NSPhotoLibraryUsageDescription` + `com.apple.security.personal-information.photos-library` (documented for the hardened runtime only) [A10, A29] | `<uap:Capability Name="picturesLibrary"/>` [M1, M4] | nothing | the FileChooser portal, or `--filesystem=xdg-pictures:ro` [F9, F1] | nothing |
| `photos-add` | `NSPhotoLibraryAddUsageDescription` [A11] | nothing since API 29 [D6] | as `photos` (no add-only key) | `picturesLibrary` [M2] | nothing | FileChooser `SaveFile` [F9] | nothing |
| `notifications` | nothing in the plist; `requestAuthorization` at run time [A24] | `POST_NOTIFICATIONS` (33, dangerous; off by default on a new install) [D2, D5] | nothing (local authorization on macOS: NV) | nothing; activation on click: the `desktop:ToastNotificationActivation` + `com:ExeServer` extensions [M7] | nothing (Windows App SDK) | the Notification portal [F7] | nothing |
| `push` | the `aps-environment` entitlement (`development`/`production`); `UIBackgroundModes` `remote-notification` for silent push [A22, A19] | the push service's entries (FCM: NV) | `com.apple.developer.aps-environment` [A23] | WNS: NV | NV | none (FLET4207) | — |
| `bluetooth` | `NSBluetoothAlwaysUsageDescription`; `UIBackgroundModes` `bluetooth-central` for the background [A13, A19] | `BLUETOOTH_SCAN` (`neverForLocation`), `BLUETOOTH_CONNECT`, `BLUETOOTH_ADVERTISE` (31, one "Nearby devices" prompt); `BLUETOOTH`, `BLUETOOTH_ADMIN` `maxSdkVersion="30"`; `uses-feature android.hardware.bluetooth_le` `required="false"` [D4, D2, D3] | `NSBluetoothAlwaysUsageDescription` + `com.apple.security.device.bluetooth` (sandbox) [A13, A31] | `<DeviceCapability Name="bluetooth"/>` [M6] | nothing | `--allow=bluetooth` + `--share=network` [F2] | nothing |
| `contacts` | `NSContactsUsageDescription` [A14] | `READ_CONTACTS` [D2] | `NSContactsUsageDescription` + `com.apple.security.personal-information.addressbook` [A14, A30] | `<uap:Capability Name="contacts"/>` [M1, M4] | nothing | no portal (FLET4207) [F4] | nothing |
| `background-audio` | `UIBackgroundModes` `audio` [A18] | `FOREGROUND_SERVICE` + `FOREGROUND_SERVICE_MEDIA_PLAYBACK` (34); `<service android:foregroundServiceType="mediaPlayback">` [D2, D8] | nothing | `<uap3:Capability Name="backgroundMediaPlayback"/>` (`uap3` = `http://schemas.microsoft.com/appx/manifest/uap/windows10/3`) [M5] | nothing | the Background portal [F8] | nothing |
| `background-tasks` | `UIBackgroundModes` `fetch`, `processing`; `BGTaskSchedulerPermittedIdentifiers` (the line's words) [A18, A20] | nothing (WorkManager); `FOREGROUND_SERVICE_DATA_SYNC` for a long-running service [D14, D8] | nothing | NV | nothing | the Background portal [F8] | nothing |
| `local-network` | `NSLocalNetworkUsageDescription`, `NSBonjourServices` (the line's words); multicast: the `com.apple.developer.networking.multicast` entitlement [A15, A16, A17] | `INTERNET`, `CHANGE_WIFI_MULTICAST_STATE`; `ACCESS_LOCAL_NETWORK` from `target-sdk 37` [D2, D12, D13] | `NSLocalNetworkUsageDescription`, `NSBonjourServices` (prompt from macOS 15); `com.apple.security.network.client` and `.server` under the sandbox [A15, A32, A33] | `<Capability Name="privateNetworkClientServer"/>` + `internetClient` [M1, M2] | nothing | `--share=network` [F1] | nothing |

**A Windows `.exe` manifest** is checked element by element [M8 to M11]. Gathering them in one block is our own
combination:

```xml
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0" xmlns:asmv3="urn:schemas-microsoft-com:asm.v3">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges>
    <requestedExecutionLevel level="asInvoker" uiAccess="false"/>
  </requestedPrivileges></security></trustInfo>
  <dependency><dependentAssembly>
    <assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0"
                      processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/>
  </dependentAssembly></dependency>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application>
    <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>   <!-- Windows 10 and 11: one GUID -->
  </application></compatibility>
  <asmv3:application><asmv3:windowsSettings>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2, unaware</dpiAwareness>
    <longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware>
    <activeCodePage xmlns="http://schemas.microsoft.com/SMI/2019/WindowsSettings">UTF-8</activeCodePage>
  </asmv3:windowsSettings></asmv3:application>
</assembly>
```

- **`PerMonitorV2`** is recognized from Windows 10 1703, and the list is read left to right.
- **`longPathAware`** also needs the `LongPathsEnabled` registry value.
- **`activeCodePage`** needs Windows 10 1903 or later. GDI ignores it. In MSIX it is `uap8:activeCodePage`.
- **A full-trust MSIX** declares `<rescap:Capability Name="runFullTrust"/>`.
- **`trustInfo`/`asInvoker`** come from Microsoft's pages on application manifests: **NV in this pass**.

**Linux metadata:**

- **Desktop Entry 1.5**: `Type` and `Name` are required, and so is `Exec` unless `DBusActivatable`. Then `Icon`,
  `Categories`, `StartupWMClass` and `MimeType` (`x-scheme-handler/<scheme>` for `app scheme`) [F11].
- **Under Wayland**, a window's icon comes from `<app_id>.desktop` (`docs/froglight.md`). The file's name is
  therefore always `app id`.
- **For Flatpak**: `/app/share/applications/$FLATPAK_ID.desktop`, square icons of at most 512 px in `hicolor`, and
  `/app/share/metainfo/$FLATPAK_ID.metainfo.xml` [F3].
- **AppStream 1.2**: `<component type="desktop-application">`. The required tags are `id`, `name`, `summary`,
  `description`, `metadata_license` and `launchable` [F12, F13].

**Not verified (to confirm before lot P5):**

- FCM entries on Android;
- WNS and unpackaged notifications on Windows, and MSIX background tasks;
- `--system-talk-name=org.bluez` and Avahi under Flatpak;
- GeoClue and Unix groups such as `video` on native Linux;
- local notification authorization on macOS, and whether both microphone keys are needed on macOS;
- `WRITE_EXTERNAL_STORAGE` `maxSdkVersion="28"`;
- the effect of `backgroundMediaPlayback` for a full-trust app;
- an Apple page saying a missing reason means **rejection** (we only have "terminates" and "crash");
- `trustInfo`.

**Sources:**

- **Apple** (read through their official JSON copy `developer.apple.com/tutorials/data/documentation/<path>.json`):
  - A1 https://developer.apple.com/documentation/bundleresources/protected-resources
  - A2 https://developer.apple.com/documentation/uikit/requesting-access-to-protected-resources
  - A3 https://developer.apple.com/documentation/avfoundation/requesting-authorization-to-capture-and-save-media
  - A4–A16 https://developer.apple.com/documentation/bundleresources/information-property-list/, followed by
    `nscamerausagedescription`, `nsmicrophoneusagedescription`, `nslocationwheninuseusagedescription`,
    `nslocationalwaysandwheninuseusagedescription`, `nslocationusagedescription`,
    `nsphotolibraryusagedescription`, `nsphotolibraryaddusagedescription`, `nsbluetoothalwaysusagedescription`,
    `nscontactsusagedescription`, `nslocalnetworkusagedescription` and `nsbonjourservices`
  - A9 https://developer.apple.com/documentation/corelocation/requesting-authorization-to-use-location-services
  - A12 https://developer.apple.com/documentation/photokit/delivering-an-enhanced-privacy-experience-in-your-photos-app
  - A17 https://developer.apple.com/documentation/technotes/tn3179-understanding-local-network-privacy
  - A18 …/information-property-list/uibackgroundmodes
  - A19 https://developer.apple.com/documentation/xcode/configuring-background-execution-modes
  - A20 …/information-property-list/bgtaskschedulerpermittedidentifiers
  - A22 https://developer.apple.com/documentation/bundleresources/entitlements/aps-environment
  - A23 …/entitlements/com.apple.developer.aps-environment
  - A24 https://developer.apple.com/documentation/usernotifications/asking-permission-to-use-notifications
  - A25–A33 https://developer.apple.com/documentation/bundleresources/entitlements/, followed by
    `com.apple.security.device.camera`, `.device.audio-input`, `.device.microphone`,
    `.personal-information.location`, `.personal-information.photos-library`, `.personal-information.addressbook`,
    `.device.bluetooth`, `.network.client` and `.network.server`
  - A34 https://developer.apple.com/documentation/security/hardened-runtime
  - A35 https://developer.apple.com/documentation/security/app-sandbox
  - A36 https://developer.apple.com/app-store/review/guidelines/
- **Android**:
  - D1 https://developer.android.com/guide/topics/permissions/overview
  - D2 https://developer.android.com/reference/android/Manifest.permission
  - D3 https://developer.android.com/guide/topics/manifest/uses-feature-element
  - D4 https://developer.android.com/develop/connectivity/bluetooth/bt-permissions
  - D5 https://developer.android.com/develop/ui/views/notifications/notification-permission
  - D6 https://developer.android.com/about/versions/14/changes/partial-photo-video-access
  - D7 https://developer.android.com/training/data-storage/shared/photopicker
  - D8 https://developer.android.com/develop/background-work/services/fgs/service-types
  - D9 https://developer.android.com/develop/sensors-and-location/location/permissions
  - D10 …/location/permissions/background
  - D11 https://developer.android.com/develop/connectivity/wifi/wifi-permissions
  - D12 https://developer.android.com/reference/android/net/wifi/WifiManager.MulticastLock
  - D13 https://developer.android.com/privacy-and-security/local-network-permission
  - D14 https://developer.android.com/develop/background-work/background-tasks/persistent
- **Microsoft**:
  - M1 https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations
  - M2 https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/appxmanifestschema/element-capability
  - M3 …/appxmanifestschema/element-devicecapability
  - M4 …/uapmanifestschema/element-uap-capability
  - M5 …/uapmanifestschema/element-uap3-capability
  - M6 https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/bluetooth
  - M7 https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/app-notifications-quickstart
  - M8 https://learn.microsoft.com/en-us/windows/win32/sbscs/application-manifests
  - M9 https://learn.microsoft.com/en-us/windows/win32/controls/cookbook-overview
  - M10 https://learn.microsoft.com/en-us/windows/apps/design/globalizing/use-utf8-code-page
  - M11 https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation
  - M12 https://support.microsoft.com/en-us/windows/privacy/manage-app-permissions-for-a-camera-in-windows
  - M13 https://support.microsoft.com/en-us/windows/privacy/windows-camera-microphone-and-privacy
  - M14 https://support.microsoft.com/en-us/windows/windows-location-service-and-privacy-3a8eee0a-5b0b-dc07-eede-2a5ca1c49088
- **Flatpak and freedesktop**:
  - F1 https://docs.flatpak.org/en/latest/sandbox-permissions.html
  - F2 https://docs.flatpak.org/en/latest/flatpak-command-reference.html
  - F3 https://docs.flatpak.org/en/latest/conventions.html
  - F4 https://flatpak.github.io/xdg-desktop-portal/docs/api-reference.html
  - F5 …/doc-org.freedesktop.portal.Camera.html
  - F6 …/doc-org.freedesktop.portal.Location.html
  - F7 …/doc-org.freedesktop.portal.Notification.html
  - F8 …/doc-org.freedesktop.portal.Background.html
  - F9 …/doc-org.freedesktop.portal.FileChooser.html
  - F10 …/doc-org.freedesktop.host.portal.Registry.html
  - F11 https://specifications.freedesktop.org/desktop-entry/latest/recognized-keys.html
  - F12 https://www.freedesktop.org/software/appstream/docs/
  - F13 https://www.freedesktop.org/software/appstream/docs/sect-Metadata-Application.html

## 7. A complete example

```text
# froglet.fletproj
name        notes
version     1.4.0
include     std
startup     main.flet function main

platforms   pc phone web

app id          com.example.notes
app title       "Notes"
app icon        assets/icon.svg
app scheme      notes
app link        https://notes.example.com/open

capability camera "Photograph the pages you want to keep."
capability microphone "Record voice notes."
capability notifications

ios     team        ABCDE12345
ios     encryption  exempt
android min-os      30
macos   category    public.app-category.productivity
windows package     msix
windows publisher   "CN=Example, O=Example, C=FR"
linux   package     flatpak
linux   categories  Office
```

`frog check` checks the seven platforms. `frog build --target ios` writes `.frog/build/ios/Info.plist` with
`NSCameraUsageDescription`, `NSMicrophoneUsageDescription`, `CFBundleIdentifier com.example.notes`,
`CFBundleShortVersionString 1.4.0`, `CFBundleVersion 1004000` and `ITSAppUsesNonExemptEncryption false`.
`frog build --target android` writes `CAMERA`, `RECORD_AUDIO`, `POST_NOTIFICATIONS`, the `uses-feature` entries with
`required="false"`, `minSdkVersion 30` and `versionCode 1004000`.

## 8. frogpkg

- **A package's manifest.** It gains a `platforms` line, absent by default ("everywhere", as today). The
  `capabilities` line accepts device names (`capabilities camera`).
- **The index.**
  - It gains `"platforms": ["android","ios"]`. A missing field means "unspecified".
  - `"nativePlatforms"` (the RIDs) stays: it serves another purpose.
  - Device names join `"capabilities"`.
- **`frog add`.**
  - By default it **refuses** a package that does not cover every platform of the project. The message names the
    missing ones and suggests `--partial`.
  - With `--partial` it adds the package. The compiler still protects: a use from common code is FLET4123.
  - It **announces** the capabilities asked for, network and device, as it does for `net` today.
- **`frog publish`** warns when the `platforms` line is missing, and checks the package for each of its platforms
  (`CompileAsPackage`).
- **The registry.**
  - One badge per platform: covered, not covered or "unspecified".
  - A per-platform filter in search.
  - Device capabilities shown like network ones.
  - To be coordinated with the `frogpkg` session (`~/worktrees/frogpkg`, `DESIGN-FROGPKG.md`). Nothing was changed
    on its side.

## 9. Planned tests

- **The conformance corpus** `Tests/Froglet.Conformance/platforms/` (52 cases: 49 checks and 3 generations; wired
  in lot P1).
  - Each case is checked **with each targeted platform as the compilation platform**, and the diagnostics must be
    the same every time. That is the property "checking does not depend on the machine".
- **Differential outputs.** The program selected for each platform runs on the VM, in IL and in native C, and gives
  the same output.
- **Generators.** Expected files compared semantically (plist and XML: key order does not matter). They are also
  validated with `plutil -lint` on the Mac, `aapt2 link` with the manifest, `MakeAppx` on Windows and
  `desktop-file-validate`.
- **Fragment readers.** Seeded fuzzing (plist, XML, YAML, desktop entry), under the same limits as
  `FletPackageLimits`.
- **Security (P4, P5, P8).**
  - A package reaching the camera without `capabilities camera`.
  - A lock that does not grant it.
  - A fragment removing a required permission (FLET4223).
  - A fragment adding an entitlement the manifest does not ask for: allowed, but `frog build` must list it.
  - A 64 KB reason.
  - A malformed `app id`.

## 10. Implementation status (2026-12-03)

The defaults of `docs/platforms/QUESTIONS.md` were decided on 2026-12-03 and lots P1 to P5 are implemented in the C#
compiler and `frog`, in the `alexandre/froglet` repository (branch `feat/froglet-platforms`).

**How it differs from §4 and §5.**

- **Selection blanks text rather than rewriting trees.** For each targeted platform, every file with a construct of
  §15.4 is read once (`FletPlatformFile`), and its program for the platform is the same text with what the platform
  does not have overwritten: blanks, and a block comment holding the line breaks when it can, else blanks with
  `SourceText.WithLinesOf` keeping the file's lines. Lowering, name resolution, type checking and every backend then
  see an ordinary file, and every diagnostic of the kept code keeps the line and column of the file the user wrote.
  A tree rewriter would have had to know every node kind; the extension lowerer's rewriter does not.
- **N passes (§4, version 1).** `FletCompilation` checks the compilation platform's program first, then the others,
  and merges the diagnostics (`FletPlatformPassResults`): one found in some programs only ends with `(on linux)` and
  lists its platforms in `Diagnostic.Platforms`. A use of what selection removed (FLET1202, 1204, 1213, 1214) becomes
  FLET4123; what follows it on its line is dropped as its consequence; a use of an abstract function with no
  implementation here is already FLET4122.
- **FLET1299 across arms**: each pass records the type the compiler infers for the arm it kept
  (`BytecodeCompiler.TypeProbes`), and the arms are compared once all passes are done.
- **Cascades.** A file that breaks its module's contract (FLET4120) is replaced by the contract in the programs of
  its platforms, so that each use of the module is not one more error.
- **The entry and §15.3, kept as they were** (found by the language server's tests on the FrogWeb pattern): the
  compilation platform's program starts from the file and the text given — a language server passes an unsaved
  buffer, and `frog build --lib` resolves the entry for its platform itself (`FletPlatforms.ResolveSourceFile`) —;
  only the other platforms' passes start from their own file of the entry's module. A per-platform file may export
  more than the contract (a web file's web-only helpers), never less nor differently. Without a `platforms` line,
  `name.web.flet` and `name.native.flet` are not reported as untargeted (FLET4110).
- **The generator** takes `[FletModule(Platforms = "phone")]`; the per-member `Platforms` of the other attributes is
  not done.
- **The system files** are in `Froglet/ProjectSystem/SystemFiles/` (`FletSystemFiles`, `FletSystemFragments`) rather
  than in `Tools/FrogCli/NativeFiles/`, so that tests, the language server and hosts can use them without `frog`.
  `frog build --target <platform> --print-native-files` writes them under `.frog/build/<platform>/`.
- **`std.permissions`** is the contract and its desktop answer (`"granted"`), as Froglet source; the hosts' prompts
  are lot P7.

**Not done yet.**

| Item | Spec | Lot |
|---|---|---|
| The language server's hover, code lenses, three fixes and completions; per-platform language variants (`froglet-ios`…) | §15.4.11 | P6 |
| `FletHostBuilder.AddModuleInterface`, `@platform` in `.fleti` files, `Platforms` on the generator's member attributes, per-member platforms of native modules | §15.4.7 | P2 |
| `FletLoweringContext.Platforms`; a bytecode module recording its platform | §15.4.10 | P2 |
| `frog add --partial`, the registry's index and badges | §8 | P8 |
| `std.permissions` on Android, iOS, macOS, Windows, the Linux portals and the web; LilyFrame's approval screen | §15.4.8 | P7 |
| A bound on a reason's length; `frog build` listing the entitlements a fragment adds | §9 | P5 |
| Checking the generated files with `plutil -lint`, `aapt2 link`, `MakeAppx`, `desktop-file-validate` on the real systems | §9 | P5 |
| One pass with platform masks (§4, version 2) | §4 | later |

**Tests.** The corpus runner `PlatformConformanceTests` (49 check cases, each on every compilation and every run,
and the 3 generate cases); `PlatformTests` (names, manifest lines with seeded random input, parser, blanking,
selection, overloads, availability, `std.permissions`, the same selected programs on the VM, typed IL and native C);
`PlatformSystemFilesTests` (every system file, fragments and FLET4220-4223, hostile and seeded random fragments);
`FrogSupplyChainTests` (a package's `platforms` line, a package reaching the camera); `FrogPlatformsCliTests` (the
real `frog`). Mutants: `scripts/platform-mutants.py`.

## 11. Kernel families, precision and native calls (implemented, 2026-12-03)

**The families.** `desktop` and `mobile` group by device, `apple` (macos, ios) and `unix` (linux, macos, android,
ios) by kernel, as Kotlin's default hierarchy groups `appleMain` under `nativeMain`. Kotlin keeps its source sets a
tree; Froglet's families overlap (macOS is `desktop`, `apple` and `unix`), so it needs a rule where two cover one
platform.

**Precision by inclusion.** A name is more precise than another when its platforms are a strict part of the other's;
the most precise variant or file wins (`FletPlatforms.MostPrecise`), equally precise ones are FLET4124, and two that
are not comparable (`apple` and `mobile` on ios, `desktop` and `unix` on linux) are FLET4128, which a declaration or a
file for the platform itself settles. The coordinating session suggested a ranking (`ios > apple > unix > phone/pc`);
inclusion gives the same answer everywhere but on two points — `mobile` is more precise than `unix`, and `desktop`
and `unix` do not compare — and needs no table to remember: it is Kotlin's rule (an `actual` in a source set closer to
the target wins) extended to a lattice, with Kotlin's error where two candidates are equally close.

**Native APIs.** `@platform` on `extern` binds one Froglet function to each system's C API (Win32 `GetTickCount64`,
Apple's Mach `mach_absolute_time`, libc `clock`): the cinterop of Kotlin without a generated binding, since an
`extern` declaration is the binding. A library is loaded on first call, so another system's declarations cost
nothing. `Examples/FrogletPlatforms/` is the complete project, its README a page of runnable examples in frogpkg's
format.

**Native commands.** `std.process` (`StandardProcessModule`): `run` and `output`, no shell, bounded time (30 s) and
output (1 MiB), FLET3005 past them. It stands for the capability `process`, added to §15.4.8's table: no system asks
the user, so it needs no reason, but the application requests it (FLET4202), a package declares it (FLET1736), and a
Flatpak gets `--talk-name=org.freedesktop.Flatpak`. It exists on windows, macos, linux and android.

**Tests.** The corpus gained 11 cases (families, ambiguities, kernel arms, `extern` bound per kernel, `std.process`);
`PlatformProcessTests` holds the security of `std.process` (arguments with shell syntax reach the program as text,
bounds, a missing program, an empty one, a package without the capability); `PlatformDocExampleTests` runs the
examples of the guide and of the example project and checks that project from each of its five platforms.

## 12. Device components and platform packs (decided 2026-12-03, lots P10 and P11)

**Components, not packages** (Q17). The device's functions are components of Froglet's standard component library,
used by name — `Camera`, `Location`, `Notifications`, `FilePicker`, `Share`, `Biometrics` — in code or in a `.fletx`
page. Each is a contract (module-scope `abstract` functions and the component's element, §15.4.5) in its own module,
whose `FletModuleInfo.Capability` is its capability, so the deduction of §15.4.8 (FLET4202, FLET4203) applies as it
does today to `testcamera` in the corpus. A `biometrics` capability joins the table (iOS `NSFaceIDUsageDescription`,
Android `USE_BIOMETRIC`). `FilePicker` and `Share` need no capability: the user chooses.

| Component | Android | iOS / macOS | Windows | Linux | Web |
|---|---|---|---|---|---|
| `Camera` | CameraX | AVFoundation | MediaCapture | xdg-desktop-portal Camera + PipeWire | `getUserMedia` |
| `Location` | Fused Location Provider | Core Location | Windows.Devices.Geolocation | portal Location (GeoClue) | `navigator.geolocation` |
| `Notifications` | NotificationManager | UserNotifications | toast notifications | portal Notification | Notifications API |
| `FilePicker` | Storage Access Framework | UIDocumentPicker / NSOpenPanel | IFileOpenDialog | portal FileChooser | `<input type=file>` |
| `Share` | Intent.ACTION_SEND | UIActivityViewController / NSSharingServicePicker | DataTransferManager | portal (none: copy, `xdg-email`) | Web Share API |
| `Biometrics` | BiometricPrompt | LocalAuthentication | Windows Hello | none (unavailable) | WebAuthn |

**Lot P10** (5 to 8 agent-days, class A): the contracts, their conformance cases (a use deducing the capability,
an unavailable component used from common code, each component's contract checked on every platform), and the
desktop implementations of `FilePicker`, `Notifications` and `Share` in the C# host and LilyFrame's desktop hosts
(through the engine's window, so not in this repository alone). The mobile implementations are lot P7 and wait for
the mobile hosts; their contracts and conformance are written in P10.

**Platform packs** (Q18). A platform is added with its pack, as Capacitor's `npx cap add ios`: `frog add lily-mp-ios`
adds `ios` to `platforms` and brings the iOS implementations of every contract, the generator of its files and what
LilyFrame's iOS host needs. Family packs carry contracts only — `lily-mp-mobile` what iOS and Android share,
`lily-mp-desktop` what the three desktops share, `lily-mp-apple` what macOS and iOS share —, and each system pack
implements the contracts of its families and of the standard library, plus what only its system has. Resolution is
§15.4's "most precise wins", now across packages: standard library < family pack < system pack.

| Check | When | Diagnostic (to allocate in FLET41xx) |
|---|---|---|
| a targeted platform has its pack | every compilation | names the pack: `frog add lily-mp-ios` |
| every contract of a family pack has its implementation in each targeted system pack | every compilation | names the contract and the pack |
| a system-only API used from common code | every compilation | FLET4123, saying where to put it (`name.ios.flet`, a `when platform` arm) |
| a pack too old for the compiler | `frog install`, compilation | names both versions |

**Lot P11** (6 to 10 agent-days, class A: supply chain): `frog add`/`frog remove` of a pack editing `platforms` and the
generated files; the pack checks above; the packs `lily-mp-windows`, `lily-mp-macos`, `lily-mp-linux` and
`lily-mp-desktop` first, then `lily-mp-android`, `lily-mp-ios` and `lily-mp-mobile` when the mobile hosts exist; on
frogpkg (P8), the reservation of `lily-mp-*` with bypass tests (a squatted name, a look-alike, a pack published by
another account) and a page per pack listing the components it covers.

**What does not change.** A project that needs no pack (a library, a tool, a desktop project during the transition)
keeps today's model; packs become required for a platform only once that platform's pack exists, so that nothing
breaks before the packs are published.

## 13. Federated packages (opt-in, decided 2026-12-03, lot P9)

The default stays **one package with its per-platform and per-family files**, checked for every platform at every
compilation (§15.4.4). Federated packages are the option for a third-party library whose implementations are worth
separating (a native SDK per system, an implementation maintained by another team), and the internal mechanism of the
packs and of third-party multiplatform components.

- **The interface package** declares the contract: module-scope `abstract` functions (and the types they use, which
  are restricted, never varied, §15.4.5). Its manifest names, per platform or family, a default implementation:
  `implementation ios camera_ios` (Flutter's `default_package`).
- **An implementation package** declares what it implements and where: `implements camera desktop` or
  `implements camera apple`. Its files implement the contract with the same signatures (FLET4125 otherwise).
- **`frog add camera`** installs one name and receives the default implementations of the project's platforms;
  `frog.lock` fixes one implementation per platform, which the project may replace (`frog add camera_linux_portal
  --for linux`).
- **Unlike Flutter**, a targeted platform without an implementation is a compilation error (FLET4122's family of
  messages), as a missing per-platform file is.
- **Supply chain (class A)**: an implementation package's capabilities stay under `frog.lock`'s grants, exactly as any
  package's; an implementation cannot widen what the interface was granted without the project granting it.

**Lot P9** (5 to 8 agent-days, class A), before P8: the manifest lines (`implementation`, `implements`), resolution and
the lock, the compile-time check of each targeted platform's implementation, conformance cases, mutants and an
independent review (rule 6b).

**P8 grows accordingly** (frogpkg, after `feat/frogpkg` merges into froglet's `main`, coordinated with the frogpkg
session on Agent Mail): `frog publish` checks what an implementation package declares (the interface exists in the
registry, the signatures match); an interface package's page shows a "Platforms" table (the default implementation of
each platform with a link, the others, a badge for a platform no implementation covers); an implementation package's
page says what it implements and where; search filters by platform and by family (`apple`, `unix`, `desktop`,
`mobile`); `frog add <interface>` installs the defaults of the project's platforms; each pack has its page.

**Lots after this section.** P9 (5-8), P10 (5-8), P11 (6-10) join P1-P8; P1 to P5 and the families are done.

## 14. Kotlin and Swift in implementation packs (implemented narrow, 2026-12-03)

**The choice.** A foreign function is an `extern` whose library names the language (`kotlin:<class>`,
`swift:<type>`). An extern is already what the compiler checks once and every backend calls as a C function; the
generated glue is that C function. So overloads, defaults, the per-platform selection, the C backend's error checks
and `frog build --lib` needed no new path — only the glue (`FletForeignBindings`) and one call after each foreign
call (`fletforeign_raise`), which turns the error the glue kept for the thread into FLET3106.

**JNI, the trust boundary.** What hand-written JNI gets wrong, the generator does once: classes found at load time
(a native thread's `FindClass` only sees the system class loader), global references for them, method ids cached,
`AttachCurrentThread`/`DetachCurrentThread` around a call from a thread the JVM does not know, `PushLocalFrame` and
`PopLocalFrame` around every call, `ExceptionCheck` after every call with the throwable's text kept, strings converted
by the glue itself (JNI's "modified UTF-8" is not UTF-8: invalid UTF-8 is refused before Java runs, and an unpaired
surrogate coming back becomes U+FFFD), and the `A` call variants (no variadic promotion to rely on).

**Verified here** (`ForeignBindingsTests`): the glue compiled with the Froglet runtime and a C harness, run on
OpenJDK 21 with `-Xcheck:jni` (no warning), under AddressSanitizer and UndefinedBehaviorSanitizer: each type, an
exception, three kinds of invalid UTF-8, a null result, a call before init, a thread the JVM does not know (detached
after), 20 000 calls without a leaked local reference, and Froglet code compiled to C calling the glue, its error
becoming FLET3106 in the program's status. The generated texts are compared to references for both platforms.

**Verified on the VM with the real toolchains** (2026-12-03 evening; `ForeignBindingsTests.Toolchains.cs`, which runs
where `swiftc` or the NDK is found):

- **Swift 6.4.3 on Linux** (from swift.org, its signature checked against swift.org's keys): the shims built in
  language modes 5 and 6 with `-warnings-as-errors`, linked with Froglet code compiled to C and called from C under
  AddressSanitizer and LeakSanitizer — each type, three kinds of invalid UTF-8 and NULL refused before Swift runs, a
  thrown error as FLET3106 from Froglet code, 20 000 strings returned and freed. A Swift function of another type,
  another label, `async` or `@MainActor` does not build. This found two defects, fixed: a `try` on a function that
  does not throw (two warnings per function; the shim now binds the function to a value of a throwing function type),
  and the haptics example calling UIKit's main-actor API from a nonisolated function (an error in Swift 6; checked
  against stand-in modules carrying the SDK's isolation, since UIKit exists only on Apple systems).
- **Android NDK r30** (SHA-1 from developer.android.com): the JNI glue, with and without strings, compiled for
  arm64-v8a, armeabi-v7a, x86_64 and x86 with `-Wall -Wextra -Wpedantic -Wshadow -Wconversion -Wsign-conversion
  -Werror` (Android's `jni.h` declares `AttachCurrentThread` with `JNIEnv **`); one defect found, fixed: the string
  helpers were emitted where no extern takes a String (an unused static function). Linked for the 64-bit ABIs, the
  library exports `JNI_OnLoad`, `fletforeign_set_error` and its API only, and its segments are aligned to 16 KB;
  `frog build --lib --target android --cc <NDK clang>` builds the haptics library the same way, now on any host and
  aligned to 16 KB whatever the NDK (Android Gradle Plugin 8's default, r27, is not).
- **From a Windows host** (Windows 11, NDK r29, on the PC):
  - `TheJniGlue_BuildsForEveryAndroidAbi_WithTheNdk` runs with `clang.exe` and `llvm-readelf.exe`, and passes.
  - `frog build --lib --target android --cc …\aarch64-linux-android24-clang.cmd` starts the NDK's `.cmd` wrapper. It
    builds `libhaptics.so`, not a `.dll`: ELF64 for AArch64, its three LOAD segments aligned to 16 KB, exporting
    `JNI_OnLoad`, `fletforeign_set_error` and the library's API.
  - Six tests of this branch failed on Windows only, and they were the tests' defects, now fixed:
    - expected texts and doc pages compared as checked out with CRLF (`core.autocrlf`);
    - a source replaced across a line break of a raw literal;
    - a compilation for the machine's platform where linux was meant;
    - a conformance run starting `uname` on Windows. A case whose project requests `process` now runs only on its
      own system's machine, and has a run for each desktop system.
- **Kotlin, on the PC**, with the user's approval and Android Studio's bundled kotlinc-jvm 2.2.20 against `android.jar`
  36:
  - `FrogletHaptics.kt` and `FrogletBindingsCheck.kt` compile with no warning.
  - `vibrate(milliseconds: Long)` is a type mismatch on the check's line.
  - `javap -s` shows the static `()Z` and `(I)Z` that the glue's GetStaticMethodID asks for.
  - One gap found, fixed: without `@JvmStatic` the function is an instance method, and the Kotlin check still compiles
    (only the load would fail). `FrogletBindingsStaticCheck.java` now refuses it at the application's build, because a
    Java method reference to an instance method does not compile (tested with `javac`).
- **Not on 32-bit ABIs**: the Froglet C runtime (`froglet-rt.h`, before this branch) uses `__int128`, which armeabi-v7a
  and x86 do not have, so a library for them does not build: a follow-up for the C backend.

**Not verified** (to do on the right machines, before a pack ships):

| What | Needs |
|---|---|
| The shims and `FrogletHaptics.swift` against the real UIKit and CoreHaptics, in an Xcode project with its bridging header; the haptics example on an iPhone | a Mac with Xcode, an iOS device |
| The JNI glue on Android's ART with its CheckJNI (`-Xcheck:jni` is HotSpot's), loaded by `System.loadLibrary` | an emulator (this VM has no KVM) or a device |
| `FrogletHaptics.kt` (Vibrator) and `FrogletHaptics.swift` (UIImpactFeedbackGenerator) on real devices | a phone of each |

**Next**: byte buffers (`Bytes` as a `byte[]` / `Data` copy), opaque handles (a table of global references with a
generation per slot, so that a released or stale handle is an error rather than a crash), and callbacks (a context
pointer and a generated Java class with `native` methods, a callback after its owner's destruction refused): each with
the same tests on the JVM and mutants, then the Swift side on a Mac.
