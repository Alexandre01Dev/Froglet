# Mutation testing of the run-time grants

Tool: Stryker.NET 5.2.0 on the Linux agents VM, with `Tests/Froglet.Tests` filtered on `FrogGrantsTests`, per-test
coverage, concurrency 3. Only the lines this work added are mutated (`scripts/stryker-added-lines.sh`, whole files for
new ones). Two runs, one per project: `Froglet` (`FletRuntimeGrants.cs`, `StandardFsModule.cs`, `StandardEnvModule.cs`,
the grant check of `HttpFletModule.cs`, the optional capabilities of `FletProjectForbidsReader.cs`,
`FletPackageMetadataBuilder.cs`, `FletPackageMetadata.cs` and `SourceModuleGraph.cs`) and `Froglet.Packages` (the
optional capabilities of `FrogInstaller.cs` and `FrogRegistryModels.cs`). Both together take about 13 minutes.

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`; mutants that do not compile are not
counted.

| Pass | Froglet | Froglet.Packages |
|---|---|---|
| 1 (e83c3da, 61 tests) | 278 killed, 85 survived, 63 not covered: 65.3 % | 6 killed, 2 survived, 13 not covered: 28.6 % |
| 2 (9f2777c, 74 tests) | 346 killed, 46 survived, 47 not covered: 78.8 % | 17 killed, 3 survived, 1 not covered: 81.0 % |

Pass 1 found two defects, fixed in 9f2777c: on Linux, `CheckRead`/`CheckWrite` threw `ArgumentException` for a path
holding a NUL (it is now refused), and "cannot be write" read wrongly. The tests it led to: `Unrestricted`'s accessors,
`FullPath`, every refusal message, endpoints at their edges, a wildcard against its bare domain, a path through 41
links, a link to `/dev`, std.fs writing without a BOM and listing in order, std.env refusing `A=B`, a port the host
imposes, and an index whose capabilities disagree with the archive.

What pass 2 still leaves, and why it stays:

- Windows only (all of the 47 not covered in `Froglet` but 6): `\server`, `\?\`, `//server`, `NUL`, `COM1`… are
  checked on Windows only, and the VM runs Linux. `DevicesAndSharesAreNeverGranted` covers them on Windows (run on the
  PC: 74 of 74). The path comparison's `OrdinalIgnoreCase` on Windows and macOS is the same case on Linux.
- Equivalent mutants in `Resolve`: `DirectoryInfo` or `FileInfo` both read a link's target; `returnFinalTarget: false`
  and a missing `break` are caught by the loop starting again from the target; `Path.Combine(target, "")` is the target.
- Equivalent mutants in `FletNetGrant.TryParse`: `scheme > 0`, `slash > 0`, `close <= 0` and `colon > 0` change only
  inputs that a later check refuses anyway (an empty host).
- Module registration metadata: `realTimeSafe`, `mayAllocate` and the descriptions of `std.fs` and `std.env`, which
  no run-time check reads; the list identity counter's starting value.
- Messages: some clauses replaced by `""`; the tests assert the sentences people rely on.
- A file over 64 MiB for `readText` (`MaxReadBytes`): not built in a test.
