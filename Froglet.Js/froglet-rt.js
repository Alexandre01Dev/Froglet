// Internal runtime for the scalar spike. The generated module only exports run(write).
function createRuntime(write) {
    if (typeof write !== "function") {
        throw new TypeError("Froglet run(write) requires a text writer callback.");
    }

    function fail(code, message) {
        const error = new Error(`${code}: ${message}`);
        error.code = code;
        throw error;
    }

    function kind(value) {
        if (value === null) return "Null";
        if (typeof value === "boolean") return "Bool";
        if (typeof value === "string") return "String";
        return "Integer";
    }

    function checkedInt(value) {
        if (value < -9223372036854775808n || value > 9223372036854775807n) {
            fail("FLET2003", "Integer arithmetic overflow.");
        }
        if (value < -9007199254740991n || value > 9007199254740991n) {
            fail("FLETJS004", "Int result is outside the JavaScript safe integer range (±9007199254740991).");
        }
        return Number(value);
    }

    function binary(op, left, right) {
        if (op === "+" && typeof left === "string" && typeof right === "string") {
            return left + right;
        }
        if (!Number.isSafeInteger(left) || !Number.isSafeInteger(right)) {
            fail("FLET2001", `Operator '${op}' requires numeric operands, found ${kind(left)} and ${kind(right)}.`);
        }
        switch (op) {
            case "<": return left < right;
            case "<=": return left <= right;
            case ">": return left > right;
            case ">=": return left >= right;
        }
        if ((op === "/" || op === "%") && right === 0) {
            fail("FLET2002", "Division by zero.");
        }

        // The script stores Number values in the safe range. Compute exactly before narrowing; BigInt
        // division truncates toward zero and its remainder has the dividend's sign (no negative zero).
        const a = BigInt(left);
        const b = BigInt(right);
        switch (op) {
            case "+": return checkedInt(a + b);
            case "-": return checkedInt(a - b);
            case "*": return checkedInt(a * b);
            case "/": return checkedInt(a / b);
            case "%": return checkedInt(a % b);
            default: throw new Error("Unrecognized Froglet binary operator.");
        }
    }

    function negate(value) {
        if (!Number.isSafeInteger(value)) {
            fail("FLET2001", `Unary '-' requires a number, found ${kind(value)}.`);
        }
        return checkedInt(-BigInt(value));
    }

    function truthy(value) {
        // FletValue.IsTruthy for the four supported scalar kinds, not JS ToBoolean.
        return value !== null && value !== false && value !== 0 && value !== "";
    }

    function print(values) {
        // These kinds have the same invariant display strings as Froglet. In particular every admitted
        // Int is below the JS exponential display threshold, and the runtime cannot produce negative zero.
        write(values.map(value => String(value)).join(" ") + "\n");
        return null;
    }

    function returnValue(name, expected, value) {
        const valueKind = kind(value);
        const actual = valueKind === "Integer" ? "Int" : valueKind;
        if (expected !== actual &&
            !(expected === "Void" && actual === "Null") &&
            !(expected === "Any" && actual !== "Null") &&
            !(expected === "Number" && actual === "Int")) {
            fail("FLET2006", `Function '${name}' expects return type '${expected}', but returned '${actual}'.`);
        }
        return value;
    }

    return { binary, negate, truthy, print, returnValue };
}
