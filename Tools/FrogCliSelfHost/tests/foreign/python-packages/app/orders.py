from dataclasses import dataclass

from .models import User


@dataclass
class Order:
    owner: User
    total: float


def find(user: User) -> list[Order]:
    return [Order(user, 9.5)]
