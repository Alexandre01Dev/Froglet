# Froglet program corpus

Self-contained Froglet programs used for differential testing: VM vs typed IL today, VM vs JS (Node) in
phase A18 of LILLYFRAME_PROMPT.md. Every program needs only the standard module (`std`, exposed globally),
prints its results with `print`, and needs no engine host, native module or `froglet.fletproj`.

## Layout

- `programs/` — the sources. A single-file program is `programs/<id>.flet`; a multi-file program (imports
  `include a.b`) is a folder `programs/<id>/` whose entry is `main.flet`.
- `expected/<id>.out` — the exact stdout recorded from the VM (`\n` line endings).
- `corpus.json` — the manifest.

## Manifest (`formatVersion` 1)

```json
{
  "formatVersion": 1,
  "programs": [
    {
      "id": "compilation-l477",
      "path": "programs/compilation-l477.flet",
      "entry": "script",
      "expected": "expected/compilation-l477.out",
      "expectedErrorCode": "FLET4000",
      "source": "Tests/Froglet.Tests/CompilationTests.cs:477",
      "il": "divergent:different-output, threw FletIlThrownException"
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `id` | Stable unique id (kebab-case). |
| `path` | Entry file, relative to this folder. |
| `entry` | `script` (one file) or `multi-file` (entry plus imported modules next to it). |
| `expected` | Path of the recorded stdout, or `"record"` for a program not recorded yet (the test fails until it is). |
| `expectedErrorCode` | Optional. The runtime error code the VM ends with (the program's uncaught `throw`, e.g. `FLET4000` or a class name); stdout before the error is still compared. |
| `source` | Where the program comes from (test file and line of the inline snippet, or example path). |
| `il` | Recorded typed-IL status: `match` (same stdout and same success/failure as the VM), `fallback:FLETILxxxx` (IL tier refuses the module) or `divergent:…` (compiles but behaves differently — a known IL gap). |

## Running and recording

`Tests/Froglet.Tests/CorpusTests.cs` runs every program on the VM against `expected`, and on the IL tier
against `il`:

```bash
dotnet test Tests/Froglet.Tests/Froglet.Tests.csproj --filter FullyQualifiedName~CorpusTests
# (re)record expected outputs, error codes and IL statuses into this folder:
FROGLET_CORPUS_RECORD=1 dotnet test Tests/Froglet.Tests/Froglet.Tests.csproj --filter FullyQualifiedName~CorpusTests
```

To add a program: drop it in `programs/`, add an entry with `"expected": "record"`, record, then review the
diff of `expected/` and `corpus.json` before committing. Never re-record to make a regression pass.

## Origin

Extracted from inline snippets of `Tests/Froglet.Tests/*.cs` that print and run with only `std`, from
`Examples/Froglet/*.flet` (excluding host-dependent ones: `core/`, `events.flet`, `packages/`,
`il_*`, `interop/`, `project_startup/`, `generated_native_attributes.flet`, `errors/`) and from
`Editors/VSCode/test/fixtures`. `Examples/FrogWeb` is not executable and is excluded. Snippets that test
compile errors, need custom native modules (`tick`, `game.start`), feature manifests (LanguageModdingTests)
or a project manifest were left out.
