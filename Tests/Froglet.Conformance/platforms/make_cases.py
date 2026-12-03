#!/usr/bin/env python3
"""Writes Tests/Froglet.Conformance/platforms/cases/ and cases.json from the case table below (run: python3 -I make_cases.py).

A marker ⟪CODE⟫ or ⟪CODE@p1,p2⟫ is placed just before the character a diagnostic is anchored at; the script removes
it and records file:line:column (1-based, columns in UTF-16 code units = characters here, all ASCII)."""
import json, os, re, sys, shutil

ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")
WARN = {"FLET4110", "FLET4111", "FLET4142", "FLET4203", "FLET4207", "FLET4222"}
ORDER = ["windows", "macos", "linux", "android", "ios", "web"]
MARK = re.compile(r"⟪(FLET\d{4})(?:@([a-z,]+))?⟫")

STD = "include std\nstartup main.flet root\n"

def case(id, spec, description, files, compile_for="targeted", runs=None):
    return dict(id=id, spec=spec, description=description, files=files, compile_for=compile_for, runs=runs or {})

CASES = [
# ---------------------------------------------------------------- manifest and names (§15.4.1, §15.4.2)
case("manifest-unknown-names", "§15.4.1-2",
     "Unknown names in `platforms` are FLET4101 with a suggestion: macOS -> macos, tablet (a form) -> mobile.",
     {"froglet.fletproj": STD + "platforms windows ⟪FLET4101⟫macOS ⟪FLET4101⟫tablet\n",
      "main.flet": 'print("never runs")\n'},
     compile_for=["windows"]),
case("manifest-second-line", "§15.4.2", "A second `platforms` line is FLET4102.",
     {"froglet.fletproj": STD + "platforms desktop\n⟪FLET4102⟫platforms mobile\n",
      "main.flet": 'print("never runs")\n'},
     compile_for=["windows"]),
case("manifest-empty-line", "§15.4.2", "A `platforms` line without names is FLET4102.",
     {"froglet.fletproj": STD + "⟪FLET4102⟫platforms\n", "main.flet": 'print("never runs")\n'},
     compile_for=["windows"]),
case("manifest-redundant-name", "§15.4.2", "A name another name of the line covers is the warning FLET4111.",
     {"froglet.fletproj": STD + "platforms desktop ⟪FLET4111⟫windows mobile\n", "main.flet": 'print("ok")\n'},
     runs={"windows": ["ok"]}),
case("compile-for-untargeted", "§15.4.2",
     "Compiling for a platform the `platforms` line does not list is FLET4103.",
     {"froglet.fletproj": STD + "⟪FLET4103⟫platforms mobile\n", "main.flet": 'print("ok")\n'},
     compile_for=["windows"]),
case("no-platforms-line", "§15.4.2-3",
     "Without a `platforms` line only the compilation platform is targeted: an ios variant is not compiled (FLET4110) "
     "and nothing is required for other platforms.",
     {"froglet.fletproj": STD,
      "main.flet": 'fun where(): String { return "base" }\n\n⟪FLET4110⟫@platform(ios)\nfun where(): String { return "ios" }\n\nprint(where())\n'},
     compile_for=["linux"], runs={"linux": ["base"]}),
# ---------------------------------------------------------------- per-platform files (§15.4.4)
case("files-specificity", "§15.4.4",
     "The most specific file wins: name.ios.flet, then name.mobile.flet, then name.native.flet, then name.flet.",
     {"froglet.fletproj": STD + "platforms desktop mobile web\n",
      "main.flet": "include greeting;\nprint(word())\n",
      "greeting.flet": 'export fun word(): String { return "base" }\n',
      "greeting.native.flet": 'export fun word(): String { return "native" }\n',
      "greeting.mobile.flet": 'export fun word(): String { return "mobile" }\n',
      "greeting.ios.flet": 'export fun word(): String { return "ios" }\n'},
     runs={"windows": ["native"], "macos": ["native"], "linux": ["native"], "android": ["mobile"], "ios": ["ios"],
           "web": ["base"]}),
case("files-contract-mismatch", "§15.4.4",
     "A per-platform file whose export differs from the base file's is FLET4120 at the differing declaration.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": "include greeting;\nprint(word())\n",
      "greeting.flet": 'export fun word(): String { return "base" }\n',
      "greeting.ios.flet": 'export fun ⟪FLET4120⟫word(times: Int): String { return "ios" }\n'}),
