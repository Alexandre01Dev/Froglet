"""Code without annotations, and objects Froglet does not know."""
import datetime
from collections import Counter, deque
from decimal import Decimal
from fractions import Fraction


def day(year, month, day):
    return datetime.date(year, month, day)


def count(words):
    return Counter(words)


def money(text):
    return Decimal(text)


def part(a, b):
    return Fraction(a, b)


def line(*items):
    return deque(items)


class Grid:
    def __init__(self, rows):
        self.rows = rows
        self.title = None

    def __len__(self):
        return len(self.rows)

    def __getitem__(self, at):
        return self.rows[at]

    def __setitem__(self, at, row):
        self.rows[at] = row

    def __call__(self, scale=1, *, shift=0):
        return [[cell * scale + shift for cell in row] for row in self.rows]

    def scaled(self, by, *, title=None):
        made = Grid(self(by))
        made.title = title
        return made


def _hidden():
    return Grid


def grid(rows):
    # A class Froglet does not see: its name starts with `_`.
    class _Own(Grid):
        pass
    return _Own(rows)


def twice(function, value):
    return function(function(value))


def broken():
    class _Bad:
        def __str__(self):
            raise ValueError("no text")
    return _Bad()
