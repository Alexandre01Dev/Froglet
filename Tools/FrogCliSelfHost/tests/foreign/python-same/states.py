from enum import Enum, Flag, auto


class Status(Enum):
    ACTIVE = 1
    CANCELED = 2
    CANCELLED = 2


class Perm(Flag):
    READ = auto()
    WRITE = auto()
    RUN = 1 << 2
    ALL = READ | WRITE | RUN
    LATE = max(8, 4)


class Base(Enum):
    def label(self) -> str:
        return self.name


class Color(Base):
    RED = 1
    GREEN = 2


def last() -> Status:
    return Status.CANCELLED


def is_cancelled(status: Status) -> bool:
    return status == Status.CANCELLED


def both() -> Perm:
    return Perm.READ | Perm.WRITE


def nothing() -> Perm:
    return Perm(0)


def can_write(perm: Perm) -> bool:
    return Perm.WRITE in perm


def named(perm: Perm) -> str:
    return str(perm == Perm.ALL)


def favourite() -> Color:
    return Color.GREEN
