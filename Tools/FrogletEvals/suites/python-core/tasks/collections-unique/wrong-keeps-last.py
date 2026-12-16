def unique(values):
    return [value for index, value in enumerate(values) if value not in values[index + 1:]]
