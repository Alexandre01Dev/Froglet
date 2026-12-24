gone = 0


class Row:
    """A part of it is a row, as numpy's arrays do."""

    def __init__(self, values):
        self.values = values

    def __getitem__(self, at):
        return Row(self.values[at]) if isinstance(at, slice) else self.values[at]

    def __str__(self):
        return f"Row{self.values}"


def row(values: list) -> object:
    return Row(values)


def pair() -> tuple:
    return (1, 2, 3)


def grow(values: list) -> str:
    values.append(9)
    return str(values)


class Odd:
    """Its operators answer what they like."""

    def __init__(self, x):
        self.x = x

    def __add__(self, other):
        return None

    def __radd__(self, other):
        return None

    def __sub__(self, other):
        return None if other == 1 else Odd(self.x - other) if other == 2 else "text"

    def __mul__(self, other):
        return [1, 2, other]

    def __mod__(self, other):
        return "rest"

    def __neg__(self):
        return None

    def __str__(self):
        return f"Odd[{self.x}]"

    def __del__(self):
        global gone
        gone += 1


def odd(x: int) -> object:
    return Odd(x)


def gone_now() -> int:
    return gone
