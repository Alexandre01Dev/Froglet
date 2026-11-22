"""Calls the Froglet library scoring.flet from Python, through ctypes and nothing else.

    frog build --lib scoring.flet -o build
    python3 scoring.py build/libscoring.dylib      # .so on Linux, scoring.dll on Windows

The declarations below mirror build/scoring.h: a status is an int32, a result comes back through the last
pointer, a String goes in as UTF-8 bytes and a length and comes back as a scoring_string to free.
"""

import ctypes
import sys

OK, ERR, FAILED, MISUSE = 0, 1, 2, 3
MEDALS = ["gold", "silver", "bronze", "none"]


class Jump(ctypes.Structure):
    _fields_ = [("distance", ctypes.c_int64), ("height", ctypes.c_int64), ("clean", ctypes.c_bool)]


class String(ctypes.Structure):
    _fields_ = [("utf8", ctypes.POINTER(ctypes.c_char)), ("length", ctypes.c_size_t)]

    def text(self):
        return ctypes.string_at(self.utf8, self.length).decode("utf-8")


class FrogletError(Exception):
    def __init__(self, status, code, message):
        super().__init__(f"{code}: {message} (status {status})")
        self.status, self.code, self.message = status, code, message


def load(path):
    library = ctypes.CDLL(path)
    runtime = ctypes.c_void_p

    def declare(name, result, *arguments):
        function = getattr(library, "scoring_" + name)
        function.restype = result
        function.argtypes = list(arguments)

    declare("abi_version", ctypes.c_int32)
    declare("runtime_create", ctypes.c_int32, ctypes.POINTER(runtime))
    declare("runtime_destroy", None, runtime)
    declare("error_code", ctypes.c_char_p, runtime)
    declare("error_message", ctypes.c_char_p, runtime)
    declare("string_free", None, ctypes.POINTER(String))
    declare("score", ctypes.c_int32, runtime, Jump, ctypes.POINTER(ctypes.c_int64))
    declare("medal", ctypes.c_int32, runtime, ctypes.c_int64, ctypes.POINTER(ctypes.c_int32))
    declare("best", ctypes.c_int32, runtime, Jump, Jump, ctypes.POINTER(Jump))
    declare("banner", ctypes.c_int32, runtime, ctypes.c_char_p, ctypes.c_size_t, ctypes.c_int64,
            ctypes.POINTER(String))
    declare("speed", ctypes.c_int32, runtime, ctypes.c_double, ctypes.c_double, ctypes.POINTER(ctypes.c_double))
    declare("average", ctypes.c_int32, runtime, ctypes.c_int64, ctypes.c_int64, ctypes.POINTER(ctypes.c_int64))
    return library


class Scoring:
    """The library's runtime, with one Python method per exported function."""

    def __init__(self, path):
        self.library = load(path)
        if self.library.scoring_abi_version() != 1:
            raise RuntimeError("this script was written for ABI version 1")
        self.runtime = ctypes.c_void_p()
        status = self.library.scoring_runtime_create(ctypes.byref(self.runtime))
        if status != OK:
            self.close(check=status)

    def close(self, check=OK):
        error = self._error(check) if check != OK else None
        self.library.scoring_runtime_destroy(self.runtime)
        self.runtime = ctypes.c_void_p()
        if error:
            raise error

    def _error(self, status):
        return FrogletError(status, self.library.scoring_error_code(self.runtime).decode("utf-8"),
                            self.library.scoring_error_message(self.runtime).decode("utf-8"))

    def _call(self, name, *arguments):
        status = getattr(self.library, "scoring_" + name)(self.runtime, *arguments)
        if status != OK:
            raise self._error(status)

    def score(self, distance, height, clean):
        points = ctypes.c_int64()
        self._call("score", Jump(distance, height, clean), ctypes.byref(points))
        return points.value

    def medal(self, points):
        medal = ctypes.c_int32()
        self._call("medal", points, ctypes.byref(medal))
        return MEDALS[medal.value]

    def best(self, first, second):
        best = Jump()
        self._call("best", Jump(*first), Jump(*second), ctypes.byref(best))
        return best.distance, best.height, best.clean

    def banner(self, name, points):
        encoded = name.encode("utf-8")
        line = String()
        self._call("banner", encoded, len(encoded), points, ctypes.byref(line))
        try:
            return line.text()
        finally:
            self.library.scoring_string_free(ctypes.byref(line))

    def speed(self, metres, seconds):
        speed = ctypes.c_double()
        self._call("speed", metres, seconds, ctypes.byref(speed))
        return speed.value

    def average(self, total, jumps):
        average = ctypes.c_int64()
        self._call("average", total, jumps, ctypes.byref(average))
        return average.value


def main():
    if len(sys.argv) != 2:
        sys.exit("usage: python3 scoring.py <path to libscoring>")
    scoring = Scoring(sys.argv[1])
    try:
        points = scoring.score(120, 30, True)
        print(f"first jump: {points} points")
        distance, height, _ = scoring.best((120, 30, True), (150, 10, False))
        print(f"best jump: {distance} cm, {height} cm high")
        print(f"medal: {scoring.medal(points)}")
        print(scoring.banner("  froggy  ", points))
        print(f"speed: {scoring.speed(1.5, 0.5):g} m/s")
        for what, call in [("score of a foul", lambda: scoring.score(-5, 0, False)),
                           ("average of no jumps", lambda: scoring.average(points, 0))]:
            try:
                call()
            except FrogletError as error:
                print(f"{what} failed (status {error.status}): {error.code} {error.message}")
    finally:
        scoring.close()


if __name__ == "__main__":
    main()
