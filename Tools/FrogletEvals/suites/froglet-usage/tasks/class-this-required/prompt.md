# Read and change a field inside a method

Inside a class every field is reached through `this.`; a bare name is a local, a parameter or a global, never a member. If a global of the same name exists, the bare name silently changes the global instead.

Output:
```text
true 3
```

Not: `switches += 1` — refused with `FLET1202: Undefined name 'switches'.`; not `switches += 1` while the file has a global `var switches` — prints `true 0` instead of `true 3`

Keywords: this, self, field access, member, implicit this, method, mutate field
