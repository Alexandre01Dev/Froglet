import sys


class Grid:
    def __init__(self, rows):
        self.rows = rows

    @property
    def shape(self):
        return len(self.rows), len(self.rows[0])

    def __getitem__(self, at):
        row = self.rows[at]
        return Grid([row]) if isinstance(row, list) else row

    def __iter__(self):
        return (Grid([row]) for row in self.rows)

    def caller(self):
        return sys._getframe(1).f_code.co_name

    def __str__(self):
        return " / ".join(" ".join(map(str, row)) for row in self.rows)


def _fill(shape, fill=None):
    rows, columns = (shape, shape) if isinstance(shape, int) else shape
    return Grid([[fill or 0] * columns for _ in range(rows)])


filled = _fill


def span(*places, start=0, stop=None, step=1, kind="int"):
    if len(places) == 1:
        stop = places[0]
    elif places:
        start, stop, step = (*places, step)[:3]
    return list(range(start, stop, step))


def caller():
    """The function that called: pandas' query looks for its caller's variables."""
    return sys._getframe(1).f_code.co_name


def total(of, by=None):
    sums = [sum(row) for row in of.rows]
    return sums if by == "row" else sum(sums)
