"""What it does, with the types of another file."""
from . import models
from .models import Account, User as Person
from helpers import shout


class Savings(Account):
    """An account with a rate."""

    def __init__(self, owner: Person, rate: float = 0.5):
        super().__init__(owner)
        self.rate = rate

    def interest(self) -> float:
        return sum(self.entries) * self.rate


def promote(person: Person) -> Person:
    return Person(shout(person.name), models.Role.ADMIN)


def richest(accounts: list[Account]) -> Account:
    return max(accounts, key=lambda account: sum(account.entries))


def role(person: Person) -> models.Role:
    return person.role
