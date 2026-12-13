"""A Froglet library run by the embedded FletVm: what a generated package's ``_M`` is (Docs/froglet/python.md).

Generated code calls ``EmbeddedModule.open`` once, then ``call``/``construct`` for every export, and makes its
classes from ``FrogletObject``; nothing else should. Every module of the process shares one lock, FletVm's runtime
being one per process.

Types travel as short codes the generator writes: ``J`` Int, ``I`` Int32, ``D`` Float, ``F`` Float32, ``Z`` Bool,
``S`` String, ``V`` nothing, ``C:Name`` an exported class, ``L`` followed by an element's code for a list, and a
trailing ``?`` for a value that may be None.
"""

from __future__ import annotations

import os
import sys
import threading
import weakref

from . import FrogletError, FrogletModule
from . import _native as native

#: Held around every call into the native FletVm.
LOCK = threading.RLock()

_NULL, _BOOL, _INT, _FLOAT, _STRING, _OBJECT, _LIST = 0, 1, 2, 3, 4, 5, 6
_I64 = (-(1 << 63), (1 << 63) - 1)
_I32 = (-(1 << 31), (1 << 31) - 1)


class _Type:
    """A parsed type code."""

    __slots__ = ("kind", "nullable", "element", "cls")

    def __init__(self, kind: str, nullable: bool, element: "_Type | None" = None, cls: str | None = None) -> None:
        self.kind = kind
        self.nullable = nullable
        self.element = element
        self.cls = cls


_PARSED: dict[str, _Type] = {}


def _parse(code: str) -> _Type:
    parsed = _PARSED.get(code)
    if parsed is None:
        nullable = code.endswith("?")
        body = code[:-1] if nullable else code
        if body.startswith("L"):
            parsed = _Type("L", nullable, element=_parse(body[1:]))
        elif body.startswith("C:"):
            parsed = _Type("C", nullable, cls=body[2:])
        else:
            parsed = _Type(body, nullable)
        _PARSED[code] = parsed
    return parsed


class FrogletObject:
    """The base of every generated class: an object that stays in the embedded FletVm, held by a handle released
    when the Python object is collected."""

    __slots__ = ("_froglet_module", "_froglet_handle", "_froglet_finalizer", "__weakref__")

    def _froglet_attach(self, module: "EmbeddedModule", handle: int) -> None:
        self._froglet_module = module
        self._froglet_handle = handle
        self._froglet_finalizer = weakref.finalize(self, module._release_later, handle)

    def __repr__(self) -> str:
        return f"<{type(self).__name__} (Froglet) handle {getattr(self, '_froglet_handle', 0)}>"


