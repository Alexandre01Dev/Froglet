const yes = true;
console.log(yes?.5:1, yes?.25+.5:0, yes ?.5e1: 1);
console.log(1_000.5, .5, 5., 1.5e-3, 12e2, 1E3, 2.5E+2, 0e5, 0.1 + 0.2);
console.log(0xff, 0XfF, 0b1010, 0B11, 0o17, 0xE5, 0xffff_ffff, 0x1fffffffffffff);
console.log(1e21, 123456789012345680000, 1e-7, 5e-324, 1.7976931348623157e308, 9007199254740993);
