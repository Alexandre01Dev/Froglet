"""Shapes of the plane."""
from __future__ import annotations

import math
from dataclasses import dataclass, field
from enum import Enum, auto
from typing import Any, Callable, Iterator, Literal, NamedTuple, Optional, TypedDict, Union

SIDES = 4
RATIO: float = 1
UNIT = "cm"
Vector = list[float]
made = 0


class Color(Enum):
    """The colour of a shape."""
    RED = auto()
    GREEN = auto()


@dataclass
class Point:
    """A point of the plane."""
    x: float
    y: float = 0.0


class Size(NamedTuple):
    width: int
    height: int


class Movie(TypedDict, total=False):
    name: str
    year: Optional[int]


class ShapeError(Exception):
    pass


class Shape:
    """Any shape."""

    LIMIT = 3

    def __init__(self, name: str, color: Color = Color.RED, *, tags: Optional[list[str]] = None):
        global made
        made += 1
        self.name = name
        self.color = color
        self.tags: list[str] = tags or []

    def __str__(self):
        return f"{type(self).__name__} {self.name}"

    def area(self) -> float:
        """Its area."""
        raise ShapeError(f"{self.name} has no area")

    def tell(self, each: Callable[[str, int], bool]) -> int:
        """Calls `each` with every tag, until it says no."""
        for k, tag in enumerate(self.tags):
            if not each(tag, k):
                return k
        return len(self.tags)

    @property
    def label(self) -> str:
        return self.name.upper()

    @label.setter
    def label(self, value: str):
        self.name = value.lower()

    @staticmethod
    def count() -> int:
        return made

    @classmethod
    def unit(cls) -> "Shape":
        return cls("unit")


class Square(Shape):
    """A square."""

    def __init__(self, side: float):
        super().__init__("square", Color.GREEN)
        self.side = side

    def area(self) -> float:
        return self.side ** 2


def centroid(points: list[Point]) -> Optional[Point]:
    if not points:
        return None
    return Point(sum(p.x for p in points) / len(points), sum(p.y for p in points) / len(points))


def min_max(values: Vector) -> tuple[float, float]:
    return min(values), max(values)


def describe(shape: Shape, digits: int = 2) -> str:
    return f"{shape}: {shape.area():.{digits}f}"


def words(text: str) -> dict[str, int]:
    counts = {}
    for word in text.split():
        counts[word] = counts.get(word, 0) + 1
    return counts


def letters(text: str) -> set[str]:
    return set(text)


def upto(n: int) -> Iterator[int]:
    for k in range(n):
        yield k


def flip(color: Color) -> Color:
    return Color.GREEN if color is Color.RED else Color.RED


def older(movie: Movie, by: int = 1) -> Movie:
    return {"name": movie["name"], "year": (movie.get("year") or 0) - by}


def area_of(size: Size) -> int:
    return size.width * size.height


def larger(size: Size) -> Size:
    return Size(size.width + 1, size.height + 1)


def reverse(data: bytes) -> bytes:
    return data[::-1]


def mode(kind: Literal["r", "w"] = "r") -> str:
    return "mode " + kind


def anything(value):
    return value


def nothing(value):
    value = 1


def kind(value):
    return type(value).__name__


def total(*numbers: int, scale: float = 1.0, **named: int) -> float:
    return (sum(numbers) + sum(named.values())) * scale


def configure(host: str = "localhost", *, port: int, timeout: Union[float, None] = None, verbose=False) -> str:
    return f"{host}:{port} {timeout} {verbose}"


def later(items: list = [], size=SIDES) -> str:
    return f"{items} {size}"


def maker(kind: str):
    if kind == "square":
        return Square(3)
    if kind == "point":
        return Point(1, 2)
    if kind == "color":
        return Color.GREEN
    if kind == "big":
        return 2 ** 100
    if kind == "size":
        return Size(1, 2)
    return None


def _private():
    pass


async def fetch(url: str) -> str:
    return url


if __name__ == "__main__":
    print("not printed")
