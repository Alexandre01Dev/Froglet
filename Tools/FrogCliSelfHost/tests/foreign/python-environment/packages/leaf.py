def parse(text, base=10, *, strict=False):
    return int(text, base) if base else text


def shape(kind):
    return (kind, len(kind))


class Tree:
    def __init__(self, height):
        self.height = height

    def grow(self, by=1):
        self.height += by
        return self
