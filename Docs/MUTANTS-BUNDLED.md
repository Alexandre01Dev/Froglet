# Mutation testing of the bundled packages

The code of Docs/DESIGN-BUNDLED-PACKAGES.md: the catalog (`Froglet/ProjectSystem/Bundled/`), the aliases in
`FletHost` and `FletHostBuilder`, and FLET1725 and the aliases' `exclude` and messages in `SourceModuleGraph`.

## Stryker on the catalog

Stryker.NET 5.2.0 on the agents VM (Linux), per-test coverage, concurrency 3, with the tests whose name holds `Bundled`
(and `FrogSupplyChainTests` in the third pass):

```json
{
  "stryker-config": {
    "project": "Froglet.csproj",
    "test-projects": ["../Tests/Froglet.Tests/Froglet.Tests.csproj"],
    "test-case-filter": "FullyQualifiedName~Bundled",
    "mutate": [
      "**/ProjectSystem/Bundled/FletBundledManifestReader.cs",
      "**/ProjectSystem/Bundled/FletBundledCatalog.cs",
      "**/ProjectSystem/Bundled/FletBundledPackage.cs"
    ],
    "concurrency": 3,
    "coverage-analysis": "perTest"
  }
}
```

A pattern without `**/` matches nothing and Stryker then mutates the whole project: the first try was stopped.

| Pass | Tested | Killed | Survived | Score |
|---|---|---|---|---|
| 1 (e096ed35, phase 1) | 317 | 274 | 43 | 86.44 % |
| 2 (c26cf023, tests and simplifications from pass 1) | 321 | 314 | 7 | 97.82 % |
| 3 (2de5c614, phase 2: aliases, Search, Near) | 337 | 331 | 6 | **98.22 %** |

Pass 1's survivors that were real gaps got tests (see the commit c26cf023): each refused key's reason, a key or a role
written twice, an unknown role, the capability list, the exception's heading, null arguments, keyword and segment
boundaries, and the claims of internal modules and aliases. Those last ones survived because the shipped catalog is
built once per process (a `Lazy`): a mutant switched on after it is never seen, so they are tested on catalogs built
by `Load`. Two conditions were removed instead, being redundant (the slash checks of a bundled path, IsModuleName's
length check). Pass 2 found one more gap, a module listed as internal too.

The six left are equivalent:

| Where | Mutant | Why nothing can see it |
|---|---|---|
| `FletBundledCatalog.PackageOfModule`, `ModuleOfAlias` | `ThrowIfNull` removed | The dictionary lookup that follows throws the same `ArgumentNullException`. |
| `FletBundledManifestReader.Read` | `ThrowIfNull(text)` removed | `FletManifestSyntax.IsBlock` throws the same exception first. |
| `FletBundledCatalog.PackageOfModule` | `dot <= 0` → `dot < 0` | A path starting with `.` then looks up `""`, which no package claims, and the next turn returns null. |
| `FletBundledManifestReader.Read` | the name's default `string.Empty` changed | It is read only when the name was there; without one the manifest is refused before the package is made. |
| `FletBundledManifestReader.ReadImplementation` | `shape != Property \|\| value is null` → `&&` | The parser gives a value to properties only, so both halves are always equal. |

## By hand, where Stryker could not compile

In the third pass every mutant of `FletHost.cs`, `FletHostBuilder.cs` and `SourceModuleGraph.cs` ended as a compile
error: a mutation elsewhere in the assembly made Stryker's safe mode roll back whole methods. Those lines were mutated
by hand instead, one at a time, each build tested with the same filter (`Bundled|FrogSupplyChainTests`).

25 mutants: each check of an alias's lookup bypassed, each use of `CanonicalModuleName` replaced by the written
name, the alias's functions not added, the worker host built without aliases, FLET1725's report, its message's parts
and its conditions dropped. The first round killed 18 of 22. The survivors:

| Mutant | Outcome |
|---|---|
| M03: `FletHostBuilder` keeps an alias whose name a registered module already has | Real gap: the test registered `codec` without `std.codec`, so the previous check skipped it anyway. The test now registers both. Killed. |
| M15: `ResolveFeatures` checks a file's `exclude` against the written include | Real gap, and a bug behind it: a feature's `requires` was compared with the includes as written, so a feature requiring `std.fory` refused `include fory` (FLET1604). The includes and the requirement are now compared by module (M23, M24, M25 cover the three places). Killed, with M23–M25. |
| M11: `GetEventsForModule` without `CanonicalModuleName` | Equivalent: aliases come only from the shipped catalog, and none of the modules they point to (`std.http`, `std.fory`, `std.codec`) declares events. |
| M18: FLET1725 without the `!installed.TryGet(segments[0])` guard | Equivalent once feat/owner-names lands: it refuses packages of the owners `std` and `froglet` (FLET1516), so no installed package can be named like a bundled module's first segment. Until then, the guard leaves such a package's module to the package. |

Final: 25 mutants, 23 killed, 2 equivalent.
