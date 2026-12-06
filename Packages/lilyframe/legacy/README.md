# LilyFrame's old package names

Before owners, two LilyFrame packages were published as `lilyframe_jsbridge` and `lilyframe_webview` (0.1.0,
Windows only, made from FrogEngine-Csharp's `LilyFrame.JsBridge/package` and `LilyFrame.WebView/package`). They are
now `lilyframe.jsbridge` and `lilyframe.webview`. The 0.1.0 versions are not yanked: projects that lock them keep
installing them.

**The 0.1.1 versions were published, then yanked (2026-12-06).** A frog from before `project.pad` cannot read their
manifest, so a project on `^0.1.0` with such a frog would have resolved a version it cannot install. 0.1.0 stays the
version under each old name, and the registry's aliases send frogs with owners to the new packages. The folders are
kept as what was published.

This folder holds their 0.1.1. It is 0.1.0 plus a deprecation notice, in the
description (what `frog search` shows), the README and the module's comment. Two choices, and why:

- **The same native libraries as 0.1.0, byte for byte.** A project on `^0.1.0` gets 0.1.1 on its next `frog update`.
  A 0.1.1 without the library, or with a newer build, could break a FrogLight that loads it from there.
- **No dependency on the new package.** frog from before owners accepts only `[a-z0-9_]` in a package name
  (`FletPackageMetadataBuilder.IsValidPackageName` on froglet main before owner-names), so `dependency
  lilyframe.jsbridge ^0.1.0` would make 0.1.1 uninstallable for exactly the frogs that still install it. Frogs with
  owners never install it anyway once the alias is set: they resolve the old name to the new package, lock the
  canonical name and say the old one is deprecated.

Order of the steps on frogpkg:

1. Publish `lilyframe.jsbridge` and `lilyframe.webview` (the aliases need their targets to exist).
2. Publish `lilyframe_jsbridge` 0.1.1 and `lilyframe_webview` 0.1.1 from these folders, natives copied from the 0.1.0
   archives (see each README).
3. `frogpkg admin alias lilyframe_jsbridge lilyframe.jsbridge` and `frogpkg admin alias lilyframe_webview
   lilyframe.webview`. After this, nobody publishes under the old names, and their versions stay served to frogs from
   before owners.

FrogLight reads both names (lilyframe's `native/lilyframe-host/src/project.rs`). That covers a project that still
lists the old name, and also an aliased lock: `requires` keeps the old name, the package is installed under the new
one, and `aliases` links the two.
