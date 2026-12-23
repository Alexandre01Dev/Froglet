from helper import ENDING


def line(name: str) -> str:
    return name + ENDING


def fail():
    raise ValueError("from a file that has moved")
