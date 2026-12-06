# std.permissions

`std.permissions` asks the system, at run time, about a device capability the application's manifest requests: the
camera, the microphone, the position, the photo library and so on. It tells whether the user has granted it, and
asks the user when the system must.

## Use it

```flet
include std.permissions as permissions;
```

## Example

With `capability location "Shows the weather where you are."` in the application's `project.pad`:

```flet
include std.permissions as permissions;

export fun locationStatus(): String {
    return permissions.status("location");     // "granted" on a desktop; "prompt" on a phone not yet asked
}
```

## Functions

| Function | Does |
|---|---|
| `status(name: String): String` | what the system says of the capability now |
| `request(name: String, done: fun(String): Void): Void` | asks the system when it must, then calls `done` once with the new status |

A status is one of:

| Status | Means |
|---|---|
| `"granted"` | the application may use it |
| `"limited"` | a part only: some photos, an approximate position |
| `"denied"` | the user or the system refused it |
| `"prompt"` | the system has not asked the user yet |
| `"unavailable"` | the device or the system has none |

`request` takes a function rather than returning a Future, because native C has no `async`.

The name is a string literal naming a device capability the manifest requests, so what a program may ask is written
in its manifest: any other argument is the compile error FLET4205.

## Capabilities

The package itself declares none. What it asks about is declared by the application, one `capability` line per
device capability, with the reason the system shows the user:

```text
capability camera "Photograph the documents you scan."
capability location "Show the shops near you." approximate
```

Device capabilities include `camera`, `microphone`, `location`, `location-background`, `photos`, `photos-add`,
`notifications`, `push`, `bluetooth`, `contacts`, `background-audio`, `background-tasks` and `local-network`
(FROGLET_SPEC.md §15.4.8 lists them with their options). On `ios` and `macos`, most of them need a reason
(FLET4204): Apple terminates an app that asks without one.

## Where it runs

Everywhere a Froglet program runs, with the answer described here: where a capability needs no permission (the
virtual machine, a Windows executable, a Linux package outside Flatpak), `status` is `"granted"` and `request` calls
`done` at once with it.

The system's own prompt on the mobile hosts and the web build is not implemented yet; until then they answer as a
desktop does. Docs/froglet/platforms.md and Examples/FrogletPlatforms in the Froglet repository show it in a project
that targets desktop and mobile systems.
