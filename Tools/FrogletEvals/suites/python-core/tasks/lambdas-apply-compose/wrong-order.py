def applyTwice(f, x):
    return f(f(x))


def compose(f, g):
    return lambda x: g(f(x))
