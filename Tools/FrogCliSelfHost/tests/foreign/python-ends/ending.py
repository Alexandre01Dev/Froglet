import atexit
import threading
import time
from typing import Callable

from froglet import FrogletError

log = open("log.txt", "w")


def start() -> None:
    """Leaves things to do when the program ends."""
    atexit.register(lambda: print("python says goodbye"))
    log.write("written, never closed")

    def later():
        time.sleep(0.2)
        print("a thread ends its work")
    # One that a worker's call starts is a daemon unless it says otherwise.
    threading.Thread(target=later, daemon=False).start()


def careful(f: Callable[[int], int]) -> str:
    try:
        return str(f(1))
    except FrogletError as error:
        return f"caught {error.code}, {error.message}"
    finally:
        print("finally")


def pipe() -> str:
    """Writes to a pipe whose reader is gone, as a connection that the other side closed."""
    import os
    reader, writer = os.pipe()
    os.close(reader)
    try:
        os.write(writer, b"x")
    except BrokenPipeError as error:
        return type(error).__name__
    return "written"


def talk() -> None:
    for k in range(1000000):
        print("python", k)
