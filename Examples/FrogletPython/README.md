# python_tour

Python and Froglet, both ways (Docs/froglet/python.md):

- **Python from Froglet**: `main.flet` imports Python modules (`import python "math"`) and calls them through an
  embedded CPython. The `python/*.fleti` files type the modules; a module without one (`json` here) is reached
  dynamically. A Python exception is a Froglet error whose code is the exception's class.
- **Froglet from Python**: `export/geometry.flet` is a Froglet library that `frog build --python` turns into a typed
  Python package and a wheel, which `export/use_geometry.py` imports.

## Python from Froglet

This example is written as programs were before a `.py` file beside a program was a module
(`Examples/Interop/python`). It still runs as it is; the two `interop python` lines, in `project.pad` and at the top of
`main.flet`, are no longer needed.

Run it from this folder. frog finds the newest Python installed, the project's `.venv`, or the one `FROG_PYTHON` names:

```bash
cd Examples/FrogletPython
frog run main.flet
```

```output
1.4142135623730951
12
0.6
3.141592653589793
3
Froglet calls
Python, and Python
calls Froglet.
ValueError: expected a nonnegative input, got -1.0
Err ValueError
[1, "two", null]
45
```

Packages installed for that Python are importable too. With numpy in a virtual environment:

```bash
uv venv .venv && uv pip install --python .venv numpy
frog run main.flet
```

A `.fleti` line per function types it (`python/math.fleti`):

```froglet
module math;

/// The square root of x, or the ValueError as an Err.
/// @python sqrt
native fun checkedSqrt(x: Float): Result<Float, Error>;

/// pi, to the precision of a float.
native let pi: Float;
```

## Froglet from Python

```bash
cd Examples/FrogletPython
frog build --python export/geometry.flet -o out/py
uv venv out/venv
uv pip install --python out/venv out/py/dist/*.whl froglet-runtime
out/venv/Scripts/python export/use_geometry.py      # out/venv/bin/python on Linux and macOS
```

```output
12.0
1.5 2.5
```

`froglet-runtime` is the wheel holding the embedded FletVm; until it is on an index, build it from this repository
with `py Tools/FrogPython/scripts/build_runtime_wheel.py out/wheels <native folder>` and add
`--find-links out/wheels` to the install (Docs/froglet/python.md, "The runtime wheel").
