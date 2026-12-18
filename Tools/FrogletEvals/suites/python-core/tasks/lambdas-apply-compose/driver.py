print(applyTwice(lambda x: x + 3, 1), applyTwice(lambda x: x * x, 3))
double_after_increment = compose(lambda x: x * 2, lambda x: x + 1)
print(double_after_increment(5), double_after_increment(-1))
print(compose(lambda x: x - 1, lambda x: x * 10)(2))
