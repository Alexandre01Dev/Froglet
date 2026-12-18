def scoreLine(name, score):
    unit = "point" if score in (1, -1) else "points"
    return f"{name} scored {score} {unit}"
