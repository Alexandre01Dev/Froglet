import threading
import time

lock = threading.Lock()
calls = 0
gate = threading.Event()


def add(a: int, b: int) -> int:
    global calls
    with lock:
        calls += 1
    return a + b


def total() -> int:
    return calls


def nap(seconds: float) -> int:
    time.sleep(seconds)
    return threading.active_count()


def later(seconds: float) -> None:
    """Opens the gate from another thread of Python, which needs its lock."""
    def run():
        time.sleep(seconds)
        gate.set()
    threading.Thread(target=run, daemon=True).start()


def is_open() -> bool:
    return gate.is_set()
