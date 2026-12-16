# Require a property in an interface

An interface holds only methods, so a property becomes a method such as `fun label(): String`; the class computes it from its fields, so it follows later changes.

Output:
```text
#done
```

Not: `label: String` inside the interface — refused with `FLET1106: An interface body can contain only methods.`; not a label copied into a field in `init` — prints `#urgent` instead of `#done`

Keywords: interface property, getter, abstract property, field in interface, val in interface, computed property
