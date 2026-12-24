#include "twice.hpp"
#include <iostream>

int main() {
    twice::Box box(1);
    twice::Tall tall(2);
    box.set_value(5);
    std::cout << twice::max_height() << " " << twice::max_height2() << " " << twice::usage(1, 2) << " " << twice::server().port_number << twice::server().port_number2 << " "
              << box.value() << " " << box.set_value2(4) << " " << box.value() << " " << box.get_value() << " " << tall.max_height() << " " << tall.max_height2() << " "
              << twice::Wide().as_wide2() << " " << twice::mixed({1, 2}).red << twice::IOBox().size() << twice::larger(twice::IoBox2()).twice() << std::endl;
}
