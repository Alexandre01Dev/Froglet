class Held:
    def __init__(self, tell):
        self.tell = tell

    def __del__(self):
        self.tell()


def held(tell) -> object:
    return Held(tell)
