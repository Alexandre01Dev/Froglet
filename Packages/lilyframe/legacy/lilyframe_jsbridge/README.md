# lilyframe_jsbridge (deprecated)

**This package is now [`lilyframe.jsbridge`](../../jsbridge/README.md).** Version 0.1.1 is the last under this name.
It changes nothing but this notice: the same native library as 0.1.0, so a project on `^0.1.0` keeps working.

This re-release of 0.1.0 keeps its [MIT licence](LICENSE). For `lilyframe.jsbridge`, see the [current licensing options](../../LICENSE). Earlier releases retain the terms supplied with them.

To move a project:

```sh
frog remove lilyframe_jsbridge
frog add lilyframe.jsbridge
```

With a frog that knows owners, `frog migrate` does it for you, imports included, and `frog install` already says the
old name is deprecated. FrogLight takes either name while the old one exists. A project that lists both uses
`lilyframe.jsbridge` and logs that it found both.

What `lilyframe.jsbridge` adds: Linux as well as Windows, and the bridge's C API bound for Froglet. A project can use
JavaScript worlds from its own code, besides the host loading the bridge for iframes' pages.

## Making the package (publishers)

`native/win-x64/lilyframe_jsbridge.dll` is not committed. Copy it out of the published `lilyframe_jsbridge` 0.1.0
archive: 0.1.1 ships the very same file. The copy kept in FrogEngine-Csharp
(`LilyFrame.JsBridge/runtimes/win-x64/native/`, last changed in a85aee4f) has this SHA-256:

| File | SHA-256 |
|---|---|
| `lilyframe_jsbridge.dll` | `9703322d2b2da58b3d29d99e61fa55e193fb553ee8aa8e4096ffd6b83593cfc4` |

If the 0.1.0 archive holds another file, ship the archive's. Then, with a frog from before owners or one with them:

```sh
frog publish --registry <registry>
```

Publish it **before** the registry's alias `lilyframe_jsbridge -> lilyframe.jsbridge` is set: once the alias exists,
nobody publishes under the old name. See [../README.md](../README.md) for the order of the steps.
