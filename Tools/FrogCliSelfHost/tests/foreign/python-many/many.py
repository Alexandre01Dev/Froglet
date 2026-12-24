import gc
import sys
from dataclasses import dataclass
from typing import Callable, Optional


@dataclass
class Point:
    x: float
    y: float


class Box:
    alive = 0

    def __init__(self, held: Optional["Box"] = None):
        self.held = held
        Box.alive += 1

    def __del__(self):
        Box.alive -= 1


def boxes() -> int:
    gc.collect()
    return Box.alive


def blocks() -> int:
    gc.collect()
    return sys.getallocatedblocks()


def nothing() -> None:
    pass


def words(text: str, at: dict[str, int]) -> dict[str, int]:
    return {word: at.get(word, 0) for word in text.split()}


def turn(points: list[Point]) -> list[Point]:
    return [Point(p.y, p.x) for p in points]


def fails(value):
    raise ValueError(value)


def apply(f: Callable[[int], int], value: int) -> int:
    return f(value)


def same(value):
    return value
