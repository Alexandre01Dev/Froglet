from typing import Callable

_feed = None


def open_feed(read: Callable[[], str]) -> None:
    """The texts that `read` gives, until it gives an empty one."""
    global _feed
    _feed = iter(read, "")


def read_all() -> list[str]:
    return [text for text in _feed]


def skip() -> str:
    """The next one, or nothing."""
    return next(_feed, "none")
