"""FletVm's embedding library (Tools/FletVm/Embed.flet, built with ``frog build --lib --shared --name fletvm_embed``)
through ctypes. Its C ABI is Docs/froglet/c-abi.md's: every function takes the runtime first and its result last, and
answers a status. One runtime per process, created on first use; every function here must be called with
``froglet.embed.LOCK`` held. ctypes releases the GIL during each foreign call; the lock keeps FletVm single-threaded.
"""

from __future__ import annotations

import ctypes
import os
import platform
import sys

from . import ABI, FrogletError

NAME = "fletvm_embed"

_i64 = ctypes.c_int64
_f64 = ctypes.c_double
_bool = ctypes.c_bool
_ptr = ctypes.c_void_p
_char_p = ctypes.c_char_p
_size = ctypes.c_size_t


class _String(ctypes.Structure):
    _fields_ = [("utf8", ctypes.c_void_p), ("length", ctypes.c_size_t)]


def platform_name() -> str:
    """``windows-x86_64``, ``linux-aarch64``, ``macos-aarch64``… as the Java runtime names them."""
    system = "windows" if sys.platform.startswith("win") else "macos" if sys.platform == "darwin" else "linux"
    machine = platform.machine().lower()
    machine = {"amd64": "x86_64", "x64": "x86_64", "arm64": "aarch64"}.get(machine, machine)
    return f"{system}-{machine}"


def file_name(library: str) -> str:
    if sys.platform.startswith("win"):
        return library + ".dll"
    return "lib" + library + (".dylib" if sys.platform == "darwin" else ".so")


def _load():
    """The library, the ones it needs loaded before it. ``FROGLET_NATIVE=<path of fletvm_embed>`` loads a developer's
    build instead of the one this package ships in ``froglet/native/``."""
    override = os.environ.get("FROGLET_NATIVE")
    if override:
        main = os.path.abspath(override)
        folder = os.path.dirname(main)
        others = [entry for entry in sorted(os.listdir(folder))
                  if entry != os.path.basename(main) and entry.endswith((".dll", ".so", ".dylib"))]
    else:
        folder = os.path.join(os.path.dirname(os.path.abspath(__file__)), "native")
        index = os.path.join(folder, "files.txt")
        if not os.path.isfile(index):
            raise FrogletError("FLETPY1003", f"this froglet runtime has no native FletVm for {platform_name()} "
                               f"({folder}): install the froglet-runtime wheel built for this machine, or set "
                               "FROGLET_NATIVE to a fletvm_embed library")
        with open(index, encoding="utf-8") as lines:
            listed = [line.strip() for line in lines if line.strip()]
        main = os.path.join(folder, file_name(NAME))
        others = [entry for entry in listed if entry != file_name(NAME)]
    if hasattr(os, "add_dll_directory"):
        _load.directory = os.add_dll_directory(folder)
    keep = []
    for other in others:
        try:
            keep.append(ctypes.CDLL(os.path.join(folder, other)))
        except OSError:
            pass  # a library the main one does not need on this machine
    library = ctypes.CDLL(main)
    library._froglet_keep = keep
    return library


_LIB = _load()


def _function(name: str, result, *parameters):
    function = getattr(_LIB, f"{NAME}_{name}")
    function.restype = result
    function.argtypes = list(parameters)
    return function


def _export(name: str, *parameters):
    """An export of Embed.flet: (runtime, parameters…, result*) → status, the result pointer omitted for a Void."""
    return _function(name, ctypes.c_int32, _ptr, *parameters)


_runtime_create = _function("runtime_create", ctypes.c_int32, ctypes.POINTER(_ptr))
_error_code = _function("error_code", _char_p, _ptr)
_error_message = _function("error_message", _char_p, _ptr)
_string_free = _function("string_free", None, ctypes.POINTER(_String))

