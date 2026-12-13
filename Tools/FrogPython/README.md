# FrogPython: Froglet and Python

The Python side of `frog build --python` (contract: `Docs/froglet/python.md`).

```
runtime/froglet/    the froglet package: FrogletError, FrogletModule; embed.py (calls, objects, hot reload),
                    _native.py (FletVm's embedding library through ctypes)
scripts/            build_runtime_wheel.py (the froglet-runtime wheel of this machine), test.sh
sample/             main.py (the Java sample's library, Tools/FrogJava/sample, from Python), expected.txt
```

## Build and test

```bash
bash ../FrogJava/scripts/build-native.sh /tmp/native                  # FletVm's embedding library (clang, ~1 min)
py -I scripts/build_runtime_wheel.py /tmp/wheels /tmp/native          # froglet_runtime-0.1.0-py3-none-<platform>.whl
FROGLET_EMBED_NATIVE=/tmp/native bash scripts/test.sh /tmp/frogpython-test
```

`FROGLET_NATIVE=<path of fletvm_embed>` makes the runtime load another build of the native library (a developer's)
instead of the one in its wheel.
