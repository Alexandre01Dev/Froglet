"""Classes of every shape: a base that is the file's own, two bases, an abstract one, a base that is Python's."""
from abc import ABC, abstractmethod
from dataclasses import dataclass
from typing import Generic, TypeVar

T = TypeVar("T")


class _Named:
    def __init__(self, name: str):
        self.name = name

    def shout(self) -> str:
        return self.name.upper()


class Loud(_Named):
    def twice(self) -> str:
        return self.shout() * 2


class Counts:
    count: int = 0

    def add(self, n: int = 1) -> int:
        self.count += n
        return self.count


class Both(Loud, Counts):
    def all(self) -> str:
        return f"{self.twice()} {self.count}"


class Shape(ABC):
    @abstractmethod
    def area(self) -> float: ...

    def describe(self) -> str:
        return f"{type(self).__name__} of {self.area()}"


class Square(Shape):
    def __init__(self, side: float):
        self.side = side

    def area(self) -> float:
        return self.side ** 2


class Box(Generic[T]):
    def __init__(self, value: T):
        self.value = value

    def get(self) -> T:
        return self.value


class Config(dict):
    """Extends a class of Python, of which frog says nothing."""

    def names(self) -> list[str]:
        return sorted(self)


class Outer:
    class Inner:
        def hi(self) -> str:
            return "hi"

    def __init__(self):
        self.left, self.right = 1, "two"
        self.top = self.bottom = 0

    def inner(self) -> "Outer.Inner":
        return Outer.Inner()

    # Names that every class has in Froglet.
    def dispose(self) -> str:
        return "Python's dispose"

    def equals(self, other: int) -> str:
        return f"equals {other}"

    def toString(self) -> int:
        return 5

    def __call__(self, x: int) -> int:
        return x + 1

    def __getitem__(self, k: int) -> int:
        return k * 10


@dataclass
class Base:
    a: int
    b: int = 1


@dataclass
class More(Base):
    c: str = "c"
    a: int = 5


class BaseModel:
    """As pydantic's: it takes the fields of the class that extends it."""

    def __init__(self, **data):
        for name in type(self).__annotations__:
            setattr(self, name, data[name] if name in data else getattr(type(self), name))


class Settings(BaseModel):
    host: str
    port: int = 80


def shapes() -> list[Shape]:
    return [Square(2.0), Square(3)]


def total(shapes: list[Shape]) -> float:
    return sum(s.area() for s in shapes)


def loudest(first: _Named, second: _Named) -> str:
    return max(first.shout(), second.shout())
