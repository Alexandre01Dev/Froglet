console.log("\x41\u0042\u{43}|\\|\'|\"|\`|\/|\d|\$", 'a"b$c${d}', "tab\there");
console.log("\uD83D\uDE00" === "😀", "\u{1F600}".length, "\u{d83d}\u{de00}", "é日😀".length);
console.log("one \
two", "\v\f\b".length, "\x1b[0m".length, "//".length, '/* no */');
