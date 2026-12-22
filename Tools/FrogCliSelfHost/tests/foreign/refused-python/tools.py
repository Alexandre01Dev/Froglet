class Wrong(Exception):
    pass


async def fetch(url: str) -> str:
    return url


def _own():
    pass


def known(a: int) -> int:
    return a
