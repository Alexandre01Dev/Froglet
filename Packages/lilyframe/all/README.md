# lilyframe.all

LilyFrame's native libraries for Froglet, added together:

```sh
frog add lilyframe.all          # adds the five packages below; each is granted ffi (frog add asks)
```

| Package | What it gives |
|---|---|
| `lilyframe.jsbridge` | JavaScript worlds: QuickJS, LilyFrame's emulated DOM, grants, memory and time limits |
| `lilyframe.compiler` | a site's page compiled for a window of a given size |
| `lilyframe.ui` | the UI core's SVG engine: natural sizes, RGBA pictures |
| `lilyframe.webview` | the life cycle that starts, suspends and unloads web views |
| `lilyframe.host` | the page host's settings, and page bundles laid out and read back |

Version 0.0.1 of the pack omits `lilyframe.cronet` (Chromium's network stack).

A pack carries no code: import the packages themselves (`import lilyframe.jsbridge.{World, open};`); `import
lilyframe.all` is refused. What each one does not bind yet is in its README and in
`Packages/lilyframe/README.md` in the Froglet source tree.

## Licences

For LilyFrame's own files, choose [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt),
[Community](LICENSES/Community.md) if eligible, or [Enterprise](LICENSES/Enterprise.md) by written agreement.
See the [licence notice](LICENSE) and [exclusions](LICENSES/EXCLUSIONS.md) for what each route covers.
