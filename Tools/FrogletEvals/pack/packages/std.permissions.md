# std.permissions

Source: Bundled/std.permissions/project.pad. Ask the system at run time for a device capability the manifest requests. Modules: `std.permissions`.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Permissions/StandardPermissionsModule.cs (Froglet.StandardLibrary.Permissions.StandardPermissionsModule: the Froglet text it generates, exported declarations):

- `fun status(name: String): String`: What the system says of a device capability the manifest requests: "granted", "limited" (a part only: some photos, an approximate position), "denied", "prompt" (the system has not asked yet) or "unavailable" (the device or the system has none). Natively on a desktop, where no permission is asked, "granted".
- `fun request(name: String, done: fun(String): Void): Void`: Asks the system for a device capability when it must, then calls done once with the new status.

No verified example includes this package.
