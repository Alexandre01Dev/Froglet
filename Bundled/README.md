# Bundled packages

Everything that ships with Froglet is a package like any other: the standard library (`std.*`) and the language's own
pieces (`froglet.*`). Each folder here is one package, named `owner.name` (the owner is `std` or `froglet`, reserved
to the language), with its `project.pad`, its contracts (`interfaces/*.fleti`), its Froglet sources when it has
some, and later its docs and examples. The toolchain embeds these folders in `Froglet.dll`
(`Froglet/ProjectSystem/Bundled/FletBundledCatalog.cs`): nothing is downloaded, and a bundled package's version is
the toolchain's.

Design and rules: [Docs/DESIGN-BUNDLED-PACKAGES.md](../Docs/DESIGN-BUNDLED-PACKAGES.md).

## Adding a module that ships with Froglet

`Tests/Froglet.Tests/BundledCatalogTests.cs` fails until every `IFletModule`, generated module provider, source module
provider and lowering handler of the shipped assemblies (Froglet, Froglet.Fory, Froglet.Js, Froglet.Workbench) is
claimed by exactly one package here. To add one:

1. Create `Bundled/<owner>.<name>/project.pad`:

   ```flet
   project std.example {
       bundled
       description = "One line on what it gives"
       license     = "Froglet"
       capabilities  net                      // what its module declares (FletModuleInfo.Capability), if anything
       modules       std.example
       implementation {
           module = "Froglet.StandardLibrary.Example.ExampleModule"
       }
   }
   ```

   Roles: `module` (an `IFletModule`), `generated` (an `IFletGeneratedModuleProvider`), `provider` (an
   `IFletSourceModuleProvider`), `lowering` (an `IFletLoweringHandler`); `kind syntax` or `kind feature` for a package
   that brings no module. `internal` lists modules the package uses itself; `aliases` older paths of its one module
   (`aliases http` in std.http), which every host that registers the module resolves to it (FletHost.CanonicalModuleName).
   A package that brings syntax (keywords and their lowering) names its language extension, a file of its folder:
   `extension = "froglet-package.json"`. The extension's id is the package's name, each feature is named
   `<package>.<feature>`, and its `"syntaxLevel"` says how it is offered; a `recommended` one is on in every project
   unless the project's `syntax.deny` names it (FROGLET_SPEC.md 15.1, "Library syntax"). Its lowering is declarative,
   a handler named under `implementation { lowering = ... }`, or a `froglet` lowering in a `.flet` file of the folder.
   Such a package may have no `implementation` block at all.
2. Put its contract in `interfaces/` and its Froglet sources at the folder's root (read them with
   `FletBundledCatalog.ReadShippedFile("std.example/example.flet")`).
3. Add its name to `The_toolchain_ships_these_packages` in the test.
