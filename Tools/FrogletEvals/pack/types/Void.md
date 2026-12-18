# Void

Sources: Editors/Language/froglet-language.json (types: Void, its documentation).

Function returns null and has no useful result.

No source lists its members.

## Example

Example `fn-capture-this` (Tools/FrogletEvals/suites/froglet-usage/tasks/fn-capture-this): Change an object's field from a lambda made in a method. Its output is checked by `verify`.

```froglet
class Tally {
    var count: Int = 0

    fun adder(step: Int): fun(): Void {
        return fun() { this.count += step }
    }
}
```

driver.flet, appended after the solution by the grader:

```froglet
var t = Tally()
var byOne = t.adder(1)
var byTen = t.adder(10)
byOne()
byTen()
byOne()
print(t.count)
```

Output of the driver:

```text
12
```

Other examples that name it: `fn-method-callback`, `async-future-from`, `async-cancel-timer`, `std-store-change`.
