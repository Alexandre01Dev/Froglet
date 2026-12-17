# Error

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Error); Editors/Language/froglet-language.json (types: Error, its documentation).

Extensible Froglet error base type exposed to catch blocks and runtime.error handlers. User classes may extend Error.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `property code: String`: Stable Froglet error code, such as FLET4000 for a thrown String. Read-only. Examples: `null-require`, `error-runtime-errors`.
- `property filePath: String`: Source file path associated with the error. Read-only.
- `property message: String`: Human-readable Froglet error message. Read-only. Examples: `null-require`, `error-runtime-errors`.

## Example

Example `null-require` (Tools/FrogletEvals/suites/froglet-usage/tasks/null-require): Turn a nullable value into a non-null one, or fail. Its output is checked by `verify`.

```froglet
fun requireName(name: String?): String {
    return name ?? throw Error("MISSING", "name is required")
}
print(requireName("Ada"))
try {
    print(requireName(null))
} catch (e) {
    print(e.code, e.message)
}
```

Output:

```text
Ada
MISSING name is required
```

Other examples that name it: `error-runtime-errors`, `error-custom-class`, `std-actors-exited`, `std-workers-spawn-join`, `error-rethrow`, `async-unobserved-error`, `error-uncaught`, `std-sync-channel-close` and 21 more.
