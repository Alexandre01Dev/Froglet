# Froglet local preview packages

This opt-in workflow produces packages for local evaluation, not a release or publication. It does not configure a
feed, push packages, or modify LillyFrame. The repository's `LICENSE` is proprietary and requires author permission;
all three packages carry that exact license file and require acceptance. Do not redistribute without permission.

## Build and check

Requirements: .NET 10 SDK, Python 3 and a POSIX shell. Choose an **existing** output directory you control; a fresh
directory avoids collisions. This example uses a temporary directory, not the integration feed:

```sh
feed=$(mktemp -d "${TMPDIR:-/tmp}/froglet-feed.XXXXXXXX")
scripts/pack-local.sh --output "$feed" --version 0.2.0-preview.1
Tests/Froglet.PackageSmoke/test-safety.sh
Tests/Froglet.PackageSmoke/run.sh "$feed" 0.2.0-preview.1
```

The default version is `0.2.0-preview.1`; `--version` accepts the canonical subset
`MAJOR.MINOR.PATCH-preview.N`, with no leading zeroes, paths or build metadata. Use a new version or directory for
another build. The script refuses existing package names, even symlinks, and atomically links staged packages into the
chosen directory without overwriting. If another writer races it, publication can stop partway; inspect the directory
and remove only your own artifacts before retrying. Staging cleanup removes only the directory it created. Builds use
normal project `bin`/`obj` directories and NuGet's configured cache. No package is committed. This is a deterministic
procedure and dependency graph, not a claim that ZIP files are byte-for-byte reproducible. Pack from a clean,
reviewed commit if provenance matters: NuGet may stamp the current Git commit even when the working tree is dirty.

Normal restore uses configured sources and NuGet's normal vulnerability audit; it may contact them. For a disconnected
machine whose global NuGet cache already contains all build dependencies, add `--offline`. That option clears restore
sources and disables NuGet audit for that restore, so **no vulnerability data is checked**; it fails if the cache is
incomplete. Audit separately on a connected machine before any distribution. The generator build needs the cached
Roslyn 4.14.0 package and its restore dependencies; InterfaceModel needs the netstandard restore dependencies. The
smoke consumer itself always restores only from the supplied local feed, with a new isolated package and HTTP cache.
It does not use a ProjectReference or a global feed.

## Contents and consumption

| Package ID | Assets | Dependency |
| --- | --- | --- |
| `Froglet` | `lib/net10.0` and `contentFiles/any/any/Froglet/Interfaces/std.fleti` | `Froglet.InterfaceModel` at the exact same preview version |
| `Froglet.InterfaceModel` | `lib/netstandard2.0` | None in the package |
| `Froglet.Sdk` | Experimental `netstandard2.0` Roslyn analyzer, its InterfaceModel DLL, and `buildTransitive` props/targets | No runtime dependency; explicitly reference `Froglet` alongside it |

`Froglet.Generators` is the assembly name; its existing package ID is **Froglet.Sdk**, not Froglet.Generators. It has
two source generators: script bindings and native C# adapters. It bundles only the first-party InterfaceModel DLL next
to the analyzer. Roslyn and its dependencies are supplied by the compiler host, not bundled; Roslyn 4.14.0 is a build
dependency under its own licensing, not a runtime package dependency. The tested host is .NET SDK 10.0.103 on macOS
arm64. Other SDKs, IDE/design-time hosts and architectures are not validated by this workflow.

A .NET 10 consumer can reference `Froglet` and, optionally, `Froglet.Sdk` at the same preview version using its own
local NuGet source. For example, with centrally managed versions, declare those two IDs in
`Directory.Packages.props` and add versionless `PackageReference`s in the project; `PrivateAssets="all"` is appropriate
for the SDK. No cross-repository project reference is needed. The SDK needs real Froglet runtime APIs when generated
code is compiled.

A direct package consumer gets `Froglet/Interfaces/std.fleti` in build and publish output. This file is a tooling
contract; Froglet execution uses native descriptors registered by `StandardFletModule`, not the file itself. The
existing checked-in contract predates the current renderer: it omits the `Error` type and differs in comments and
formatting. The smoke test checks the `print`, `str` and `String.toUpper` signatures against runtime metadata and
executes them; it does not assert complete contract parity. Regenerating and reviewing the contract is follow-up work.
Other layouts such as transitive content through an intermediate package have not been verified.

The smoke test checks package ZIP entries, license and version metadata, exact dependency pinning, and equality of the
bundled analyzer's InterfaceModel DLL with the separate package. It builds and runs a fresh package-only net10.0
consumer with the SDK and a second runtime-only consumer, checks copied and published `std.fleti`, calls
`FletCompilation`, executes standard and generated native functions, compiles script-generated `PlayerFlet` bindings,
and checks the physical generated native `.fleti` against runtime descriptors. Warnings are errors in the consumer so analyzer-load warnings fail the test.

This is a partial A13 step. Publishing or selecting a shared feed, validating LillyFrame's actual package integration,
full standard-interface parity, and verifying additional hosts/platforms are separate work.
