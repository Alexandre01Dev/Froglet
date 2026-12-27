# Files of other languages in a Froglet program

Put a file in C, C++, Rust, Python, Java or C# beside your program, say which language it is in, and call what it holds. No function to declare
and no binding to generate: frog reads the file, checks your calls against it, compiles it with your program and keeps the result until
something changes.

```text
my-game/
  main.flet
  physics.h
  physics.c
```

```froglet
using interop.c;

import physics.{step, mean, Vec2, GRAVITY}

Vec2 at = Vec2(x: 0.0, y: 100.0);
Vec2 speed = Vec2(x: 3.0, y: 0.0);
at = step(at, ref speed, 1.0);
print("${at}, ${mean([1.0, 2.0, 6.0])}, g = ${GRAVITY}");
```

`frog run main.flet` is all. The complete programs are in [`Examples/Interop`](../../Examples/Interop).

C, C++ and Rust are on this page, with what is the same for all. [Python](python.md), [Java](java.md) and [C#](csharp.md) have
theirs. What is on crates.io, PyPI, Maven Central and NuGet is one command away, `frog add rust regex`: see [packages of other
languages](foreign-packages.md). To write in Froglet a library that other languages use, see [libraries](libraries.md). Everything that Froglet talks
with, formats too, is in [one table](languages.md).

## Saying which language

Who opens a Froglet file sees at once that it is not all Froglet. The languages are `c` (C++ behind a header too), `rust`, `python`, `java` and
`csharp`, and one of these says it:

| You write | Where | It holds for |
|---|---|---|
| `using interop.c;` | above the imports of a file | that file, and no other |
| `using interop.c` | in `project.pad` | every file of the project |
| `import physics.{step} using interop.c;` | on the line, `include "physics.h" using interop.c as p;` too | that line |

Without any, `FLET1399` gives the line to write, and `frog check` and `frog fix` write it for you; so does the editor, which
also offers the languages after `using`. On one line, it is for that import alone: another file of the same language says it again. A name that has its language before it needs
no more: `import python "math"`. A project that wants it on every line has the Flint rule `explicit-interop`
([Packages/flint](../../Packages/flint/README.md)).

## Naming the file

| You write | You get |
|---|---|
| `import physics.{step, Vec2}` | the names you list |
| `include physics;` | every name, as it is: `step(...)` |
| `include physics as p;` | every name, behind yours: `p.step(...)` |
| `include "csrc/physics.h" as p;` | the same, for a file you name by its path |
| `import physics.{step} using interop.c;` | that one, when a `physics.rs` is there too and the file announces both languages; `import c "physics.h" as p` says it too |
| `import c "sqlite3.h" as sqlite` | what is not a file of yours, by the name its language gives it: a library of the machine by its header, `import rust "regex" as regex`, `import python "math"`, `import java "java.util.UUID"`, `import csharp "System.Text.StringBuilder"` |

`import physics.{step}` looks for `physics.flet`, then `physics.dew`, then a file of another language with that name; `import physics` alone is
not a statement. A folder is part of the name, `import csrc.physics.{step}`. A `-` in the name of a file or of a folder is written `_`:
`import my_words.{count}` finds `my-words.rs`.

**The type of an object is imported too**, by the file that uses what the object has. A function gives it without that, and it can be passed on:

```froglet
using interop.rust;

import zoo.{make, Frog}

print(make().greet());      // without Frog in the import, greet is not known here
```

The error says which name to add, and `frog check` adds it.

## What crosses

| Froglet | C | Rust |
|---|---|---|
| `Int`, `Float`, `Bool` | numbers, enums, `bool` | numbers, `bool` |
| `String` | `char *`, `char[n]` | `String`, `&str`, `char`, `Path`, `impl Into<String>` |
| `T?` | a pointer that may be NULL | `Option<T>` |
| `List`, `Set`, `Map` | a pointer and its length, `T[n]` | `Vec`, slices, iterators, `HashSet`, `HashMap` and their like |
| a record | a struct | a struct whose fields are `pub`, without methods nor `Drop` |
| an enum | constants | an enum, with what its variants hold |
| a class | a struct that is only known by its pointer | a struct with methods |
| a function | a function pointer, with its `void *` | `impl Fn`, `&dyn Fn`, `Box<dyn Fn>` |
| `Result`, an `Error` | | `Result`, a panic |

Names are those of the file, so its documentation still applies; a C type that starts with a small letter gets a capital
(`sqlite3_stmt` is `Sqlite3Stmt`). The comment above a function is its documentation in the editor. In a terminal, `frog doc physics.h`
prints everything a file offers, as Froglet sees it, and what it cannot offer with the reason.

A number that does not fit the other side's type is an error, never a wrong number:
`FLET2005 Parameter 'count' expects 'Int32', but received 'Int'.`

What cannot cross is left out, and the line that uses it says why:

```text
error FLET1391: `log_all` (physics.h:48) cannot be used from Froglet: it takes `...`: write a C function with the parameters you
need, and call that.
```

## C

- **Which files are compiled.** For `physics.h`: `physics.c` beside it, in `src/` or in the folder above, and the files beside that
  one that define what the header declares and it does not, as `trees.c` for zlib's `deflate.h`; without a `physics.c`, the files of the header's folder that
  define what it declares. Then the same for each header of the project that they include. A file of tests or of examples is taken last, and when two files define the
  same function, `audio_null.c` and `audio_dummy.c`, neither is: keep one of them there, or include it in `audio.c`. A source finds the project's
  headers with `#include "physics.h"`, whichever of these folders each is in. A function that nothing defines stops the build with its name and the places where
  frog looked (`FLET1391`).
- **A pointer and a length** make one list: `mean(const double *values, int count)` is `mean(values: List<Float>): Float`. The number that
  counts is the one after the pointer, or before it (`int n, double *x`), and is known by its name (`count`, `n`, `len`, `size`, `num_points`...), or
  by the brackets of the header, `double x[n]`. A list whose elements C may change (`int *values`, `Vec2 *points`) holds what C left in it
  after the call: `int load(Vec2 *points, int capacity)` fills the list you give, which says how many it may write.
- **Several lists.** Pointers side by side share the count that follows them: `dot(const double *a, const double *b, int n)` takes two lists of
  the same length, else the call is refused (`FLET2005`). A list that C fills beside one it reads may be longer, not shorter. With as many
  counts as pointers, each has its own: `src, dst, srcSize, dstCapacity`; and `source, dest, inputSize` says nothing of `dest`.
- **A text and a number.** After a `const char *`, a number is its length only when its name says so (`len`, `length`, `text_length`):
  `say(const char *text, int count)` keeps its two parameters.
- **Several texts or objects**: `const char *const *words, int count` is `List<String>`, and `Node **nodes, int count` is `List<Node>`, which C
  reads. A `Node **node` alone is where C puts an object: give it an instance, `Node()`.
- **One struct and a number.** One struct with the name of its type, then a bare `n` or `size`, is no list: `after(const Frog *frog, int n)` is
  `after(frog: Frog, n: Int32)`. When frog takes for a length a number that is not one, call the function from one of yours, in a header of yours, that
  gives the number another name.
- **`Vec2 *speed`**, alone, is one value that C writes: pass it with `ref`. `const Vec2 *` is only read.
- **What nothing says.** A function that writes several values without saying how many (`uint8_t *pixels, int width, int height`, `double *values`)
  is left out (`FLET1391`): it could write past what you give it. Say it in the header, `double values[count]`, or write a small C function whose count
  comes right after the pointer. frog goes by names, and C can do more than they say: when it writes past what you gave, by 256 bytes
  at most, the program stops with a message that names the function and the parameter (`FLET3105`); farther than that, nothing sees it, as in C.
  Nor does anything watch a `List<UInt8>` that has a count of its own, `int read(uint8_t *to, size_t size)`: C is given the list itself, without a copy.
  For what it only reads, `trace(const double *m, int rows, int columns)`, C is believed: give it as many as it wants.
- **What the body shows.** When the C file is in your project, its body says more than the names. `m[i * n + j]` shows that `n` is the side of a table and not how
  many values it has: `trace(const double *m, int n)` is `trace(m: List<Float>, n: Int32)`. `bins[letter]++` shows that `int *bins` is several values, and
  `while (first != last)` that `last` is where the values of `first` end: these two are left out, with the reason. `points[2 * i]`, `bits[i / 8]` and
  `size / sizeof(int)` show that the number beside the list is not its length: you give both, `path_length(points: List<Float>, count: Int32)`. So do a loop up to
  `size * size`, `values[count]`, a zero put after the last one, `dst[length] = 0`, a copy that starts farther, `memcpy(out + 1, data, length)`, two values written for each one read, and `memset(items, 0, count * sizeof(int))` for a `void *items`. And `*out = 3`,
  the only thing that is done with `out`, that it is one value, `ref`.
- **A block that only C can make.** `free((size_t *)block - 2)` and `text[-1]` reach what comes before the memory that they are given, as the strings of sds have their
  length there. What Froglet gives has nothing there: such a function is left out, with the reason.
- **An object made in your memory.** `Arena *arena_init(void *memory, size_t size)` gives a place in the memory of the list, which is C's for the call only: it is left
  out too. Give Froglet a function that makes the memory itself, `return arena_init(malloc(size), size);`.
- **What you give C** is there until the call returns. When the C files of your project show that C keeps it, in a variable or a field, C is given a
  copy that stays for as long as the program runs, one however often you give the same: values that change at each call take memory each time. Of a
  library without its source, frog knows only what the header says: a pointer with the function that frees it (`void (*)(void *)`, as in
  `sqlite3_bind_text`) is a block of C's own, and that parameter disappears.
  A text, or a list that is only read, that C frees, `void eat(char *text) { ...; free(text); }`, or that it keeps in a field that it frees later, is a block of
  C's own too. A function that frees a struct or a list that it writes in is left out.
  What a struct of the body holds is gone with it, under whatever name other functions fill it (`LZ4_stream_t state;`), and so is what a block holds that the body
  makes and frees on every way out: no copy stays for it. A block that is freed only when something fails stays, and so does what is put where a field leads,
  `list.items[n] = text`, unless the body frees that field.
  A library that keeps anything else reads freed memory later: call it through a small C function of yours that gives it a copy. This is also so of a list
  that your C gives to a function that frog cannot read: one of another library, or one called through a pointer, `hooks->write(values, count)`. A text or a
  struct given there stays, as it costs little. A C file of more than 400,000 characters is not read, and every text
  given to its functions stays; SQLite's are the exception, as they say in their parameters what they keep.
- **A pointer and a length that C gives** make one value too: `const char *first_line(size_t *length)`, a function that takes `const char *part, size_t length`,
  a struct with `const char *name; size_t name_length;`. Bytes without a length (`const uint8_t *`) are a `Pointer?`, never a text.
  The names have to say it, `text` and `length`, `data` and `size`, `name` and `name_length`: `const char *title; int length;` of a song, or `const char *name; size_t size;`
  of a file, are a text that ends at its zero, and a number. Where they leave a doubt, `const char *name, size_t length`, the text ends at the length or at a zero, whichever comes first.
  A `const unsigned char *` without a length is a text, as SQLite means it: say `const uint8_t *` for bytes.
- **A `char *` that C gives** is copied, then freed when it is yours: the header has a function that frees it, `text_free` for `text_join`, or the body gives what it
  has just allocated. It stays C's when the body gives a literal, a part of something, or what it was given by a function that frog cannot read, `getenv("HOME")`,
  unless the name of that one says that it makes something (`strdup`, `text_new`): the worst is then a text that nobody frees.
- **A function pointer** takes a Froglet function, and its `void *user` disappears. It may be called until the call that was given
  it ends, on the same thread. When the C function's name (`on_`, `set_`, `register_`...) or its source says that it keeps the
  function, it can also call it later. In an executable this includes `atexit` on the original thread. In a library the callback
  belongs to the runtime or worker that gave it. See [shutdown and callbacks](c-abi.md#retained-callbacks).
  Without `void *user`, each callback parameter has 64 distinct function addresses for the lifetime of the loaded code.
  Reusing a live function takes no extra slot. A 65th distinct function gives `FLET2005`, even across runtime restarts.
- **What C gives your function** may be NULL, so a struct or an object is `Event?`, unless the header says `_Nonnull`.
- **A function that fails** inside C answers 0 from then on, and its Error comes out when the call ends. When C goes on calling it, 100,000 times more,
  the program stops with that Error (`FLET3108`).
- **An object** (`typedef struct World World;`) is an instance of a class. C does not say who frees what, so frog never frees one
  on its own: do as the library's documentation says.

  ```froglet
  using World world = world_new() ?? throw Error("no world") {
      world_add(world, body);
  }                                   // world_free is called here, whatever happened
  ```

  What lets it go is a function that takes it alone and whose name says so: `world_free`, `world_destroy`; not `world_is_free`. `world_close` is
  one only when there is no `free` and nothing opens the same object again. `world.dispose()` and `world_free(world)` do it too. Afterwards the
  instance holds nothing, and using it is an error (`FLET3107`), as is freeing it inside a call that uses it (`FLET3109`). When the header says who
  frees it, frog does it after the last use. Clang knows this attribute since its version 21, and Apple's 17 refuses it, so show it to frog only:

  ```c
  #ifdef __FROGLET__
  __attribute__((malloc(world_free, 1)))
  #endif
  World *world_new(void);
  ```
- **A `char *` that a function gives** is copied. It is freed too when that is sure: the header says it is yours (`__attribute__((malloc))`), the
  source shows a block from `malloc` or `strdup` that is returned and put nowhere else, or the header has a function for it: `greet_free(char *)`
  frees what `greet_hello` gives, and your program has nothing to call, unless the source shows that the text stays C's: a literal, a variable, `names[k]`. A library
  without its source has to say `const char *` for those. Otherwise it is not: a function that gives you memory without
  saying it leaks, as it does from C.
- **NULL.** A pointer that a function gives may be NULL, so its type is `World?` or `String?`, unless the header says `_Nonnull`: one that gives
  NULL all the same is an error (`FLET3111`). A text that a function
  takes may be `null`. An object that it takes may not, since most functions of C would stop the program: when yours takes NULL, its header says
  so, `int work(Pool *_Nullable pool, int hours);`, and `work(null, 21)` is right. For a header that is not yours, write a function in one of
  yours, `static inline int work_alone(int hours) { return work(NULL, hours); }`, and import that.
- **A struct that holds texts** is a record of texts. Two pointers in one text, `struct Lexer { const char *start, *current; }`, become two texts, each a copy, and C can no
  longer take one from the other: keep such a struct behind a pointer, `Lexer *lexer_new(const char *text)`, and it is an object.
- **A struct is of the header it is imported from.** `Vec` of `vec.h` and `Vec` of `world.h`, which includes `vec.h`, are two types for Froglet: import all
  that uses it from one header, `import world.{Vec, len, wind}`, which offers what it includes.
- **Constants** are the macros and the enums that are a number or a text, with the value C computes: after `#define HEADER 16 + 4`, `HEADER * 2`
  is 24. frog reads a header without a C compiler. When the program is built, the compiler is asked about each constant, struct and type that frog
  read: where they differ, because of an `#if` for one, the build stops and names it.
- **A library that is installed** is found by its header, in `/usr/include`, `/usr/local/include` and Homebrew's folders, and so is the
  library beside it. When its name is not the header's, one line of `project.pad` says it: `native pcre2-8`. The headers of
  the C library are read the same way, `import c "math.h" as math`, then `math.round(3.4)`; a function that takes any number of arguments, such as
  `printf`, is left out. Where no C compiler has brought these headers, declare the function you need: `extern "c" fun puts(text: String): Int32;`.
- **A header that wants a macro first** (`FLET1393`): write one of yours that defines it and includes the other, and import yours.

  ```c
  /* regex.h */
  #define PCRE2_CODE_UNIT_WIDTH 8
  #include <pcre2.h>
  ```
- **A library in one header** (`stb_image.h` and its like): put it beside the program with the `.c` file of two lines that its author asks for.
- **Left out**: functions with `...`, unions, macros with parameters.

### C++

Give the C++ file a header in C, and drop both: `bag.h` and `bag.cpp`. An exception that leaves one of its functions is a Froglet
`Error`, whose code is the exception's type: `length_error: a word longer than 12 bytes`.

### A library compiled elsewhere

Go, Zig, Nim, Swift and many other languages make C libraries. Put the library and its header beside the program: when no source of the
header is there, frog takes the file of its name, `libgreet.a`, `libgreet.dylib`, `libgreet.so` or `greet.dll`, beside it or in `lib/`.
In Go, which writes the header itself:

```bash
go build -buildmode=c-shared -o libgreet.dylib greet.go
```

```froglet
using interop.c;

import libgreet.{Greet, Fib}

print(Greet("ada") ?? "");
```

In Swift, from 6.3, where `@c` before a function gives it the name and the types of C (`Examples/Interop/swift/`):

```bash
swiftc -parse-as-library -emit-library -emit-clang-header-path libgreet.h greet.swift -o libgreet.dylib
```

Zig and Nim give the functions, and a few lines of C the header, `libgreet.h` (`Examples/Interop/zig/`, `Examples/Interop/nim/`):

```bash
zig build-lib -dynamic -O ReleaseSafe --name greet greet.zig        # export fn fib(n: i64) i64
nim c --app:lib -d:release greet.nim                                # proc fib(n: int64): int64 {.exportc, dynlib, cdecl.}
```

JavaScript, Ruby, PHP, Lua and Dart make no library in C: run the file as a program, with `process.output` of
[std.process](../../Bundled/std.process/README.md).

A static library (`.a`) is linked into your program. A shared one is found where it is while you work; `frog build` copies it beside the
program, and the two travel together. Its functions are looked up when they are first called: one that is missing is `FLET3102`, with the
places where frog looked.

## Rust

- `words.rs` alone is a module of a crate that frog makes: the standard library is there, and the crates that the project has
  (`frog add rust regex`, then `use regex::Regex;`).
- **An object is made with the name of its type**: `Frog::new("bob")` is `Frog("bob")`, and `Frog::with_name("bob")` is
  `Frog.with_name("bob")`. A `new` that gives a `Result` keeps its name, `Port.new("8080")`, and the Result is matched.
- A Cargo package is a folder beside the program: `import shapes.{area}` finds `shapes/Cargo.toml` and offers what its library offers to other crates, its
  `pub use` included. `import shapes.solid.{volume}` takes from its module `solid`, when it is a file of its own, and `import rust "shapes::solid" as solid` from
  any. cargo compiles it, with the crates that its `Cargo.toml` asks for: `frog install` pins them in `frog.lock` and downloads them.
- `Result<T, E>` is `Result<T, E>`: `match` it. An error type that has parts is an enum with the same parts; another one is an `Error`
  whose code is the type's name and whose message is what it displays.
- A panic is an `Error` whose code is `Panic`. A failure with a file has its kind as its code: `NotFound`, `PermissionDenied`.
- An object prints as its `Display` says, else its `Debug`: `print("${shelf}")`.
- An object is let go when Froglet's last use of it is gone; `dispose()` does it sooner. One that is given to a function that keeps it is
  gone for Froglet too (`FLET3107`). Rust's rule of borrowing holds while the program runs: an object that a call is changing cannot be used
  inside that call (`FLET3109`).
- A function that you give is given back when Rust says so: at the end of the call for an `impl Fn` or a `&dyn Fn`, when Rust drops it for a
  `Box<dyn Fn>` or one that has to be `'static`. An object that holds a function which itself uses that object is never let go: call `dispose()`.
- When a function of yours fails, the Rust that called it is left at once, its cleanups run (the `drop` of a guard, with the functions of yours that
  it calls), and the Error comes out of the call. One that fails because an object goes with its last use has nothing to catch it: its Error is
  printed, and the program goes on.
- An item under a `#[cfg]` is there when it is for this machine. When only rustc can tell, `target_feature = "avx2"`, it is there if the file has both
  sides, written alike, and a constant is then read by a function, `LANES()`; else it is left out, with the condition.
- An object of Rust crosses alone, `&Book` or `Book`, and in a list that a function gives, `Vec<Book>`. It does not cross in a list that a function takes
  (`&[Book]`, `Vec<Book>`), in an `Option` that it takes, in what a closure takes, nor as `Option<&Book>`: a function that adds to a shelf, one
  book a call, does the same.
- A type of another file is that file's: a function of `area.rs` that takes `&crate::shapes::Shape` is left out. Put them in one file, or in a Cargo package.
- Left out besides: tuples (give a struct), `Duration` (give a number), an `Option` of an `Option`, since one null cannot say both `None` and
  `Some(None)`, a plain `fn` as a parameter (take an `impl Fn`), generic, `async` and `unsafe` functions, and what a macro writes. `frog doc shelf.rs`
  lists what a file has that is left out, with the reason.

## What a project allows

A file of your project needs no permission: you put it there. `forbid ffi` in `project.pad` refuses all of them, and a project with a
`capabilities` line has to list `ffi`. An installed package that brings one must declare `capabilities ffi`, which you grant when you add
it. `frog audit` lists every foreign file that the program uses.

Opening a folder in an editor and `frog check` read these files and start nothing. A check writes nothing in the project but the certain
repairs of `.flet` files that it prints (`--no-fix` turns them off); a `frog.lock` that is missing or out of date is left as it is.
`frog build`, `run` and `test` run the C compiler and `rustc`.

## Limits

- A page for the web runs none of this (`FLET1395`), and a bytecode file cannot carry it (`CCMEL04`).
- An object of the other side stays in the thread that made it: a worker cannot be given one. Functions may be called from several
  workers at once, when the C or Rust behind them allows it.
- A Froglet function may be called by the other side only from the thread that gave it. From another one, the program stops with a
  message (`FLET3108`).

## What it costs

A call with numbers takes about as long as a call of C; a text or a record is copied each way, which takes a few hundred nanoseconds. A call that
is made a million times a second should be given a list once rather than an element a million times.