case("files-contract-missing-export", "§15.4.4",
     "A per-platform file that does not export everything the base file exports is FLET4120 at its first character.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": "include greeting;\nprint(word())\n",
      "greeting.flet": 'export fun word(): String { return "base" }\nexport fun other(): Int { return 1 }\n',
      "greeting.android.flet": '⟪FLET4120⟫export fun word(): String { return "android" }\n'}),
case("files-missing-for-platform", "§15.4.4",
     "A module with files for android and ios only, needed on linux, is FLET4121 at the include, on linux.",
     {"froglet.fletproj": STD + "platforms mobile linux\n",
      "main.flet": "include ⟪FLET4121@linux⟫camera;\nprint(lens())\n",
      "camera.android.flet": 'export fun lens(): String { return "android" }\n',
      "camera.ios.flet": 'export fun lens(): String { return "ios" }\n'}),
case("files-untargeted", "§15.4.4", "A file for a platform the project does not target is FLET4110.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": "include camera;\nprint(lens())\n",
      "camera.flet": 'export fun lens(): String { return "base" }\n',
      "camera.windows.flet": '⟪FLET4110⟫export fun lens(): String { return "windows" }\n'},
     runs={"android": ["base"]}),
case("files-form-suffix-not-platform", "§15.4.4",
     "name.tablet.flet is a form variant (tablet is a form, not a platform): this section never selects it.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": "include greeting;\nprint(word())\n",
      "greeting.flet": 'export fun word(): String { return "base" }\n',
      "greeting.tablet.flet": 'export fun word(): String { return "tablet form" }\n'},
     runs={"android": ["base"], "ios": ["base"]}),
# ---------------------------------------------------------------- kernel families and precision (§15.4.1, §15.4.4-6)
case("decl-kernel-families", "§15.4.1, §15.4.5",
     "The most precise variant wins: ios beats apple, which beats unix; android is unix, not linux.",
     {"froglet.fletproj": STD + "platforms native web\n",
      "main.flet": 'fun clock(): String { return "base" }\n\n@platform(unix)\nfun clock(): String { return "unix" }\n\n'
                   '@platform(apple)\nfun clock(): String { return "apple" }\n\n'
                   '@platform(ios)\nfun clock(): String { return "ios" }\n\nprint(clock())\n'},
     runs={"windows": ["base"], "macos": ["apple"], "linux": ["unix"], "android": ["unix"], "ios": ["ios"],
           "web": ["base"]}),
case("decl-ambiguous-families", "§15.4.5",
     "apple and mobile both cover ios and neither is more precise: FLET4128 at the later variant's @, on ios.",
     {"froglet.fletproj": STD + "platforms mobile macos\n",
      "main.flet": 'fun gap(): Int { return 4 }\n\n@platform(apple)\nfun gap(): Int { return 10 }\n\n'
                   '⟪FLET4128@ios⟫@platform(mobile)\nfun gap(): Int { return 8 }\n\nprint(gap())\n'}),
case("decl-ambiguity-resolved", "§15.4.5",
     "A variant for ios itself settles the ambiguity between apple and mobile.",
     {"froglet.fletproj": STD + "platforms mobile macos\n",
      "main.flet": 'fun gap(): Int { return 4 }\n\n@platform(apple)\nfun gap(): Int { return 10 }\n\n'
                   '@platform(mobile)\nfun gap(): Int { return 8 }\n\n@platform(ios)\nfun gap(): Int { return 12 }\n\n'
                   'print(gap())\n'},
     runs={"macos": ["10"], "android": ["8"], "ios": ["12"]}),
case("files-kernel-families", "§15.4.4",
     "Per-family files: name.apple.flet beats name.unix.flet, which beats name.flet.",
     {"froglet.fletproj": STD + "platforms native web\n",
      "main.flet": "include clock;\nprint(kind())\n",
      "clock.flet": 'export fun kind(): String { return "base" }\n',
      "clock.unix.flet": 'export fun kind(): String { return "unix" }\n',
      "clock.apple.flet": 'export fun kind(): String { return "apple" }\n'},
     runs={"windows": ["base"], "macos": ["apple"], "linux": ["unix"], "android": ["unix"], "ios": ["apple"],
           "web": ["base"]}),
