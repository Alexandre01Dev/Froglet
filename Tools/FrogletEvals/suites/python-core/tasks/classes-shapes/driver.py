shapes = [Shape(), Rectangle(2, 3), Square(4)]
for shape in shapes:
    print(shape.describe())
print(Rectangle(0, 5).area(), Square(1).describe())
print(sum(shape.area() for shape in shapes))
