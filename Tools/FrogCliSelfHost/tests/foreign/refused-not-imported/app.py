from dataclasses import dataclass


@dataclass
class User:
    name: str
    age: int


def greet(user: User) -> str:
    return f"hi {user.name}, {user.age}"
