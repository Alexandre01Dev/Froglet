"""A package of the project."""
from .models import User

VERSION = "2"


def newest(users: list[User]) -> User:
    return users[-1]
