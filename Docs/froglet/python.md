# Froglet and Python

Two directions:

- **Froglet from Python** (`frog build --python`): a Froglet library becomes a typed Python package, installed with
  pip from a wheel, run by FletVm embedded in the Python process, reloaded while it runs.
- **Python from Froglet** (`import python "numpy"`): a Froglet program calls Python modules through CPython embedded
  in it, only in files that say so and only when the project turns it on.

`Examples/FrogletPython` runs both, with the commands in its README.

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
`Tools/FrogPython/scripts/test-import.sh` runs `Examples/FrogletPython` on the VM and natively against its
`expected.txt`; the compiler's side is `Tests/Froglet.Tests/PythonImportTests.cs`.

## Python from Froglet

```text
project.pad          project app { ... interop python }      the project embeds CPython (off without the line)
main.flet            interop python                           this file may use Python (its first line)
                     import python "math"                     typed by python/math.fleti when it exists
                     import python "statistics" as stats
                     include froglet.python                   PyObject, pyInt, pyList, pyEval... (to name them)
```

```froglet
interop python

import python "math"
import python "json" as pyjson
include froglet.python

print(math.sqrt(2.0))                       // 1.4142135623730951
try {
    math.sqrt(-1.0)
} catch (error) {
    print("${error.code}: ${error.message}")  // ValueError: expected a nonnegative input, got -1.0
}
PyObject text = pyjson.pyCall("dumps", [pyList([pyInt(1), pyNone()])])
print(text.toStr())                         // [1, null]
```

```bash
frog run main.flet          # from the project's folder: project.pad says 'interop python'
FROGLET_PYTHON=.venv/Scripts/python.exe frog run main.flet   # the packages of that environment (numpy...)
```

### Where Python is allowed

- **project.pad**: `interop python` embeds CPython in the project's programs. Without it, an `import python` is
  `FLET1872`, so a project that never asked for Python never loads it.
- **the file**: `interop python` heads every file that imports from Python or includes `froglet.python`
  (`FLET1871` otherwise; `FLET1873` when the line is not at the top). Code shared between targets keeps Python out of
  its common files: an `expect` declaration in common code, its `actual` in a file headed `interop python`.
- `import python "m"` names a Python module by its dotted name (`FLET1874` for anything else) and binds it under its
  last segment, or the name after `as`. `FLET1870` is a language Froglet does not import from.

### Types: `python/<module>.fleti`

A module is typed by the project's `python/<module>.fleti`, in the format of Froglet's other interface files:

```froglet
module math;

/// The square root of x; ValueError for a negative x.
native fun sqrt(x: Float): Float;

/// The square root of x, or the ValueError as an Err.
/// @python sqrt
native fun checkedSqrt(x: Float): Result<Float, Error>;

/// pi, read as an attribute: math.pi().
native let pi: Float;
```

| Froglet | Python | |
|---|---|---|
| `Int`, `Float`, `Bool`, `String` | `int`, `float`, `bool`, `str` | a result of another type is a `TypeError`; an `int` past 64 bits an `OverflowError` |
| `T?` | `None` is `null` | |
| `List<Int>` ... `List<String>` | a `list`; any iterable as a result | |
| `PyObject` | any object | `PyObject?`: `None` is `null` |
| `Void` | the result is dropped | |
| `Result<T, Error>` | an exception is the `Err` | otherwise it is thrown |

`frog python stubs <module>` writes `python/<module>.fleti` for you: from the module's `.pyi` stub when it ships one,
else from the signatures Python reads (`PyObject` where it finds no type; arguments with a default are left out, Python
fills them). Edit it after: `Float` reads better than `PyObject`.

```powershell
frog python stubs statistics        # python/statistics.fleti; --force writes over it, -o elsewhere
```

`/// @python name` calls a Python function under another Froglet name. A line the reader does not understand is
`FLET1875`, on that line. Without a `.fleti` the module has its dynamic API only, which a typed one has too:
`pyModule()` (the module object), `pyAttr(name)` and `pyCall(name, arguments)`.

### Values, errors, the GIL

- `froglet.python` is the bridge, Froglet source over CPython's stable C ABI (`python3.dll`, `libpython3.x.so`):
  `PyObject` (`attr`, `call`, `callMethod`, `item`, `at`, `items`, `str`, `repr`, `toInt`, `toFloat`, `toBool`,
  `toStr`, the `...OrNull` and `...List` variants, `isNone`, `truthy`), and `pyImport`, `pyBuiltin`, `pyEval`,
  `pyExec`, `pyInt`, `pyFloat`, `pyBool`, `pyStr`, `pyList`, `pyDict`, `pyNone`.
- A `PyObject` holds one reference: `dispose()` (or `using`) gives it back; the generated functions dispose of
  every value they convert.
- A Python exception is a thrown `Error`: its code is the exception's class (`ValueError`, `json.decoder.JSONDecodeError`
  outside the builtins), its message `str(exception)`.
- Every operation takes the GIL (`PyGILState_Ensure`) and gives it back, so any Froglet thread may call Python;
  Python code runs one thread at a time, as in Python. The interpreter starts on first use, or is the one already
  running when the Froglet program is itself called from Python.
- frog finds the interpreter (`FROGLET_PYTHON`, else `py -3` on Windows, `python3` elsewhere), loads its library
  and gives its `sys.path` to the embedded interpreter (`FROGLET_PYTHON_PATH`), so a virtual environment's packages
  import. The bridge's `extern "python3"` needs no `native` line: `interop python` authorizes it, for the bridge only.
