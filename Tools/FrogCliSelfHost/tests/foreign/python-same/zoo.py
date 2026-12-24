class Shape:
    def scale(self, by: int = 2) -> str:
        """Makes it larger."""
        return f"shape x {by}"

    def both(self, title: str, by: int = 1, low: float = 0.5) -> str:
        return f"{title} {by} {low}"


class Big(Shape):
    def scale(self, by: int = 10) -> str:
        return f"BIG x {by}"

    def both(self, title: str, by: int = 3, low: float = 0.25) -> str:
        return f"BIG {title} {by} {low}"


def make(big: bool) -> Shape:
    return Big() if big else Shape()


def fee(amount: float = 10, rate: float = 1) -> str:
    return f"{amount} x {rate}"
