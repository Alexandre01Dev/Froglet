class Shape:
    def __init__(self):
        self.name = "shape"

    def area(self):
        return 0

    def describe(self):
        return f"{self.name} of area {self.area()}"


class Rectangle(Shape):
    def __init__(self, width, height):
        super().__init__()
        self.name = "rectangle"
        self.width = width
        self.height = height

    def area(self):
        return self.width * self.height


class Square(Shape):
    def __init__(self, side):
        super().__init__()
        self.name = "square"
        self.side = side

    def area(self):
        return self.side * self.side