case("files-ambiguous", "§15.4.4",
     "camera.apple.flet and camera.mobile.flet both cover ios: FLET4128 at the module path, on ios.",
     {"froglet.fletproj": STD + "platforms mobile macos\n",
      "main.flet": "include ⟪FLET4128@ios⟫camera;\nprint(lens())\n",
      "camera.apple.flet": 'export fun lens(): String { return "apple" }\n',
      "camera.mobile.flet": 'export fun lens(): String { return "mobile" }\n'}),
case("when-kernel-arms", "§15.4.6",
     "Arms by kernel: apple, then linux and android; windows apart.",
     {"froglet.fletproj": STD + "platforms native\n",
      "main.flet": 'print(when platform {\n    apple => "apple"\n    linux, android => "linux kernel"\n    windows => "nt"\n})\n'},
     runs={"windows": ["nt"], "macos": ["apple"], "linux": ["linux kernel"], "android": ["linux kernel"],
           "ios": ["apple"]}),
case("when-kernel-overlap", "§15.4.6",
     "unix after apple covers macos and ios twice: FLET4141 at the later arm's name.",
     {"froglet.fletproj": STD + "platforms desktop mobile\n",
      "main.flet": 'print(when platform {\n    windows => 1\n    apple => 2\n    ⟪FLET4141@macos,ios⟫unix => 3\n})\n'}),
# ---------------------------------------------------------------- native calls: extern and std.process (§14.6, §15.4.8)
case("extern-kernel-variants", "§14.6, §15.4.5",
     "One Froglet function bound to Win32 on windows, to Apple's Mach on apple, to libc on the other unix systems.",
     {"froglet.fletproj": STD + "native kernel32\nnative c\nplatforms desktop mobile\n",
      "main.flet": 'abstract fun ticks(): Int\n\n'
                   '@platform(windows)\nextern "kernel32" fun GetTickCount64(): UInt64\n'
                   '@platform(apple)\nextern "c" fun mach_absolute_time(): UInt64\n'
                   '@platform(linux, android)\nextern "c" fun clock(): Int64\n\n'
                   '@platform(windows)\nfun ticks(): Int { return Int(GetTickCount64()) }\n'
                   '@platform(apple)\nfun ticks(): Int { return Int(mach_absolute_time()) }\n'
                   '@platform(unix)\nfun ticks(): Int { return Int(clock()) }\n\n'
                   'print(ticks() >= 0)\n'},
     runs={"linux": ["true"], "android": ["true"]}),
case("process-capability-missing", "§15.4.8",
     "std.process stands for the process capability: used without 'capability process', FLET4202 at the include.",
     {"froglet.fletproj": STD + "platforms linux\n",
      "main.flet": 'include ⟪FLET4202⟫std.process as process;\nprint(process.run("true"))\n'}),
case("process-command-per-platform", "§15.4.6, §15.4.8",
     "One command per system, chosen by when platform; the application requests the process capability.",
     {"froglet.fletproj": STD + "platforms desktop\ncapability process\n",
      "main.flet": 'include std.process as process;\n\nvar system = when platform {\n'
                   '    windows => process.output("cmd", ["/c", "echo Windows"])\n'
                   '    macos, linux => process.output("uname", ["-s"])\n}\nprint(system.trim())\n'},
     runs={"windows": ["Windows"], "macos": ["Darwin"], "linux": ["Linux"]}),
case("process-unavailable-on-ios", "§15.4.7-8",
     "iOS starts no other program: a use of std.process in the ios program is FLET4123.",
     {"froglet.fletproj": STD + "platforms mobile\ncapability process\n",
      "main.flet": 'include std.process as process;\n⟪FLET4123@ios⟫process.run("true")\n'}),
# ---------------------------------------------------------------- per-platform declarations (§15.4.5)
case("decl-abstract-complete", "§15.4.5",
     "An abstract function implemented for every targeted platform; linux is not targeted, so nothing is required for it.",
     {"froglet.fletproj": STD + "platforms windows macos android ios\n",
      "main.flet": 'abstract fun shape(): String\n\n@platform(mobile)\nfun shape(): String { return "mobile" }\n\n'
                   '@platform(windows, macos)\nfun shape(): String { return "desk" }\n\nprint(shape())\n'},
     runs={"windows": ["desk"], "macos": ["desk"], "android": ["mobile"], "ios": ["mobile"]}),
