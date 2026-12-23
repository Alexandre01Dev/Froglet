from dataclasses import dataclass
from typing import Callable

_watch = None


def on_point(watch: Callable[[int], None]) -> None:
    """Calls `watch` for each line that is made."""
    global _watch
    _watch = watch


@dataclass
class Point:
    x: int


@dataclass
class Line:
    name: str
    start: Point
    note: str


# As a tool that watches the objects of a program does.
def _made(self, x):
    self.x = x
    if _watch is not None:
        _watch(x)


Point.__init__ = _made


def total(lines: list[Line]) -> int:
    return sum(line.start.x + len(line.note) for line in lines)


def by_name(lines: dict[str, Line]) -> str:
    return ", ".join(f"{k}={v.name}" for k, v in lines.items())
