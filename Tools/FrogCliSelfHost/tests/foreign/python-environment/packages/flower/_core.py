from dataclasses import dataclass


@dataclass
class Petal:
    """One petal."""
    length: float
    color: str = "red"


def bloom(count: int, length: float = 1.0) -> list[Petal]:
    """Opens a flower."""
    return [Petal(length * (k + 1)) for k in range(count)]
