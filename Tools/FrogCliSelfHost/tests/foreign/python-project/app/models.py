"""What the program is about."""
from __future__ import annotations

from dataclasses import dataclass
from enum import Enum


class Role(Enum):
    ADMIN = "admin"
    GUEST = "guest"


@dataclass
class User:
    name: str
    role: Role = Role.GUEST


class Account:
    """What a user owns."""

    def __init__(self, owner: User):
        self.owner = owner
        self.entries: list[int] = []

    def add(self, amount: int) -> int:
        self.entries.append(amount)
        return sum(self.entries)
