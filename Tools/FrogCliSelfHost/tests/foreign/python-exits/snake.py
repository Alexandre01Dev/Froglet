import sys


def leave(code: int) -> None:
    print("python leaves")
    sys.exit(code)


def leave_text() -> None:
    sys.exit("a reason")


def leave_zero() -> None:
    sys.exit()
