# std.platform

Source: Bundled/std.platform/project.pad. What the build of the program runs on, so one source builds for every target. Modules: `std.platform`. Tiers: vm, il, c, web.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Platform/StandardPlatformModule.cs (Froglet.StandardLibrary.Platform.StandardPlatformModule: the Froglet text it generates, exported declarations):

- `fun target(): String`: The target this build of the program runs on: "native" (the virtual machine, typed IL, frog build --lib) or "web" (frog build --target web). Examples: `std-platform-target`.
- `fun isNative(): Bool`: Whether this build runs natively. Examples: `std-platform-target`.
- `fun isWeb(): Bool`: Whether this build runs in a browser. Examples: `std-platform-target`.
- `fun name(): String`: The platform, as the page's root says it in data-platform: "web" in a browser; natively the operating system ("windows", "macos", "linux", "android", "ios"), the page's host's when a page is attached. Examples: `std-platform-name`.
- `fun form(): String`: The device's form, as the page's root says it in data-form-factor: "mobile", "tablet" or "desktop". A web build asks the browser once, when the program starts (a coarse pointer that cannot hover is a phone, or a tablet when the screen's shorter side is at least 600 CSS pixels); a native build attached to a page asks its host, and answers "desktop" without one. Examples: `std-platform-form`.
- `fun isMobile(): Bool`: Whether the device is a phone. Examples: `std-platform-form`.
- `fun isTablet(): Bool`: Whether the device is a tablet. Examples: `std-platform-form`.
- `fun isDesktop(): Bool`: Whether the device is a desktop or a laptop. Examples: `std-platform-form`.

Include, as the examples write it: `include std.platform as platform`.

## Example

Example `std-platform-form` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-platform-form): Adapt a layout to a phone, a tablet or a desktop. Its output is checked by `verify`.

```froglet
include std.platform as platform

fun columns(): Int {
    if (platform.isMobile()) {
        return 1
    }
    if (platform.isTablet()) {
        return 2
    }
    return 3
}
```

driver.flet, appended after the solution by the grader:

```froglet
print(columns(), platform.form(), platform.isDesktop())
```

Output of the driver:

```text
3 desktop true
```

Other examples that include it: `std-platform-target`, `std-platform-name`.
