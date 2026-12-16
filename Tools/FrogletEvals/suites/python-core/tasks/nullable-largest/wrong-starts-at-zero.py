def largest(values):
    if not values:
        return None
    best = 0
    for value in values:
        if value > best:
            best = value
    return best


def largestOr(values, fallback):
    best = largest(values)
    return fallback if best is None else best