_load_module = _export("load", _ptr, _size, ctypes.POINTER(_i64))
_reload = _export("reload", _i64, _ptr, _size, ctypes.POINTER(_i64))
_generation = _export("generation", _i64, ctypes.POINTER(_i64))
_unload = _export("unload", _i64)
_lookup = _export("lookup", _i64, _ptr, _size, ctypes.POINTER(_i64))
_arg_clear = _export("argClear")
_arg_int = _export("argInt", _i64)
_arg_float = _export("argFloat", _f64)
_arg_bool = _export("argBool", _bool)
_arg_string = _export("argString", _ptr, _size)
_arg_null = _export("argNull")
_arg_handle = _export("argHandle", _i64, _i64, ctypes.POINTER(_i64))
_invoke = _export("invoke", _i64, _i64, ctypes.POINTER(_i64))
_result_kind = _export("resultKind", ctypes.POINTER(_i64))
_result_int = _export("resultInt", ctypes.POINTER(_i64))
_result_float = _export("resultFloat", ctypes.POINTER(_f64))
_result_bool = _export("resultBool", ctypes.POINTER(_bool))
_result_string = _export("resultString", ctypes.POINTER(_String))
_result_handle = _export("resultHandle", _i64, ctypes.POINTER(_i64))
_release = _export("release", _i64)
_handle_kind = _export("handleKind", _i64, _i64, ctypes.POINTER(_i64))
_list_new = _export("listNew", _i64, ctypes.POINTER(_i64))
_list_add_int = _export("listAddInt", _i64, _i64, _i64, ctypes.POINTER(_i64))
_list_add_float = _export("listAddFloat", _i64, _i64, _f64, ctypes.POINTER(_i64))
_list_add_bool = _export("listAddBool", _i64, _i64, _bool, ctypes.POINTER(_i64))
_list_add_string = _export("listAddString", _i64, _i64, _ptr, _size, ctypes.POINTER(_i64))
_list_add_null = _export("listAddNull", _i64, _i64, ctypes.POINTER(_i64))
_list_add_handle = _export("listAddHandle", _i64, _i64, _i64, ctypes.POINTER(_i64))
_list_length = _export("listLength", _i64, _i64, ctypes.POINTER(_i64))
_list_kind = _export("listKind", _i64, _i64, _i64, ctypes.POINTER(_i64))
_list_int = _export("listInt", _i64, _i64, _i64, ctypes.POINTER(_i64))
_list_float = _export("listFloat", _i64, _i64, _i64, ctypes.POINTER(_f64))
_list_bool = _export("listBool", _i64, _i64, _i64, ctypes.POINTER(_bool))
_list_string = _export("listString", _i64, _i64, _i64, ctypes.POINTER(_String))
_list_handle = _export("listHandle", _i64, _i64, _i64, ctypes.POINTER(_i64))
_error_code_export = _export("errorCode", ctypes.POINTER(_String))
_error_message_export = _export("errorMessage", ctypes.POINTER(_String))
_abi_version = _export("abiVersion", ctypes.POINTER(_i64))

_LONG = _i64()
_DOUBLE = _f64()
_BOOL = _bool()
_STRING = _String()


def _check(status: int) -> None:
    """Raises the runtime's failure when ``status`` is not OK: a Froglet failure inside an export."""
    if status == 0:
        return
    code = (_error_code(_RUNTIME) or b"").decode("utf-8", "replace")
    message = (_error_message(_RUNTIME) or b"").decode("utf-8", "replace")
    raise FrogletError(code or "FLETPY2000", message or f"the embedded FletVm failed (status {status})")


def _create_runtime():
    slot = _ptr()
    status = _runtime_create(ctypes.byref(slot))
    if status != 0:
        raise FrogletError("FLETPY1001", f"FletVm's runtime could not start (status {status})")
    abi = _i64()
    if _abi_version(slot, ctypes.byref(abi)) != 0 or abi.value != ABI:
        raise FrogletError("FLETPY1002", f"the native FletVm speaks version {abi.value} of the embedding contract, this "
                           f"runtime {ABI}: use the native library built with this runtime")
    return slot


_RUNTIME = _create_runtime()


def _utf8(text: str):
    data = text.encode("utf-8", "surrogatepass")
    return ctypes.c_char_p(data), len(data)


def _long(status: int) -> int:
    _check(status)
    return _LONG.value


def _text(status: int) -> str:
    """Reads and frees the string struct a String result was written to."""
    _check(status)
    try:
        if not _STRING.utf8 or _STRING.length == 0:
            return ""
        return ctypes.string_at(_STRING.utf8, _STRING.length).decode("utf-8", "replace")
    finally:
        _string_free(ctypes.byref(_STRING))


def load(path: str) -> int:
    pointer, length = _utf8(path)
    return _long(_load_module(_RUNTIME, pointer, length, ctypes.byref(_LONG)))


def reload(module: int, path: str) -> int:
    pointer, length = _utf8(path)
    return _long(_reload(_RUNTIME, module, pointer, length, ctypes.byref(_LONG)))


def generation(module: int) -> int:
    return _long(_generation(_RUNTIME, module, ctypes.byref(_LONG)))


def unload(module: int) -> None:
    _check(_unload(_RUNTIME, module))


def lookup(module: int, name: str) -> int:
    pointer, length = _utf8(name)
    return _long(_lookup(_RUNTIME, module, pointer, length, ctypes.byref(_LONG)))


