# Adapt a layout to a phone, a tablet or a desktop

`platform.isMobile()`, `platform.isTablet()` and `platform.isDesktop()` read the device's form, also given by `platform.form()`; on the virtual machine, and natively without a page, the form is "desktop". `name()` is the system, not the form.

Signatures:
```froglet
module std.platform
export fun form(): String
export fun isMobile(): Bool
export fun isTablet(): Bool
export fun isDesktop(): Bool
```

Output:
```text
3 desktop true
```

Not: `if (platform.name() == "desktop") { return 3 }` — prints `1 desktop true` instead of `3 desktop true`.

Keywords: form factor, isMobile, isTablet, isDesktop, responsive layout, media query, device type, std.platform
