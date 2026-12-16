# Find out which operating system the program runs on

`platform.name()` is "windows", "macos", "linux", "android", "ios" or "web": one system, never a family such as "unix" or "desktop" (those are `@platform` names). The output below is from a Linux machine.

Signatures:
```froglet
module std.platform
export fun name(): String
```

Output:
```text
HOME
```

Not: `if (platform.name() == "unix")` — prints `USERPROFILE` instead of `HOME`.

Keywords: operating system, os name, platform.system, process.platform, uname, Environment.OSVersion, std.platform
