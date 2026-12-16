# Define your own error type

A custom error extends `Error`, and its `init` sets `this.code` and `this.message` itself: there is no `super(code, message)`. Extra fields are ordinary fields.

Output:
```text
SAVE cannot save slot-1.json: disk full
retry with slot-1.json
```

Not: `super("SAVE", "cannot save ...")` — refused with `FLET1446: 'super(...)' needs a base class: class 'SaveError' does not extend a user class.`; not an `init` that never sets `this.code` — prints `SaveError cannot save slot-1.json: disk full` instead of `SAVE cannot save slot-1.json: disk full`

Keywords: custom exception, extends Error, subclass Exception, error class, raise custom, error type
