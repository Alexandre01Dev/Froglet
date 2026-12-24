from dataclasses import dataclass, field


@dataclass
class Price:
    amount: float

    def __post_init__(self):
        self.amount = self.amount * 1.2  # with the tax


@dataclass
class Tag:
    name: str
    seen: int = field(default=0, compare=False)


@dataclass
class Port:
    number: int

    def __init__(self, text: str):
        self.number = int(text)


@dataclass
class Plain:
    x: int


def price(amount: float) -> Price:
    return Price(amount)


def show(price: Price) -> str:
    return f"{price.amount:.2f}"


def tag(name: str, seen: int) -> Tag:
    return Tag(name, seen)


def same(a: Tag, b: Tag) -> bool:
    return a == b


def port(text: str) -> Port:
    return Port(text)


def next_port(port: Port) -> int:
    return port.number + 1


def plain(value: Plain) -> Plain:
    return value