class EmbeddedModule(FrogletModule):
    """One loaded library: its module number in FletVm, its functions by the indexes generated code passes."""

    def __init__(self, name: str, functions: tuple[str, ...], number: int) -> None:
        self._name = name
        self._function_names = functions
        self._number = number
        self._functions = self._resolve()
        self._generation = 0
        self._released: list[int] = []
        self._listeners: list = []
        self._classes: dict[str, type] = {}
        self._watcher: _Watcher | None = None

    @staticmethod
    def open(bytecode: str, name: str, functions: tuple[str, ...]) -> "EmbeddedModule":
        """Loads the library ``name`` from ``bytecode``, its functions looked up by ``functions``. With
        ``FROGLET_RELOAD=<.fletbc file or folder holding it>`` it loads that file instead and watches it."""
        watched = _reload_path(bytecode)
        with LOCK:
            number = native.load(watched or bytecode)
            if number == 0:
                raise native.last_failure()
            module = EmbeddedModule(name, tuple(functions), number)
        if watched:
            module.watch(watched)
        return module

    def bind_classes(self, classes: dict[str, type]) -> None:
        """The generated classes, by their Froglet names: what ``C:Name`` results are wrapped in."""
        self._classes.update(classes)

    def _resolve(self) -> list[int]:
        return [native.lookup(self._number, function) for function in self._function_names]

    # ── FrogletModule ─────────────────────────────────────────────────────────────────────────────────────────────

    @property
    def name(self) -> str:
        return self._name

    @property
    def engine(self) -> str:
        return "embedded"

    @property
    def generation(self) -> int:
        return self._generation

    def reload(self, bytecode: str) -> None:
        path = os.path.abspath(os.fspath(bytecode))
        with LOCK:
            if native.reload(self._number, path) == 0:
                raise native.last_failure()
            self._functions = self._resolve()
            self._generation += 1
        for listener in list(self._listeners):
            listener()

    def watch(self, bytecode: str) -> None:
        self.stop_watching()
        self._watcher = _Watcher(self, os.path.abspath(os.fspath(bytecode)))
        self._watcher.start()

    def stop_watching(self) -> None:
        if self._watcher is not None:
            self._watcher.stop()
            self._watcher = None

    def on_reload(self, listener) -> None:
        self._listeners.append(listener)

    # ── What generated code calls ─────────────────────────────────────────────────────────────────────────────────

    def _release_later(self, handle: int) -> None:
        # A finalizer may run on any thread, inside another call: the handle is released by the next call.
        self._released.append(handle)

    def call(self, index: int, parameters: tuple[str, ...], result: str, *arguments):
        """Calls function ``index`` with ``arguments`` of the types ``parameters`` and answers its ``result``."""
        with LOCK:
            self._enter()
            for code, value, name in zip(parameters, arguments, range(len(arguments))):
                self._arg(_parse(code), value, name)
            self._invoke(index)
            return self._result(_parse(result))

    def construct(self, target: FrogletObject, index: int, parameters: tuple[str, ...], *arguments) -> None:
        """Calls constructor ``index`` and makes ``target`` the object it answered."""
        with LOCK:
            self._enter()
            for code, value, name in zip(parameters, arguments, range(len(arguments))):
                self._arg(_parse(code), value, name)
            self._invoke(index)
            handle = native.result_handle(self._number)
        if handle == 0:
            raise FrogletError("FLETPY2004", f"a constructor of {type(target).__name__} answered no object")
        target._froglet_attach(self, handle)

    def _enter(self) -> None:
        while self._released:
            native.release(self._released.pop())
        native.arg_clear()

    def _invoke(self, index: int) -> None:
        function = self._functions[index]
        if function < 0:
            raise FrogletError("FLETPY2002", f"{self._name} no longer has {self._function_names[index]} (generation "
                               f"{self._generation}): regenerate the Python module, or put it back")
        if native.invoke(self._number, function) == 0:
            raise native.last_failure()

    def _arg(self, kind: _Type, value, position) -> None:
        if value is None:
            if not kind.nullable:
                raise TypeError(f"argument {position + 1} may not be None")
            native.arg_null()
            return
        k = kind.kind
        if k == "J" or k == "I":
            native.arg_int(_int(value, _I64 if k == "J" else _I32, position))
        elif k == "D" or k == "F":
            native.arg_float(_float(value, position))
        elif k == "Z":
            if not isinstance(value, bool):
                raise TypeError(f"argument {position + 1} must be a bool, not {type(value).__name__}")
            native.arg_bool(value)
        elif k == "S":
            if not isinstance(value, str):
                raise TypeError(f"argument {position + 1} must be a str, not {type(value).__name__}")
            native.arg_string(value)
        elif k == "C":
            if native.arg_handle(self._number, self._handle_of(value, kind.cls, position)) == 0:
                raise native.last_failure()
        elif k == "L":
            self._arg_list(kind.element, value, position)
        else:
            raise TypeError(f"no Froglet argument of kind {k}")

    def _handle_of(self, value, cls: str, position) -> int:
        expected = self._classes.get(cls)
        if expected is not None and not isinstance(value, expected):
            raise TypeError(f"argument {position + 1} must be a {cls}, not {type(value).__name__}")
        handle = getattr(value, "_froglet_handle", None)
        if handle is None:
            raise TypeError(f"argument {position + 1} is not a Froglet object")
        return handle

    def _arg_list(self, element: _Type, items, position) -> None:
        if isinstance(items, (str, bytes)) or not hasattr(items, "__iter__"):
            raise TypeError(f"argument {position + 1} must be a list, not {type(items).__name__}")
        number = self._number
        handle = native.list_new(number)
        if handle == 0:
            raise native.last_failure()
        try:
            k = element.kind
            for item in items:
                if item is None:
                    if not element.nullable:
                        raise TypeError(f"argument {position + 1} may not hold None")
                    added = native.list_add_null(number, handle)
                elif k == "J" or k == "I":
                    added = native.list_add_int(number, handle, _int(item, _I64 if k == "J" else _I32, position))
                elif k == "D" or k == "F":
                    added = native.list_add_float(number, handle, _float(item, position))
                elif k == "Z":
                    if not isinstance(item, bool):
                        raise TypeError(f"argument {position + 1} must hold bools")
                    added = native.list_add_bool(number, handle, item)
                elif k == "S":
                    if not isinstance(item, str):
                        raise TypeError(f"argument {position + 1} must hold strs")
                    added = native.list_add_string(number, handle, item)
                elif k == "C":
                    added = native.list_add_handle(number, handle, self._handle_of(item, element.cls, position))
                else:
                    raise TypeError(f"no Froglet list item of kind {k}")
                if added == 0:
                    raise native.last_failure()
            if native.arg_handle(number, handle) == 0:
                raise native.last_failure()
        finally:
            native.release(handle)

    def _result(self, kind: _Type):
        k = kind.kind
        if k == "V":
            return None
        actual = native.result_kind()
        if actual == _NULL:
            return None
        if k == "J" or k == "I":
            return native.result_int()
        if k == "D" or k == "F":
            return native.result_float() if actual == _FLOAT else float(native.result_int())
        if k == "Z":
            return native.result_bool()
        if k == "S":
            return native.result_string()
        if k == "C":
            return self._wrap(kind.cls, native.result_handle(self._number))
        if k == "L":
            handle = native.result_handle(self._number)
            try:
                return self._list(kind.element, handle)
            finally:
                native.release(handle)
        raise FrogletError("FLETPY2005", f"no Python value for a result of kind {k}")

    def _wrap(self, cls: str, handle: int):
        if handle == 0:
            return None
        target = self._classes.get(cls)
        if target is None:
            native.release(handle)
            raise FrogletError("FLETPY2005", f"no Python class {cls} for a Froglet object")
        made = target.__new__(target)
        made._froglet_attach(self, handle)
        return made

    def _list(self, element: _Type, handle: int) -> list:
        number = self._number
        length = native.list_length(number, handle)
        items = []
        k = element.kind
        for index in range(max(0, length)):
            kind = native.list_kind(number, handle, index)
            if kind == _NULL:
                items.append(None)
            elif kind == _BOOL:
                items.append(native.list_bool(number, handle, index))
            elif kind == _INT:
                value = native.list_int(number, handle, index)
                items.append(float(value) if k in ("D", "F") else value)
            elif kind == _FLOAT:
                items.append(native.list_float(number, handle, index))
            elif kind == _STRING:
                items.append(native.list_string(number, handle, index))
            elif k == "C":
                items.append(self._wrap(element.cls, native.list_handle(number, handle, index)))
            else:
                raise FrogletError("FLETPY2005", f"a list item of kind {kind} has no Python type here")
        return items


