# lilyframe_webview (deprecated)

**This package is now [`lilyframe.webview`](../../webview/README.md).** Version 0.1.1 is the last under this name.
It changes nothing but this notice: the same native libraries as 0.1.0, so a project on `^0.1.0` keeps working.

This re-release of 0.1.0 keeps its [MIT licence](LICENSE). For `lilyframe.webview`, see the [current licensing options](../../LICENSE). Earlier releases retain the terms supplied with them.

To move a project:

```sh
frog remove lilyframe_webview
frog add lilyframe.webview
```

With a frog that knows owners, `frog migrate` does it for you, imports included, and `frog install` already says the
old name is deprecated. FrogLight takes either name while the old one exists. A project that lists both uses
`lilyframe.webview` and logs that it found both.

What `lilyframe.webview` adds: the web view's C API bound for Froglet. A project can drive off-screen web views from
its own code, besides the host loading the library for WebView components.

## Making the package (publishers)

The files in `native/win-x64/` are not committed. Copy them out of the published `lilyframe_webview` 0.1.0 archive:
0.1.1 ships the very same files. The copies kept in FrogEngine-Csharp
(`LilyFrame.WebView/runtimes/win-x64/native/`, last changed in a85aee4f) have these SHA-256:

| File | SHA-256 |
|---|---|
| `lilyframe_webview.dll` | `b043c0c5e800011649f298aed428462a7237bf9f70ed04f54801aec3ac80e159` |
| `WebView2Loader.dll` | `d3fce90bdeecb08596e377dea6a316354dd8949e32ff09b89d51be00c14e21b6` |

If the 0.1.0 archive holds other files, ship the archive's. Then:

```sh
frog publish --registry <registry>
```

Publish it **before** the registry's alias `lilyframe_webview -> lilyframe.webview` is set: once the alias exists,
nobody publishes under the old name. See [../README.md](../README.md) for the order of the steps.
