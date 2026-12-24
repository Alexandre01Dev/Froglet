from __future__ import annotations

from dataclasses import dataclass
from enum import Enum
from typing import TYPE_CHECKING

from . import tools

if TYPE_CHECKING:
    from .orders import Order


class Level(Enum):
    LOW = 1
    HIGH = 2


@dataclass
class User:
    name: str
    level: Level = Level.LOW

    def orders(self) -> list[Order]:
        from .orders import find
        return find(self)


def make(name: str) -> User:
    return User(tools.join([name]), Level.HIGH)