def _int(value, bounds: tuple[int, int], position) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        index = getattr(value, "__index__", None)
        if index is None or isinstance(value, bool):
            raise TypeError(f"argument {position + 1} must be an int, not {type(value).__name__}")
        value = index()
    if not bounds[0] <= value <= bounds[1]:
        raise OverflowError(f"argument {position + 1} ({value}) does not fit a Froglet "
                            f"{'Int' if bounds == _I64 else 'Int32'}")
    return value


def _float(value, position) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise TypeError(f"argument {position + 1} must be a float, not {type(value).__name__}")
    return float(value)


def _reload_path(bytecode: str) -> str | None:
    """FROGLET_RELOAD: a .fletbc file, or a folder holding ``bytecode``'s file name."""
    setting = os.environ.get("FROGLET_RELOAD")
    if not setting:
        return None
    path = os.path.abspath(setting)
    file = os.path.basename(bytecode)
    if os.path.isdir(path):
        candidate = os.path.join(path, file)
        return candidate if os.path.isfile(candidate) else None
    return path if os.path.basename(path) == file else None


class _Watcher(threading.Thread):
    """Reloads when the watched file changes; a burst of writes is one reload, once the file stops changing."""

    def __init__(self, module: EmbeddedModule, file: str) -> None:
        super().__init__(name=f"froglet-reload-{module.name}", daemon=True)
        self._module = module
        self._file = file
        self._stopped = threading.Event()

    def _stamp(self):
        try:
            status = os.stat(self._file)
            return status.st_size, status.st_mtime_ns
        except OSError:
            return None

    def run(self) -> None:
        last = self._stamp()
        while not self._stopped.wait(0.1):
            stamp = self._stamp()
            if stamp is None or stamp == last:
                continue
            # The writer is done when the size and the time are the same twice, 50 ms apart.
            while not self._stopped.wait(0.05):
                again = self._stamp()
                if again == stamp:
                    break
                stamp = again
            if self._stopped.is_set() or stamp is None:
                return
            last = stamp
            try:
                self._module.reload(self._file)
                print(f"[froglet] {self._module.name} reloaded from {self._file}", file=sys.stderr)
            except FrogletError as failure:
                print(f"[froglet] {self._module.name} was not reloaded, the old code stays: {failure}", file=sys.stderr)

    def stop(self) -> None:
        self._stopped.set()
