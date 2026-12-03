# Engine contracts (snapshot)

FrogEngine is a Froglet host: it gives scripts the `core` module (and FrogStudio the `studio` module). Their
contracts belong to the engine repository, FrogEngine-Csharp. Froglet's tooling reads them, so this folder keeps a
snapshot of them:

| File here | Source in FrogEngine-Csharp | Read by |
|---|---|---|
| `core.fleti` | `Core/Scripting/FrogletBindings/Interfaces/core.fleti` | the language server (shipped as `interfaces/core.fleti`), `NativeContractTests`, the editor metadata (`Editors/Language`) |
| `studio.fleti` | `Studio/FrogStudio.Kernel/Scripting/Interfaces/studio.fleti` | the language server (shipped as `interfaces/studio.fleti`), `NativeContractTests` |
| `CoreFletModule.cs.txt` | `Core/Scripting/FrogletBindings/CoreFletModule.cs` | `Editors/Language/test-metadata.mjs` (the registered `core` names) |
| `CoreFletEventNames.cs.txt` | `Core/Scripting/FrogletBindings/CoreFletEventNames.cs` | `Editors/Language/test-metadata.mjs` (the runtime event names) |

The `.cs.txt` files are data, never compiled here.

Refresh the snapshot from an engine checkout, or check that it is current:

```bash
scripts/sync-engine-contracts.sh /path/to/FrogEngine-Csharp
scripts/sync-engine-contracts.sh /path/to/FrogEngine-Csharp --check
```

The engine's CI runs the `--check` form against the Froglet version it consumes, so a change to the engine's script
API that the tooling does not know about yet is seen on the engine's side.
