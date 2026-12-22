"""Values and annotations that go wrong."""
from typing import Callable, Optional


def lies() -> int:
    return "three"


def lies_inside() -> list[int]:
    return [1, "two"]


def lies_in_dict() -> dict[str, int]:
    return {"a": 1, 2: 2}


def one_text() -> list[str]:
    return "abc"


def nothing_there() -> str:
    return None


def big() -> int:
    return 2 ** 64


def small() -> int:
    return -2 ** 63


def pair() -> tuple[int, str]:
    return (1, "a", 2)


def fails_while_listing() -> list[int]:
    yield 1
    raise LookupError("no more")


def endless(n):
    made = []
    made.append(made)
    return made


def deep(value) -> int:
    return 0


def echo(text: str) -> str:
    return text


def size(text: str) -> int:
    return len(text)


def with_nul() -> str:
    return "a\0b"


def surrogate() -> str:
    return "a\udc80b"


def maybe(value: Optional[int] = None) -> Optional[int]:
    return value


def catches(f: Callable[[int], int]) -> str:
    try:
        return str(f(1))
    except Exception as error:
        return f"{type(error).__name__}, {error}"


def wrong_count(f: Callable[[int], int]) -> int:
    return f(1, 2)


def wrong_type(f: Callable[[int], int]) -> int:
    return f("one")


def by_name(f: Callable[[int], int]) -> int:
    return f(x=1)


kept = []


def keep(f: Callable[[int], int]):
    kept.append(f)


def call_kept(value: int) -> int:
    return kept[-1](value)


def in_thread(f: Callable[[int], int]) -> str:
    import threading
    said = []

    def run():
        try:
            said.append(str(f(1)))
        except Exception as error:
            said.append(f"{type(error).__name__}: {error}")
    thread = threading.Thread(target=run)
    thread.start()
    thread.join()
    return said[0]


def leave():
    import sys
    sys.exit(3)


def placed(a=1, b=2, /, c=3, *rest):
    return [a, b, c, *rest]


def computed(a=len("ab"), b=len("abc"), /, c=len("abcd")):
    return [a, b, c]
