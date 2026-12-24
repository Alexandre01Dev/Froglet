import twice
from twice import Box, HttpServer2, Level, Tall, Wide

print(twice.max_height(), twice.max_height2(), twice.usage(1, 2), twice.usage(first_one2=2, first_one=1))
print(twice.server(), twice.named(HttpServer2("a")), [twice.level(k).name for k in range(3)], Level.TOP_LEVEL2 is twice.level(1))
box, tall = Box(1), Tall(2)
box.value = 5
print(box.value, box.set_value(4), box.value, box.get_value(), box.max_height(), tall.max_height(), tall.max_height2(), Wide().as_wide())
print(twice.mixed(twice.RgbColor2(1, 2)), twice.IOBox().size(), twice.larger(twice.IoBox2()).twice())
# The objects that an iterator makes live until the call returns.
print(twice.cards(Box(k) for k in range(1, 5)), twice.cards([Box(1)]), twice.asked(lambda k: (Box(k) for _ in range(1))))
for call in (lambda: twice.small(1e300), lambda: twice.smalls([1.0, 1e300]), lambda: twice.small(float("inf")), lambda: twice.small(3.4028234e38) > 3e38):
    try:
        print(call())
    except OverflowError as wrong:
        print("OverflowError:", wrong)
