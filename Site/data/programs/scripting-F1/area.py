from dataclasses import dataclass

@dataclass
class Circle:
    r: int

@dataclass
class Square:
    side: int

def area(shape: Circle | Square) -> int:
    match shape:
        case Circle(r):
            return 3 * r * r

print(area(Square(2)))
