"""Uses the Froglet library export/geometry.flet as a Python package (see README.md for the commands)."""
import geometry

print(geometry.area(3.0, 4.0))
p = geometry.Point(1.0, 2.0).moved(0.5, 0.5)
print(p.x, p.y)
