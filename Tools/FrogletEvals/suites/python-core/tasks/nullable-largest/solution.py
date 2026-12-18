def largest(values):
    return max(values) if values else None


def largestOr(values, fallback):
    best = largest(values)
    return fallback if best is None else best
