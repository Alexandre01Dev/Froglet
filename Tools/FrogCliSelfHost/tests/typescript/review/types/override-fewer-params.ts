class Logger { write(line: string, level: number): string { return level + line; } }
class Plain extends Logger { write(line: string): string { return line; } }
const one: Logger = new Plain();
console.log(one.write("a", 1), new Logger().write("b", 2));