def arg_clear() -> None:
    _check(_arg_clear(_RUNTIME))


def arg_int(value: int) -> None:
    _check(_arg_int(_RUNTIME, value))


def arg_float(value: float) -> None:
    _check(_arg_float(_RUNTIME, value))


def arg_bool(value: bool) -> None:
    _check(_arg_bool(_RUNTIME, value))


def arg_string(value: str) -> None:
    pointer, length = _utf8(value)
    _check(_arg_string(_RUNTIME, pointer, length))


def arg_null() -> None:
    _check(_arg_null(_RUNTIME))


def arg_handle(module: int, handle: int) -> int:
    return _long(_arg_handle(_RUNTIME, module, handle, ctypes.byref(_LONG)))


def invoke(module: int, function: int) -> int:
    return _long(_invoke(_RUNTIME, module, function, ctypes.byref(_LONG)))


def result_kind() -> int:
    return _long(_result_kind(_RUNTIME, ctypes.byref(_LONG)))


def result_int() -> int:
    return _long(_result_int(_RUNTIME, ctypes.byref(_LONG)))


def result_float() -> float:
    _check(_result_float(_RUNTIME, ctypes.byref(_DOUBLE)))
    return _DOUBLE.value


def result_bool() -> bool:
    _check(_result_bool(_RUNTIME, ctypes.byref(_BOOL)))
    return bool(_BOOL.value)


def result_string() -> str:
    return _text(_result_string(_RUNTIME, ctypes.byref(_STRING)))


def result_handle(module: int) -> int:
    return _long(_result_handle(_RUNTIME, module, ctypes.byref(_LONG)))


def release(handle: int) -> None:
    _check(_release(_RUNTIME, handle))


def handle_kind(module: int, handle: int) -> int:
    return _long(_handle_kind(_RUNTIME, module, handle, ctypes.byref(_LONG)))


def list_new(module: int) -> int:
    return _long(_list_new(_RUNTIME, module, ctypes.byref(_LONG)))


def list_add_int(module: int, handle: int, value: int) -> int:
    return _long(_list_add_int(_RUNTIME, module, handle, value, ctypes.byref(_LONG)))


def list_add_float(module: int, handle: int, value: float) -> int:
    return _long(_list_add_float(_RUNTIME, module, handle, value, ctypes.byref(_LONG)))


def list_add_bool(module: int, handle: int, value: bool) -> int:
    return _long(_list_add_bool(_RUNTIME, module, handle, value, ctypes.byref(_LONG)))


def list_add_string(module: int, handle: int, value: str) -> int:
    pointer, length = _utf8(value)
    return _long(_list_add_string(_RUNTIME, module, handle, pointer, length, ctypes.byref(_LONG)))


def list_add_null(module: int, handle: int) -> int:
    return _long(_list_add_null(_RUNTIME, module, handle, ctypes.byref(_LONG)))


def list_add_handle(module: int, handle: int, item: int) -> int:
    return _long(_list_add_handle(_RUNTIME, module, handle, item, ctypes.byref(_LONG)))


def list_length(module: int, handle: int) -> int:
    return _long(_list_length(_RUNTIME, module, handle, ctypes.byref(_LONG)))


def list_kind(module: int, handle: int, index: int) -> int:
    return _long(_list_kind(_RUNTIME, module, handle, index, ctypes.byref(_LONG)))


def list_int(module: int, handle: int, index: int) -> int:
    return _long(_list_int(_RUNTIME, module, handle, index, ctypes.byref(_LONG)))


def list_float(module: int, handle: int, index: int) -> float:
    _check(_list_float(_RUNTIME, module, handle, index, ctypes.byref(_DOUBLE)))
    return _DOUBLE.value


def list_bool(module: int, handle: int, index: int) -> bool:
    _check(_list_bool(_RUNTIME, module, handle, index, ctypes.byref(_BOOL)))
    return bool(_BOOL.value)


def list_string(module: int, handle: int, index: int) -> str:
    return _text(_list_string(_RUNTIME, module, handle, index, ctypes.byref(_STRING)))


def list_handle(module: int, handle: int, index: int) -> int:
    return _long(_list_handle(_RUNTIME, module, handle, index, ctypes.byref(_LONG)))


def last_failure() -> FrogletError:
    """The failure Embed.flet recorded for the last export that answered 0."""
    code = _text(_error_code_export(_RUNTIME, ctypes.byref(_STRING)))
    message = _text(_error_message_export(_RUNTIME, ctypes.byref(_STRING)))
    return FrogletError(code, message)
