from dataclasses import dataclass
from shapes import Shape


@dataclass
class Circle(Shape):
    radius: float


def make(radius: float) -> Shape:
    return Circle("round", radius)


def exactly(radius: float) -> Circle:
    return Circle("round", radius)
