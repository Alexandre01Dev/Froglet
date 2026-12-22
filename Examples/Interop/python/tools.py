"""Small tools."""


def greet(name: str, times: int = 1) -> str:
    """Says hello, several times when asked."""
    return ", ".join(["hello " + name] * times)


def mean(values: list[float]) -> float:
    """The mean of some numbers."""
    return sum(values) / len(values)
