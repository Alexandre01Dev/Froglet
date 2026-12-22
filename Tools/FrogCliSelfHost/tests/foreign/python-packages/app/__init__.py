"""A package that gives what its files have."""
from . import tools
from .models import User, Level, make as made
from .models import User as Person
from .tools.text import shout

VERSION = "1.2"


def hello(user: User) -> str:
    return tools.join(["hello", user.name])
