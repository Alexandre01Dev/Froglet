# Give a record an optional field

A nullable field is typed `String?`, but it is still required when building the record: pass `null` explicitly. Record fields cannot have default values.

Output:
```text
no email mo@example.com
```

Not: `User(name: "Kat")` — refused with `FLET1276: Record 'User' is missing required field 'email'.`; not `email: String? = null` — refused with `FLET1101: Expected a comma or line break between record fields.`; not `return "${u.email}"` — prints `null mo@example.com` instead of `no email mo@example.com`

Keywords: optional field, nullable field, default value, Option, null, record field, missing value
