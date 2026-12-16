# Keep a list inside an object and hand out a copy

A list field is one shared list: returning it lets the caller change the object's state. Return `this.songs.clone()` to hand out a copy.

Output:
```text
[Intro] [Intro, Bonus]
```

Not: `return this.songs.copy()` — refused with `FLET1213: Undefined native method 'copy'.`; not `return this.songs` — prints `[Intro, Bonus] [Intro, Bonus]` instead of `[Intro] [Intro, Bonus]`

Keywords: list field, defensive copy, clone, encapsulation, getter, collection member, ArrayList
