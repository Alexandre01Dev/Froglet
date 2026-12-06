# lilyframe.all

LilyFrame's native libraries for Froglet, added together:

```sh
frog add lilyframe.all          # adds the five packages below; each is granted ffi (frog add asks)
```

| Package | What it gives |
|---|---|
| [lilyframe.jsbridge](../jsbridge/README.md) | JavaScript worlds: QuickJS, LilyFrame's emulated DOM, grants, memory and time limits |
| [lilyframe.compiler](../compiler/README.md) | a site's page compiled for a window of a given size |
| [lilyframe.ui](../ui/README.md) | the UI core's SVG engine: natural sizes, RGBA pictures |
| [lilyframe.webview](../webview/README.md) | the life cycle that starts, suspends and unloads web views |
| [lilyframe.host](../host/README.md) | the page host's settings, and page bundles laid out and read back |

[lilyframe.cronet](../cronet/README.md) (Chromium's network stack) is not in 0.1.0: it is published, and joins the pack,
once its library, liblfnet, is built for Linux and Windows.

A pack carries no code: import the packages themselves (`import lilyframe.jsbridge.{World, open};`); `import
lilyframe.all` is refused. What each one does not bind yet is in its README and in
[the family's README](../README.md).