case("decl-abstract-missing-linux", "§15.4.5",
     "The same code with `platforms desktop mobile`: no implementation for linux is FLET4122 at the abstract function's name.",
     {"froglet.fletproj": STD + "platforms desktop mobile\n",
      "main.flet": 'abstract fun ⟪FLET4122@linux⟫shape(): String\n\n@platform(mobile)\nfun shape(): String { return "mobile" }\n\n'
                   '@platform(windows, macos)\nfun shape(): String { return "desk" }\n\nprint(shape())\n'}),
case("decl-default-and-specific", "§15.4.5", "A base with a body is the default; a variant naming ios wins on ios.",
     {"froglet.fletproj": STD + "platforms desktop mobile\n",
      "main.flet": 'fun gap(): Int { return 4 }\n\n@platform(ios)\nfun gap(): Int { return 12 }\n\nprint(gap())\n'},
     runs={"windows": ["4"], "linux": ["4"], "android": ["4"], "ios": ["12"]}),
case("decl-precedence-levels", "§15.4.5",
     "platform (ios) beats family (mobile) beats target (native) beats the base, whatever the source order.",
     {"froglet.fletproj": STD + "platforms native web\n",
      "main.flet": '@platform(ios)\nfun level(): String { return "platform" }\n\n'
                   'fun level(): String { return "base" }\n\n'
                   '@platform(native)\nfun level(): String { return "target" }\n\n'
                   '@platform(mobile)\nfun level(): String { return "family" }\n\nprint(level())\n'},
     runs={"windows": ["target"], "linux": ["target"], "android": ["family"], "ios": ["platform"], "web": ["base"]}),
case("decl-same-level", "§15.4.5",
     "Two variants naming ios at the same level are FLET4124 at the later one, on ios only.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'fun gap(): Int { return 4 }\n\n@platform(ios)\nfun gap(): Int { return 12 }\n\n'
                   '⟪FLET4124@ios⟫@platform(ios, android)\nfun gap(): Int { return 8 }\n\nprint(gap())\n'}),
case("decl-signature-mismatch", "§15.4.5", "A variant whose parameter type differs from the base's is FLET4125.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'abstract fun scale(value: Int): String\n\n@platform(android)\nfun scale(value: Int): String { return "a" }\n\n'
                   '@platform(ios)\nfun ⟪FLET4125⟫scale(value: Float): String { return "i" }\n\nprint(scale(2))\n'}),
case("decl-availability", "§15.4.5",
     "A function declared for mobile only, called from common code, is FLET4123 at the call, on linux.",
     {"froglet.fletproj": STD + "platforms mobile linux\n",
      "main.flet": '@platform(mobile)\nfun vibrate(): Void { print("bzz") }\n\n⟪FLET4123@linux⟫vibrate()\n'}),
case("decl-availability-in-when", "§15.4.5-6",
     "The same call inside a `when platform` arm for mobile is valid.",
     {"froglet.fletproj": STD + "platforms mobile linux\n",
      "main.flet": '@platform(mobile)\nfun vibrate(): Void { print("bzz") }\n\n'
                   'when platform {\n    mobile => { vibrate() }\n    _ => { print("still") }\n}\n'},
     runs={"android": ["bzz"], "ios": ["bzz"], "linux": ["still"]}),
