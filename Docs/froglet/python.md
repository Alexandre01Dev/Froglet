# Froglet and Python

Two directions:

- **Froglet from Python** (`frog build --python`): a Froglet library becomes a typed Python package, installed with
  pip from a wheel, run by FletVm embedded in the Python process, reloaded while it runs.
- **Python from Froglet** (`import python "numpy"`): a Froglet program calls Python modules through CPython embedded
  in it, only in files that say so and only when the project turns it on (being built; SPEC.md, 2026-12-13).

## Froglet from Python

```bash
frog build --python scoring.flet -o build/python
#   build/python/scoring/__init__.py, __init__.pyi, py.typed, scoring.fletbc
#   build/python/dist/scoring-0.1.0-py3-none-any.whl
pip install froglet_runtime-0.1.0-py3-none-win_amd64.whl build/python/dist/scoring-0.1.0-py3-none-any.whl
```

```python
import scoring
from scoring import Counter
from froglet import FrogletError

scoring.score(7, 2)              # 64
ada = Counter("Ada")
ada.add(10)
ada.total = 100                  # a var field is a property
Counter.withPoints("Linus", 42)  # a static method or a named constructor is a static method
```

Options: `--python-package <name>` (default: the module's file name in snake_case), `--wheel-version <x.y.z>`
(default: the project's version, else `0.1.0`), `-o <dir>` (default `build/python` beside the project or the file).

The library's wheel is pure Python (`py3-none-any`): the bytecode and the generated module. It requires
`froglet-runtime`, the one platform wheel that holds the `froglet` runtime and FletVm compiled natively for that
machine (`froglet/native/`); `Tools/FrogPython/scripts/build_runtime_wheel.py` builds it from the output of
`Tools/FrogJava/scripts/build-native.sh` (the same native library the Java runtime ships). Python 3.9+, CPython or
any Python with ctypes.

### The generated API

The same exports, read by the same code, as Java's (Docs/froglet/java.md): `export fun` becomes a module function,
an exported class a class, an `init` its `__init__`, a named constructor or a `static fun` a `@staticmethod`, a field
a property (no setter for `let`, `readonly` or `const`), a static field `getX()`/`setX(v)` static methods. Names are
the Froglet names; a Python keyword gets a trailing `_` (`lambda_`). `module()` answers the engine handle, so an
export named `module` is left out.

| Froglet | Python parameter | Python result |
|---|---|---|
| `Int`, `Int64`, `Int32` | `int` (OverflowError outside the range, `bool` refused) | `int` |
| `Float`, `Float64`, `Float32` | `float` or `int` | `float` |
| `Bool` | `bool` | `bool` |
| `String` | `str` | `str` |
| `T?` | `T \| None` | `T \| None` |
| `List<T>` | any sequence of `T`, copied in | a new `list[T]` |
| an exported class | its generated class | its generated class |
| `Result<T, E>` (result only) | — | `T`; `Err(e)` raises `FrogletError` with `e`'s code |
| no return type | — | `None` |

A wrong type raises `TypeError` before the call. Anything else (maps, records, enums, closures, generics, async,
`ref`) is left out with a warning (FLETPY1001). Python has no overloads: the first of two exports with the same
Python name is kept, the other left out (FLETPY1002).

`__init__.pyi` holds the same signatures as stubs, with the documentation, and `py.typed` marks the package as
typed (PEP 561), so mypy, pyright and the editors see the types.

### Errors

A Froglet failure raises `froglet.FrogletError`, whose `code` is the Froglet code (`FLET2003`, the program's own)
and whose text is `code: message`. Engine refusals: FLETPY1003 (no native FletVm for this machine), FLETPY2002 (the
reloaded code no longer has the function), FLETPY2004/2005 (an object or a value the module cannot make), and
Embed.flet's own FLETJ2001 for an object made by code that was reloaded since.

### Threads and the GIL

FletVm's runtime is one per process: every call takes one process-wide lock (`froglet.embed.LOCK`). ctypes releases
the GIL during each native call, so other Python threads keep running while Froglet code runs; Froglet calls from
two threads are serialised. Objects are released when Python collects them, at the next call.

### Hot reload (development)

```python
scoring.module().watch("build/python/scoring/scoring.fletbc")   # reload when it changes
scoring.module().reload("build/python/scoring/scoring.fletbc")  # reload now
```

or, without touching the code, `FROGLET_RELOAD=build/python/scoring` (the folder, or the `.fletbc` itself). With
`PYTHONPATH=build/python` the program imports the package frog writes; edit the `.flet`, run `frog build --python`
again, and the running program picks up the new bytecode. The rules are Java's: the globals that kept their name and
kind keep their value, old objects are refused, a function the new code lost raises FLETPY2002, and a reload that
fails keeps the old code (`reload` raises; `watch` writes it to stderr).

### Test

`Tools/FrogPython/scripts/test.sh` builds the native library, both wheels and the sample (the Java sample's library),
installs them in a fresh virtual environment with `uv` (offline) and compares `sample/main.py`'s output with
`sample/expected.txt`. The generator's own tests are `Tests/Froglet.Tests/PythonExportTests.cs`.
