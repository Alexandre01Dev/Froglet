# Froglet local preview packages

This opt-in workflow produces packages for local evaluation, not a release or publication. It does not configure a
feed, push packages, or modify LillyFrame. The three packages
declare `MIT OR Apache-2.0` and carry the repository's `LICENSE-MIT` and `LICENSE-APACHE` files. Since 2026-12-19
the tools are under MPL-2.0 (root `LICENSE`): `Froglet.Sdk` and `Froglet.InterfaceModel` are MPL-2.0 and `Froglet`
holds both parts, but their `.csproj` metadata is not changed yet (the C# projects are frozen; HANDOVER-licence.md).

## Build and check

Requirements: .NET 10 SDK, Python 3 and a POSIX shell. Choose an **existing** output directory you control; a fresh
directory avoids collisions. This example uses a temporary directory, not the integration feed:

```sh
feed=$(mktemp -d "${TMPDIR:-/tmp}/froglet-feed.XXXXXXXX")
commit=$(git rev-parse --verify HEAD)  # or supply the full SHA explicitly
scripts/pack-local.sh --output "$feed" --version 0.2.0-preview.1 --offline
Tests/Froglet.PackageSmoke/test-safety.sh
Tests/Froglet.PackageSmoke/run.sh "$feed" 0.2.0-preview.1 --expected-commit "$commit"
```

The default version is `0.2.0-preview.1`; `--version` accepts the canonical subset
`MAJOR.MINOR.PATCH-preview.N`, with no leading zeroes, paths or build metadata. Every packaging and smoke entry point
uses the same strict version validation before building paths, opening archives or invoking MSBuild. Use a new version
or directory for another build. The script refuses existing package names, even symlinks, and atomically links staged packages into the
chosen directory without overwriting. If another writer races it, publication can stop partway; inspect the directory
and remove only your own artifacts before retrying. Staging cleanup removes only the directory it created. Builds use
normal project `bin`/`obj` directories and NuGet's configured cache. No package is committed. This is a deterministic
procedure and dependency graph, not a claim that ZIP files are byte-for-byte reproducible. Pack from a clean,
reviewed commit and independently record/verify package hashes if provenance matters: NuGet may stamp the current
Git commit even when the working tree is dirty. A matching nuspec commit is **not** a cryptographic attestation of the
package contents or a clean source tree. The smoke requires an explicit full 40- or 64-digit expected commit and checks
all three archives; missing/mismatched repository metadata fails. The script does not infer a commit from Git. If
building from an archive without Git metadata, pack may omit it and verification will report a missing commit; supply a
known SHA to the smoke, and use a Git checkout or separately arrange valid package metadata.

Without `--offline`, restore uses configured sources and explicitly enables NuGet audit; it may contact those sources.
With `--offline`, the script pins restore to a fresh empty local source and empty fallback directory, clears additional
sources and audit-source configuration, and keeps the existing global package cache. Audit is disabled **only** for that
restore, so no vulnerability data is checked; it fails if the cache is incomplete. Audit separately on a connected
machine before any distribution. The generator build needs the cached Roslyn 4.14.0 package and its restore dependencies;
InterfaceModel needs the netstandard restore dependencies. The smoke pins restore sources and fallback folders, uses a
fresh private package/HTTP cache, enables NuGet audit, and verifies the effective graph and package hashes against the
supplied feed. A local folder generally has no vulnerability data: this is not a successful vulnerability audit. There
is no ProjectReference or global package feed in the smoke.

These controls constrain NuGet restore for the tested projects and SDK; they are not an OS network sandbox. SDK
workload resolution/advertising, plugins, custom MSBuild tasks, credential providers and other processes may have their
own behavior. Disable/configure those separately when network isolation is required. Feed and temporary paths for
pinned restores must not contain `;`, `,`, or `%`, which MSBuild treats specially.

For `pack-local.sh`, in **both** normal and offline modes, the output directory and its resolved physical path must not
contain `;`, `,`, `%`, `$`, `@`, `'`, `"`, `(`, `)`, `*`, `?`, or `\`, nor control characters, invalid Unicode
surrogates or Unicode line/paragraph separators. This conservative restriction prevents MSBuild property parsing,
escaping or path normalization from redirecting output. Validation happens before staging or invoking `dotnet`, including
when a safe-looking symlink resolves to an unsafe directory. Ordinary spaces and Unicode letters are supported.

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
checked-in standard interface is synchronized with the serialized live descriptor, including `Error` properties,
version headers and writable annotations. The package consumer requires exact text equality with
`FletLibraryInterfaceGenerator.Generate(host, "std")` in both build and publish output. It additionally exercises
`print`, `str` and `String.toUpper` at runtime. Other layouts such as transitive content through an intermediate
package have not been verified.

For an exact audit against `FletLibraryInterfaceGenerator.Generate(host, "std")`, run:

```sh
Tests/Froglet.PackageSmoke/run.sh "$feed" 0.2.0-preview.1 --expected-commit "$commit" --audit-std
```

The audit must pass; it also deliberately alters the disposable consumer's copied interface and requires the modified
file to fail. The normal smoke likewise fails on any difference. These checks cover serialization of the live standard
descriptor, **not** a complete semantic round-trip for every `.fleti` interface:

- The `std` module reports library version `0.1.0` and API `V1` in its headers. These are native-module metadata,
  distinct from the `0.2.0-preview.1` NuGet package version.
- InterfaceModel renders `ref` and optional markers, but it has no `.fleti` parser and its parameter model does not
  store explicit default values; optionality records arity, not a default value.
- The language server's separate reader is a partial, regex-based tooling parser, not an inverse of the canonical
  renderer. Its structured parameter model has no `ref` flag, does not capture explicit defaults, and its parameter
  parser can conflate a nullable type's `?` with optionality. Renderer equality does not prove complete editor/parser
  behavior for such signatures.

The smoke test checks package ZIP entries, license, version and expected commit metadata, exact dependency pinning,
and equality of the bundled analyzer's InterfaceModel DLL with the separate package. It builds and runs a fresh
package-only net10.0 consumer with the SDK and a second runtime-only consumer, checks copied and published `std.fleti`,
calls `FletCompilation`, executes standard and generated native functions, compiles script-generated `PlayerFlet`
bindings, and checks the physical generated native `.fleti` against runtime descriptors. Warnings are errors in the
consumer so analyzer-load warnings fail the test.

For the source-isolation regression, provide two complete local feeds of the *same version*, built at different known
commits (with the same checked-in std contract and license):

```sh
Tests/Froglet.PackageSmoke/test-feeds.sh "$feed_a" "$feed_b" 0.2.0-preview.1 "$commit_a" "$commit_b"
```

This poisons inherited source/fallback settings with B and verifies A's effective sources and resolved package hashes;
it also removes a transitive package from A and expects restore to fail, tests mixed-commit archives, and tests offline
packing with an empty global cache and local B containing the cached netstandard prerequisites. The latter requires
`NETStandard.Library` 2.0.3 and `Microsoft.NETCore.Platforms` 1.1.0 nupkgs in the existing global cache.

This is a partial A13 step. Publishing or selecting a shared feed, validating LillyFrame's actual package integration,
full interface-model/parser semantics, and verifying additional hosts/platforms are separate work.
