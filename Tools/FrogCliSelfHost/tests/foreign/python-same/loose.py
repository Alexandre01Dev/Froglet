class Celsius(float):
    def __str__(self):
        return f"{float(self)} degrees"


class Name(str):
    pass


def load(k):
    return [b"ab", (1, 2), frozenset({1}), bytearray(b"x"), Celsius(3), Name("ada"), {(1, 2): 3}, {"k": (1, b"z")}, [None, (1,)], ()][k]


def kind(x):
    return f"{type(x).__name__} {x}"


def file_name():
    return b"caf\xe9.txt".decode("utf-8", "surrogateescape")  # as os.listdir does
