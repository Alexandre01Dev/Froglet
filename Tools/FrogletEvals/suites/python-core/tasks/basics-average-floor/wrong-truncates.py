def averageFloor(values):
    if not values:
        return 0
    return int(sum(values) / len(values))