case("decl-annotation-misplaced", "§15.4.5", "`@platform` on a class member is FLET4126.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'class Pad {\n    ⟪FLET4126⟫@platform(ios)\n    fun size(): Int { return 1 }\n}\n\nprint(Pad().size())\n'}),
case("decl-annotation-form-name", "§15.4.1, §15.4.5", "`@platform(tablet)` names a form: FLET4101.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'fun gap(): Int { return 4 }\n\n@platform(⟪FLET4101⟫tablet)\nfun gap(): Int { return 8 }\n\nprint(gap())\n'}),
case("decl-abstract-with-body", "§15.4.5", "A module-scope abstract function with a body is FLET4127.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": '⟪FLET4127⟫abstract fun gap(): Int { return 4 }\n\nprint(gap())\n'}),
case("decl-type-restricted", "§15.4.5",
     "A class restricted to windows, used from common code, is FLET4123 on macos and linux.",
     {"froglet.fletproj": STD + "platforms desktop\n",
      "main.flet": '@platform(windows)\nclass Tray {\n    fun name(): String { return "tray" }\n}\n\nprint(⟪FLET4123@macos,linux⟫Tray().name())\n'}),
case("decl-variable-variants", "§15.4.5", "A constant's variants share one type; each has its own value.",
     {"froglet.fletproj": STD + "platforms desktop mobile\n",
      "main.flet": 'const GAP: Int = 4\n\n@platform(mobile)\nconst GAP: Int = 8\n\nprint(GAP)\n'},
     runs={"windows": ["4"], "android": ["8"], "ios": ["8"]}),
case("decl-untargeted-variant", "§15.4.3, §15.4.5", "A variant for a platform not targeted is FLET4110, not checked.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'fun gap(): Int { return 4 }\n\n⟪FLET4110⟫@platform(windows)\nfun gap(): Int { return undefinedName }\n\nprint(gap())\n'},
     runs={"android": ["4"]}),
case("decl-extern-variants", "§15.4.5",
     "Externs take `@platform`: the windows variant's extern is absent from the other programs, and nothing loads it.",
     {"froglet.fletproj": STD + "native kernel32\nnative c\nplatforms windows linux\n",
      "main.flet": 'abstract fun pidIsPositive(): Bool\n\n@platform(windows)\nextern "kernel32" fun GetCurrentProcessId(): UInt32\n'
                   '@platform(linux)\nextern "c" fun getpid(): Int32\n\n'
                   '@platform(windows)\nfun pidIsPositive(): Bool { return Int(GetCurrentProcessId()) > 0 }\n'
                   '@platform(linux)\nfun pidIsPositive(): Bool { return Int(getpid()) > 0 }\n\nprint(pidIsPositive())\n'}),
# ---------------------------------------------------------------- when platform (§15.4.6)
case("when-value", "§15.4.6", "`when platform` as a value; arms are disjoint, so their order does not matter.",
     {"froglet.fletproj": STD + "platforms desktop mobile web\n",
      "main.flet": 'var corner = when platform {\n    desktop, web => 4\n    ios => 12\n    android => 8\n}\nprint(corner)\n'},
     runs={"windows": ["4"], "linux": ["4"], "android": ["8"], "ios": ["12"], "web": ["4"]}),
case("when-missing-platform", "§15.4.6", "A targeted platform no arm covers is FLET4140 at `when`.",
     {"froglet.fletproj": STD + "platforms desktop mobile\n",
      "main.flet": 'var corner = ⟪FLET4140@macos,linux⟫when platform {\n    ios => 12\n    android => 8\n    windows => 4\n}\nprint(corner)\n'}),
case("when-overlap", "§15.4.6", "A platform covered by two arms is FLET4141 at the later arm's name.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'var corner = when platform {\n    mobile => 8\n    ⟪FLET4141@ios⟫ios => 12\n}\nprint(corner)\n'}),
case("when-wildcard-unused", "§15.4.6", "`_` that covers no targeted platform is the warning FLET4142.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'var corner = when platform {\n    android => 8\n    ios => 12\n    ⟪FLET4142⟫_ => 0\n}\nprint(corner)\n'},
     runs={"android": ["8"], "ios": ["12"]}),
case("when-arm-untargeted", "§15.4.6", "An arm that covers no targeted platform is FLET4110 and is not checked.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'var corner = when platform {\n    mobile => 8\n    ⟪FLET4110⟫windows => undefinedName\n}\nprint(corner)\n'},
     runs={"android": ["8"]}),
case("when-value-types", "§15.4.6", "The arms of a value share one type: FLET1299 at the first arm whose type differs.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'var corner = when platform {\n    android => 8\n    ios => ⟪FLET1299⟫"twelve"\n}\nprint(corner)\n'}),
case("when-statement-scope", "§15.4.6", "A statement arm is a block; its locals do not leak.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'when platform {\n    android => { var a = "droid"\n print(a) }\n    ios => { print("apple") }\n}\n'},
     runs={"android": ["droid"], "ios": ["apple"]}),
# ---------------------------------------------------------------- native modules (§15.4.7)
case("native-module-availability", "§15.4.7",
     "The runner's module `testhaptics` exists on mobile only: using it from common code is FLET4123 on linux; "
     "including it is not an error by itself.",
     {"froglet.fletproj": STD + "platforms mobile linux\n",
      "main.flet": 'include testhaptics;\n⟪FLET4123@linux⟫testhaptics.buzz()\n'}),
case("native-module-guarded", "§15.4.6-7", "The same module used in a mobile arm is valid.",
     {"froglet.fletproj": STD + "platforms mobile linux\n",
      "main.flet": 'include testhaptics;\nwhen platform {\n    mobile => { testhaptics.buzz() }\n    linux => { print("no motor") }\n}\n'},
     runs={"linux": ["no motor"]}),
# ---------------------------------------------------------------- capabilities (§15.4.8)
case("capability-missing-reason", "§15.4.8",
     "`capability camera` without a reason, with ios targeted, is FLET4204.",
     {"froglet.fletproj": STD + "platforms mobile\ncapability ⟪FLET4204⟫camera\n",
      "main.flet": 'include testcamera;\nprint(testcamera.open())\n'}),
case("capability-reason-not-needed", "§15.4.8",
     "Without ios or macos, a camera capability needs no reason.",
     {"froglet.fletproj": STD + "platforms android windows\ncapability camera\n",
      "main.flet": 'include testcamera;\nprint(testcamera.open())\n'},
     runs={"android": ["true"], "windows": ["true"]}),
case("capability-missing-line", "§15.4.8", "Using a module that stands for the camera without the line is FLET4202.",
     {"froglet.fletproj": STD + "platforms mobile\n",
      "main.flet": 'include ⟪FLET4202⟫testcamera;\nprint(testcamera.open())\n'}),
case("capability-unused", "§15.4.8", "A device capability no used module stands for is the warning FLET4203.",
     {"froglet.fletproj": STD + 'platforms mobile\ncapability ⟪FLET4203⟫camera "Scan documents."\n',
      "main.flet": 'print("no camera here")\n'},
     runs={"android": ["no camera here"]}),
case("capability-unknown", "§15.4.8", "An unknown capability name is FLET4201, with the nearest name (camera).",
     {"froglet.fletproj": STD + 'platforms mobile\ncapability ⟪FLET4201⟫camra "Scan documents."\n',
      "main.flet": 'print("ok")\n'}),
case("capability-host-name", "§15.4.8",
     "A host capability (LilyFrame's `pty`, registered by the runner as frog does) passes with its words unread.",
     {"froglet.fletproj": STD + 'platforms linux\ncapability pty\ncapability net https://api.example.com\n',
      "main.flet": 'print("ok")\n'},
     runs={"linux": ["ok"]}),
case("capability-bad-option", "§15.4.8", "An option the table does not list is FLET4206 at it.",
     {"froglet.fletproj": STD + 'platforms mobile\ncapability location "Shops near you." ⟪FLET4206⟫precise\n',
      "main.flet": 'print("ok")\n'}),
case("capability-flatpak-contacts", "§15.4.8-9",
     "contacts in a Flatpak has no declaration: the warning FLET4207; the unused-capability warning too, no module uses it.",
     {"froglet.fletproj": STD + 'platforms linux\nlinux package flatpak\ncapability ⟪FLET4203⟫⟪FLET4207⟫contacts "Invite friends."\n',
      "main.flet": 'print("ok")\n'},
     runs={"linux": ["ok"]}),
case("permissions-literal", "§15.4.8", "`std.permissions` takes a literal requested capability: FLET4205 otherwise.",
     {"froglet.fletproj": STD + 'platforms mobile\ncapability camera "Scan documents."\n',
      "main.flet": 'include testcamera;\ninclude std.permissions as permissions;\nvar name = "camera"\n'
                   'print(permissions.status(⟪FLET4205⟫name))\nprint(testcamera.open())\n'}),
# ---------------------------------------------------------------- settings (§15.4.9)
case("settings-unknown-key", "§15.4.9", "An unknown key is FLET4210, with the nearest key (status-bar).",
     {"froglet.fletproj": STD + "platforms mobile\nios ⟪FLET4210⟫statusbar light\n", "main.flet": 'print("ok")\n'}),
case("settings-bad-value", "§15.4.9", "A value outside the key's table is FLET4211 at its first word.",
     {"froglet.fletproj": STD + "platforms mobile\nandroid min-os ⟪FLET4211⟫sixteen\n", "main.flet": 'print("ok")\n'}),
case("settings-repeated-key", "§15.4.9", "A key set twice is FLET4212 at the second line's key.",
     {"froglet.fletproj": STD + "platforms mobile\nandroid min-os 30\nandroid ⟪FLET4212⟫min-os 31\n", "main.flet": 'print("ok")\n'}),
case("settings-untargeted", "§15.4.9", "A settings line for a platform not targeted is FLET4110.",
     {"froglet.fletproj": STD + "platforms desktop\n⟪FLET4110⟫ios team ABCDE12345\n", "main.flet": 'print("ok")\n'},
     runs={"windows": ["ok"]}),
]

GENERATION = {
"generate-ios": dict(spec="§15.4.8-9", description="What frog writes into Info.plist (a subset, compared as a plist).",
  files={"froglet.fletproj": STD.replace("include std\n", "name notes\nversion 1.4.0\ninclude std\n") +
         'platforms ios\napp id com.example.notes\napp title "Notes"\nios encryption exempt\nios status-bar light\n'
         'capability camera "Photograph the pages you keep."\ncapability microphone "Record voice notes."\n'
         'capability location "Show the shops near you." approximate\ncapability local-network "Find printers." _ipp._tcp\n',
         "main.flet": 'print("ok")\n'},
  expected_file=("Info.plist", """<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<!-- A subset: the generated file contains at least these keys with these values. -->
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>com.example.notes</string>
  <key>CFBundleDisplayName</key><string>Notes</string>
  <key>CFBundleShortVersionString</key><string>1.4.0</string>
  <key>CFBundleVersion</key><string>1004000</string>
  <key>ITSAppUsesNonExemptEncryption</key><false/>
  <key>UIStatusBarStyle</key><string>UIStatusBarStyleLightContent</string>
  <key>NSCameraUsageDescription</key><string>Photograph the pages you keep.</string>
  <key>NSMicrophoneUsageDescription</key><string>Record voice notes.</string>
  <key>NSLocationWhenInUseUsageDescription</key><string>Show the shops near you.</string>
  <key>NSLocalNetworkUsageDescription</key><string>Find printers.</string>
  <key>NSBonjourServices</key><array><string>_ipp._tcp</string></array>
</dict>
</plist>
""")),
"generate-android": dict(spec="§15.4.8-9", description="What frog writes into AndroidManifest.xml (a subset, compared as XML).",
  files={"froglet.fletproj": STD.replace("include std\n", "name notes\nversion 1.4.0\ninclude std\n") +
         'platforms android\napp id com.example.notes\nandroid min-os 30\n'
         'capability camera\ncapability location "Shops near you." approximate\ncapability notifications\ncapability bluetooth\n',
         "main.flet": 'print("ok")\n'},
  expected_file=("AndroidManifest.xml", """<?xml version="1.0" encoding="utf-8"?>
<!-- A subset: the generated manifest contains at least these elements and attributes; it must NOT contain
     ACCESS_FINE_LOCATION (the location capability is approximate). -->
<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="com.example.notes"
          android:versionCode="1004000" android:versionName="1.4.0">
  <uses-sdk android:minSdkVersion="30" android:targetSdkVersion="36"/>
  <uses-permission android:name="android.permission.CAMERA"/>
  <uses-feature android:name="android.hardware.camera.any" android:required="false"/>
  <uses-feature android:name="android.hardware.camera" android:required="false"/>
  <uses-permission android:name="android.permission.ACCESS_COARSE_LOCATION"/>
  <uses-feature android:name="android.hardware.location.gps" android:required="false"/>
  <uses-permission android:name="android.permission.POST_NOTIFICATIONS"/>
  <uses-permission android:name="android.permission.BLUETOOTH_SCAN" android:usesPermissionFlags="neverForLocation"/>
  <uses-permission android:name="android.permission.BLUETOOTH_CONNECT"/>
  <uses-permission android:name="android.permission.BLUETOOTH" android:maxSdkVersion="30"/>
  <uses-permission android:name="android.permission.BLUETOOTH_ADMIN" android:maxSdkVersion="30"/>
  <uses-feature android:name="android.hardware.bluetooth_le" android:required="false"/>
</manifest>
""")),
"generate-windows-exe": dict(spec="§15.4.9", description="A Windows executable's application manifest always declares Common Controls 6.",
  files={"froglet.fletproj": STD.replace("include std\n", "name notes\nversion 1.4.0\ninclude std\n") +
         'platforms windows\napp id com.example.notes\ncapability camera\n',
         "main.flet": 'print("ok")\n'},
  expected_file=("app.manifest", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<!-- A subset: the generated manifest contains at least these elements. A camera capability adds nothing to an .exe. -->
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0" xmlns:asmv3="urn:schemas-microsoft-com:asm.v3">
  <dependency><dependentAssembly>
    <assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0"
                      processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/>
  </dependentAssembly></dependency>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application>
    <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>
  </application></compatibility>
  <asmv3:application><asmv3:windowsSettings>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2, unaware</dpiAwareness>
    <longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware>
    <activeCodePage xmlns="http://schemas.microsoft.com/SMI/2019/WindowsSettings">UTF-8</activeCodePage>
  </asmv3:windowsSettings></asmv3:application>
</assembly>
""")),
}

def strip(text, filename, diags):
    out, line, col, i = [], 1, 1, 0
    while i < len(text):
        m = MARK.match(text, i)
        if m:
            diags.append((filename, line, col, m.group(1), m.group(2)))
            i = m.end(); continue
        ch = text[i]; out.append(ch)
        if ch == "\n": line, col = line + 1, 1
        else: col += 1
        i += 1
    return "".join(out)

def plats(s):
    if not s: return ""
    ps = s.split(",")
    for p in ps: assert p in ORDER, p
    return " " + ",".join(sorted(ps, key=ORDER.index))

base = os.path.join(ROOT, "Tests", "Froglet.Conformance", "platforms")
if os.path.isdir(os.path.join(base, "cases")): shutil.rmtree(os.path.join(base, "cases"))
manifest = {"formatVersion": 1, "cases": []}
for c in CASES:
    d = os.path.join(base, "cases", c["id"]); os.makedirs(d)
    diags = []
    for name, text in c["files"].items():
        with open(os.path.join(d, name), "w", newline="\n") as f: f.write(strip(text, name, diags))
    diags.sort(key=lambda x: (x[0] != "froglet.fletproj", x[0], x[1], x[2], x[3]))
    lines = [f"# {c['description']}"]
    for (fn, l, col, code, ps) in diags:
        sev = "warning" if code in WARN else "error"
        lines.append(f"diagnostic {sev} {code} {fn}:{l}:{col}{plats(ps)}")
    if not any(code not in WARN for (_, _, _, code, _) in diags):
        for p in [p for p in ORDER if p in c["runs"]]:
            lines.append(f"run {p}")
            lines += [f"  > {o}" for o in c["runs"][p]]
    else:
        assert not c["runs"], c["id"]
    with open(os.path.join(d, "expected.txt"), "w", newline="\n") as f: f.write("\n".join(lines) + "\n")
    manifest["cases"].append({"id": c["id"], "kind": "check", "spec": c["spec"], "path": f"cases/{c['id']}",
                              "compileFor": c["compile_for"], "expected": f"cases/{c['id']}/expected.txt"})
for gid, g in GENERATION.items():
    d = os.path.join(base, "cases", gid); os.makedirs(d)
    for name, text in g["files"].items():
        with open(os.path.join(d, name), "w", newline="\n") as f: f.write(strip(text, name, []))
    fn, text = g["expected_file"]
    os.makedirs(os.path.join(d, "expected"))
    with open(os.path.join(d, "expected", fn), "w", newline="\n") as f: f.write(text)
    with open(os.path.join(d, "expected.txt"), "w", newline="\n") as f:
        f.write(f"# {g['description']}\ngenerate {list(g['files']['froglet.fletproj'].split('platforms ')[1].split()[0:1])[0]} expected/{fn}\n")
    manifest["cases"].append({"id": gid, "kind": "generate", "spec": g["spec"], "path": f"cases/{gid}",
                              "compileFor": "targeted", "expected": f"cases/{gid}/expected.txt"})
with open(os.path.join(base, "cases.json"), "w", newline="\n") as f:
    json.dump(manifest, f, indent=2); f.write("\n")
print(len(CASES), "check cases,", len(GENERATION), "generation cases")
