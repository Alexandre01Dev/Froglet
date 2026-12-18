# Window

Module: `std.dom`.
Sources: Tools/Ccmel/host-surface.txt (type and member lines of Window).

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `property innerWidth: Int`: Read-only.
- `property innerHeight: Int`: Read-only.
- `fun addEventListener(type: String, listener: Any): Void`
- `fun removeEventListener(type: String, listener: Any): Void`

## Example

Example `class-init-defaults` (Tools/FrogletEvals/suites/froglet-usage/tasks/class-init-defaults): Give constructor parameters default values and pass them by name. Its output is checked by `verify`.

```froglet
class Window {
    var width: Int
    var height: Int
    var title: String

    init(width: Int = 800, height: Int = 600, title: String = "app") {
        this.width = width
        this.height = height
        this.title = title
    }
}
```

driver.flet, appended after the solution by the grader:

```froglet
var a = Window()
var b = Window(1024)
var c = Window(title: "editor", height: 400)
print(a.width, a.height, a.title)
print(b.width, b.height, b.title)
print(c.width, c.height, c.title)
```

Output of the driver:

```text
800 600 app
1024 600 app
800 400 editor
```
