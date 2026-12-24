from typing import Any, Callable

def adder(n: int) -> Any:
    def add(x, y=0):
        return x + y + n
    return add

def failing() -> Any:
    def go():
        raise ValueError("no way")
    return go

def pick(items: list[Any], k: int) -> Any:
    return items[k]
