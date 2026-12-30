# Froglet and Python

For a native library built with the CLI written in Froglet, see [Build a Python wheel](application-exports.md#build-a-python-wheel). The Python import name can differ from the shared library name.

Two directions:

- **Python from Froglet**: a `.py` file beside a program is a module, once the program says `using interop.python;`
  ([why](interop.md#saying-which-language)), and so is any module of the Python installed on the machine. The first part of this page.
- **Froglet from Python** (`frog build --lib --for python`): a Froglet file becomes a typed Python package, which pip
  installs. The second part.

## Python from Froglet

### A file of your project

`tools.py`, beside `main.flet`:

```python
def greet(name: str, times: int = 1) -> str:
    """Says hello, several times when asked."""
    return ", ".join(["hello " + name] * times)


def mean(values: list[float]) -> float:
    return sum(values) / len(values)
```

`main.flet`:

```froglet
using interop.python;

import tools.{greet, mean}

print(greet("Ada"));              // hello Ada
print(greet("Ada", times: 3));    // hello Ada, hello Ada, hello Ada
print(mean([1.0, 2.0, 6.0]));     // 3
```

`frog run main.flet` runs it. frog reads the annotations, the defaults and the docstrings of the file; it never runs the
file to know what is in it. `frog check` refuses `greet(3)` before anything runs. The example is in `Examples/Interop/python`.

A folder with an `__init__.py` is a package, as in Python: `import app.models.{User}` reads `app/models.py`, and
`import app.{x}` its `__init__.py`. A file may import the project's other files, with the types they declare: when `app` says
`from .models import User`, the `User` of `app` and that of `app.models` are one type.

`include "scripts/words.py" as words;` names a file by its path. The file finds beside it what it imports, as when
`python scripts/words.py` runs it.

### A module of Python, or a package you installed

```froglet
import python "statistics" as stats
import python "json" as pyjson

print(stats.mean([1, 2, 6]));                                             // 3
print(pyjson.dumps({"name": "Ada", "list": [1, true]}, sort_keys: true)); // {"list": [1, true], "name": "Ada"}
```

frog looks for the module where Python would, packages installed from the folder where they are written included (`pip install -e`),
and for a Python in this order:

1. what `FROG_PYTHON` names: a `python`, a virtual environment's folder or an installation's. When it is set, no other is taken;
2. the project's virtual environment: `.venv` or `venv`, beside the program, or above it up to the folder of `project.pad`;
3. the environment that `VIRTUAL_ENV` names;
4. the newest one installed by Homebrew, python.org, uv or pyenv, or in `/usr` and `/usr/local`.

Python 3.9 or later, with its library (`libpython`). It was run with 3.12, 3.14 and 3.15 on a Mac. On Linux, the library is
sometimes a package of its own (`libpython3.13` on Debian). It does not run on Windows yet.

### What crosses

| Python | Froglet | |
|---|---|---|
| `int`, `float`, `bool`, `str` | `Int`, `Float`, `Bool`, `String` | an `int` of more than 64 bits is an Error, `FLET2003` |
| `bytes` | `List<UInt8>` | where a function takes an `Any`, `pyBytes(list)` of `froglet.python` makes bytes of a list |
| `T \| None`, `Optional[T]` | `T?` | |
| `list[T]`, `Sequence[T]`, `Iterable[T]` | `List<T>` | an iterator or a generator is read to its end: an endless one never returns |
| `set[T]`, `dict[K, V]` | `Set<T>`, `Map<K, V>` | |
| `tuple[A, B]` a function gives | a record named after it: `MinMaxResult` for `min_max` | its fields are `first`, `second`... |
| `tuple[T, ...]`, `tuple` elsewhere | `List<T>` | |
| a dataclass, a `NamedTuple`, a `TypedDict` | a record | a dataclass is a class when it has methods, `__post_init__` or any other `__name__` function, a field with `compare=False` or `init=False`, or `eq=False`: a copy made of its fields would not be it |
| an `Enum` | an enum with the same names | a second name of one value is the same case: `Status.CANCELLED == Status.CANCELED` |
| a `Flag`, an `IntFlag` | an `Int`, and constants: `Perm.READ` | `Perm.READ + Perm.WRITE` for both; one that frog cannot work out is read by a call, `Perm.ALL()` |
| a class | a class that holds the object | see below; one of an installed package that has operators, `[]` or `for` is an `Any` |
| `Callable[[A], R]` | `fun(A): R` | |
| `Literal["r", "w"]` | the type of its values | |
| `int \| float` | `Float` | |
| `Any`, a class frog does not know, no annotation | `Any` | a parameter takes `Any?`, null included |

A name of this table is the one of `typing`, `collections` or Python itself: a `Text` that a file imports from `xml.dom.minidom` is that class.

Values are copied. An object whose class extends a dataclass that is a record is refused where that record is said (`FLET2005`), and never cut: write the two
classes in one file, and both are classes. What a function says it gives is checked when it comes back: one that says `-> int` and returns `"three"`
is an Error, `FLET2005: 'lies' says it gives 'int', and gave 'str'`.

- **Defaults and names** keep their meaning: an argument that is left out is left out of Python's call. Where frog cannot be sure of the default it reads, it shows
  `null`, which stands for it, and the comment says what was read: for one that is not a plain value (`size=len(x)`), for a method, which a class that
  extends this one may give another, for a function known by a `.pyi`, and for `x: float = 1`, which is an `int` to Python. A parameter that takes `None`
  itself, or any value, keeps the value that is written. Parameters that must be given come first, so a keyword-only one is best given by its name.
- `*args` is a List and `**kwargs` a Map: `total([1, 2, 3], named: {"a": 4})`.
- A name in capitals with a plain value (`SIDES = 4`) is a constant. Any other variable of a module is read as it is now: `math.pi`,
  `re.IGNORECASE`, `sys.platform` under the module's alias, or by a call when it is imported by its name: `import tools.{made}`, then `made()`.
- Overloads that take different things in one place, as numpy's `arange(stop)` and `arange(start, stop)`, show `arg1`, `arg2`... for what
  is given by its place, then every name: `np.arange(6)`, `np.arange(1, 6)`, `np.arange(1, 6, step: 2)`.
- A type may come from a `.pyi` beside the file, or in the package: it is read instead of the `.py`.
- A file is in UTF-8, or in Latin-1 or Windows-1252 when its first lines say so (`# -*- coding: latin-1 -*-`). Any other is refused, `FLET1393`.
- A `str` that is no text, a file name of other bytes as `os.listdir` gives it, is an Error, `FLET2005`: `os.fsencode` gives its bytes.

### Classes

```python
class Stack:
    """A pile of numbers."""

    def __init__(self, first: int = 0):
        self.items: list[int] = [first]

    def push(self, item: int) -> int:
        self.items.append(item)
        return len(self.items)

    @property
    def top(self) -> int:
        return self.items[-1]
```

```froglet
Stack stack = Stack(first: 5);
stack.push(7);
print("${stack.top()} ${stack.items()}");    // 7 [5, 7]
```

An attribute, or a property, is read by the function of its name and changed by `set_<name>`: `stack.set_items([1])`. The
attributes are those `__init__` gives to `self`, and those the class's body annotates. A static method, a class method and a
constant of the class are called on the class. The fields of a dataclass, or of a pydantic model, are the parameters that make
one: `User(name: "Ada", age: 36)`. A dataclass without methods is a record, and a record of Froglet has no defaults: give all its
fields. A name that every class of Froglet has already gets a `_`: `equals_`, `toString_`, `dispose_`. As everywhere in Froglet, a
file imports the classes whose methods it uses: `import tools.{make, Stack}`. A class has the members of all its bases, and extends
the first one, so a `Square` goes where a `Shape` is asked for.
`print` shows Python's `str`, and `==` is Python's `==`. What Froglet's classes do not have (`stack + other`, `stack[0]`, a method of a
base that frog does not know, as `dict`) is asked of the same object held by an `Any`: `Any open = stack;`.

A class of an installed module that has operators, `datetime.datetime` or `pathlib.Path`, is a function that makes one, and what it makes is an `Any`. What the
class itself has is read by name with `pyAttr`, held by an `Any`, and so is a module inside a module:

```froglet
import python "datetime" as datetime
import python "os" as os

print((datetime.pyAttr("datetime") as Any).now());    // Python's datetime.datetime.now()
print((os.pyAttr("path") as Any).exists("/tmp"));     // os.path.exists("/tmp")
```

### Without annotations

A parameter without an annotation takes any value, and a result without one is an `Any`: a number, a text, a List, a Map or a
Set when Python gave one, else the object itself. Given back to Python as an `Any`, it is again what it was: a tuple, `bytes`, a `frozenset`. An object
of a class that extends `str`, `int` or `float` is that object when the class is of one of the program's files, and the plain value when it is a package's. In a file that imports Python, a method, an attribute, an index, a call and
a `for` on an `Any` reach the object by name when the program runs, with named arguments too:

```python
import datetime


def day(year, month, day):
    return datetime.date(year, month, day)
```

```froglet
using interop.python;

import loose.{day}

Any date = day(2026, 12, 22);
print("${date.year} ${date.isoformat()} ${date.replace(year: 2027)}");   // 2026 2026-12-22 2027-12-22
```

Operators (`+ - * / %`, the comparisons) and slices are Python's too, as soon as one side is such an object. A comparison gives a
`Bool`: numpy's, which compare element by element, are functions, `np.greater(a, 2)`. Nothing of it is checked before the program
runs: a wrong name is Python's own `AttributeError` then. A `str` that Python gave is a Froglet String,
with a String's methods.

That is how the objects of most packages are used, those of numpy for one. `frog add python numpy` puts it in the project's
environment and pins it ([packages of other languages](foreign-packages.md)):

```froglet
import python "numpy" as np

Any a = np.array([1, 2, 3]);
print("${a.sum()} ${a.shape} ${a * 2} ${a[0:2]}");     // 6 [3] [2 4 6] [1 2]
Any m = np.arange(6).reshape(2, 3);
print("${m[1]} ${np.zeros([2, 2], dtype: "int8")[0]}");  // [3 4 5] [0 0]
```

pandas' tables, Pillow's pictures and lxml's trees are used in the same way.

A module written in C has no annotations: what its library says of its functions is read, and they take and give an `Any`. frog
knows the types of those of `math`, `os`, `time`, `zlib` and a few others.
A name that no text of an installed module says is reached with `pyCall`, `pyAttr` and `pyModule`, which every one of them has. They give
a `PyObject`, whose methods `froglet.python` brings:

```froglet
import python "os" as os
include froglet.python;

print(os.pyCall("getpid").toInt() > 0);    // true
```

### Functions

```python
from typing import Callable


def apply(f: Callable[[int], int], times: int) -> list[int]:
    return [f(k) for k in range(times)]
```

```froglet
print(apply(fun(k: Int): Int => k * k, 4));    // [0, 1, 4, 9]
```

Python may keep the function: it lives as long as Python holds it. It must be called on the thread that gave it: from another one,
Python gets a `RuntimeError`.

### Errors

An exception is an `Error`: its code is the name of its class, its message Python's text.

```froglet
try {
    mean(List<Float>());
} catch (error: Error) {
    print("${error.code}: ${error.message}");    // ZeroDivisionError: division by zero
}
```

When nothing catches it, the program says where Python raised it, under the message: `at mean (/project/tools.py:8)`. `sys.exit(3)`, whose Error is
`SystemExit`, then ends the program with the status 3, as Python does, without a message.

An Error thrown by a function of the program goes through Python as an exception, and comes out as itself, of its own class and
with its fields. Python code can catch it, with `except Exception` or by name: `from froglet import FrogletError`, whose
`code` and `message` are the Error's.

### Printing

What Python prints and what Froglet prints come out in the order of the calls, on a terminal, in a file and in a pipe.

### Memory and threads

- An object of Python is let go when the last use of its Froglet instance is gone, at that moment; `dispose()`, or `using`, does it
  sooner. Using it afterwards is `FLET3107`.
- Python starts at the first call that needs it. It ends with the program: its `atexit` functions run, its files are closed, its
  threads that are not daemons are waited for.
- Python runs one thread at a time. Any worker of the program may call it; one that waits in Python (`time.sleep`, a read) lets the
  others in, and a program that waits in Froglet does not hold it.
- Ctrl-C and the other signals are the program's: Python does not take them, and Ctrl-C ends the program at once, without a
  `KeyboardInterrupt`. Python code that writes to a connection the other side has closed gets its `BrokenPipeError`, as it expects.
- A call that does nothing takes about 0.15 µs, one that adds two numbers 0.25 µs, one that takes and gives a short text 0.45 µs
  (processor time, Apple M2). A method of an `Any`, found by its name when the program runs, takes about 0.25 µs more.

### What a built program holds

`frog build --native main.flet` puts the project's own `.py` files in the program, those that `tools.py` imports too: it runs when its
folder has moved, and a traceback still names the real files, their lines and what is written there. Packages that are installed
stay where they are, and so does Python: the program uses the one its build found, and looks for another, in the order above, when
that one is gone. Without any it fails with `FLET3110`, which says where it looked. A file that Python opens by itself, or a module it
imports under a name computed at run time, is not in the program.

### Types for a module that has none

`python/<module>.fleti`, in the project, gives types to a module. They win over what is read in it:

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

The types are `Int`, `Float`, `Bool`, `String`, `Any`, `PyObject`, a `List`, a `Set` or a `Map` of them, each possibly `?`; `Void` and
`Result<T, Error>` as a result. `/// @python name` calls a Python function under another Froglet name. A line frog does not
understand is `FLET1875`, on that line. `Examples/FrogletPython` uses three such files.

### Older programs

The lines `interop python`, in `project.pad` and at the top of a file, are those of the frog in C#: they mean `using interop.python`, and are still read.

`include froglet.python;` gives `PyObject`, any object of Python, with methods that do what an expression of Python does with it (`attr`,
`call`, `callMethod`, `item`, `at`, `items`, `toInt`, `toFloat`, `toBool`, `toStr`, their `...OrNull` and `...List` forms, `isNone`, `truthy`,
`value`), and `pyImport`, `pyBuiltin`, `pyEval`, `pyExec`, `pyInt`, `pyFloat`, `pyBool`, `pyStr`, `pyBytes`, `pyList`, `pyDict`, `pyNone`. `pyCall`, `pyAttr` and
`pyModule` give a `PyObject`.

### Limits

- An `async def` is left out: write a function that runs it, with `asyncio.run`. So are a name that starts with `_`, an exception
  class (raise it: its name is the Error's code) and a `Protocol`. The error of the line that uses one says why.
- A Froglet class cannot extend a Python one.
- An object made on one worker cannot be sent to another.
- A web page runs no Python (`FLET1395`), and a bytecode file cannot carry it.
- Opening a folder in an editor, or `frog check`, starts no Python and loads no library: only a program that runs does.

## Froglet from Python

```bash
frog build --lib --for python scoring.flet
pip install ./build/python
```

```python
from scoring import Card, Jump

kim = Card("Kim")
print(kim.add(Jump(120, 30, clean=True)))
```

The exports are Python functions, classes and dataclasses with their annotations and their docstrings, in a package that holds the compiled code:
the program that installs it needs neither frog nor a compiler. `frog build --python` is the same command. A whole program becomes a command that
pip installs with `frog build --for python main.flet`. [libraries.md](libraries.md#python) says how each type crosses, the errors, the threads and
how to publish; `Examples/Interop/library` runs it.

## The first frog

What follows is `frog build --python` of the frog written in C#, which is frozen: its package holds bytecode and needs a runtime wheel.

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
The tests of the first part of this page are the folders `python*` of `Tools/FrogCliSelfHost/tests/foreign/`, which
`Tools/FrogCliSelfHost/tests/Foreign.sh` runs; one of them runs `Examples/FrogletPython` against its `expected.txt`.
