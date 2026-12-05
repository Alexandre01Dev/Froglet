# Mutation testing of the `forbid` lines

Tool: Stryker.NET 5.2.0 on the Linux agents VM, with `Tests/Froglet.Tests` filtered on `FrogForbidTests`, per-test
coverage, concurrency 3. Only the lines this work added are mutated: `scripts/stryker-added-lines.sh <base> <project>
<files…>` turns `git diff -U0` into Stryker `mutate` entries with character spans (whole files for new ones). Two
runs, one per project: `Froglet` (`FletProjectForbids*.cs`, `CheckForbidden` and its helpers in
`SourceModuleGraph.cs`, the FLET1747 lines of `FletInstalledPackages.cs`, the loader's lines) and `Froglet.Packages`
(`FrogForbidMessages.cs`, `FrogSearchFilter.cs`, the forbid parts of `FrogResolver.cs`, `FrogInstaller.cs` and
`FrogSourceScan.cs`). Both together take about 8 minutes.

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`; mutants that do not compile are not
counted.

| Pass | Froglet | Froglet.Packages |
|---|---|---|
| 1 (1067205, 32 tests) | 102 killed, 51 survived, 7 not covered: 63.8 % | 46 killed, 43 survived, 18 not covered: 43.0 % |
| 2 (7e4bcfa, 49 tests) | 119 killed, 41 survived: 74.4 % | 83 killed, 21 survived, 3 not covered: 77.6 % |

What pass 2 still leaves, and why it stays:

- Messages: most survivors replace a sentence by `""`. The tests assert the sentences people rely on (the forbid
  line, the chain, "No command-line option overrides a 'forbid'"), not every clause.
- Equivalent mutants: `ConfigureAwait(true)`, `writable: true` on a read-only stream, `||` turned `&&` in a bounds
  check whose line always exists, `continue` or `return` removed after a diagnostic that already fails the manifest,
  `FletProjectForbids.None` for an empty list.
- `GeneratedReach` (a host-generated module's reach): the generated module is itself checked as a module of the graph,
  so removing a line of its transitive summary still leaves one FLET1739. Defence in depth, kept.
- `request.Exact is { Count: > 0 }` in the installer is the line's older condition, only re-wrapped here.
- A source file over 32 MiB in an archive (`MaxSourceBytes`): not built in a test.
