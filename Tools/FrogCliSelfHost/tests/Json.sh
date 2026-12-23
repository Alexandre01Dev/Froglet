#!/usr/bin/env bash
# std.json in a native program of the Froglet-written frog (Tools/FletLlvm/runtime/fletllvm-json.h). Each program below
# prints what it reads, and must print what the C# frog's virtual machine did, which is written after it: the values,
# the codes and the messages of Froglet/StandardLibrary/Dom/StandardJsonModule.cs.
#
#   reads       194 texts, valid and not, a case each
#   members     every member on every kind, a Json held as an Any, and halves of surrogate pairs
#   types       json.decode<T> and json.encode<T>, and their failures
#   limits      256 levels, a million values, 32 MiB, and one past each
#   crossing    a Json never crosses to another worker; its text does
#   kinds       what a call says of an argument of each kind of value
#   named_*     a class, a struct, a record or an enum of the program named Json, told from std.json's
#   checked     the same with a record, the code's own checks on (FROG_CHECK_KINDS)
#   tells       is, as?, as and match on a value held as an Any: records, enums and classes, two modules with the same
#               names, and the types of the runtime
#   memory      200,000 rounds of messages read, walked, decoded and refused: never more than 24 MB held
#
#   bash Tools/FrogCliSelfHost/tests/Json.sh <native frog> [work folder] [more arguments of frog build, as --clang]
#
# Last line: "Json.sh: N of N cases".
set -u
usage="usage: Json.sh <native frog> [work folder] [frog build arguments]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${2:-$(mktemp -d /tmp/json.XXXXXX)}
shift; [ $# = 0 ] || shift
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT="$root"
export FROG_JOBS="${FROG_JOBS:-4}"
more=("$@")
most=24
passed=0
total=0

case_is() {
    # case_is <name> <0 when right> <what happened>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "ok   $1"
    else
        echo "FAIL $1: $3"
    fi
}

said_by() {
    # said_by <name>: builds and runs $work/<name>.flet; what it prints goes to <name>.said, false when it cannot
    rm -f "$work/$1.exe" "$work/$1.said"
    if ! "$frog" build --native --quiet --entry main ${more[@]+"${more[@]}"} -o "$work/$1.exe" "$work/$1.flet" > "$work/$1.log" 2>&1; then
        case_is "$1" 1 "$(head -n 3 "$work/$1.log")"
        return 1
    fi
    "$work/$1.exe" 2>&1 | tr -d '\r' > "$work/$1.said"
}

prints() {
    # prints <name>: the program prints $work/<name>.expected
    said_by "$1" || return
    if cmp -s "$work/$1.said" "$work/$1.expected"; then
        case_is "$1" 0
    else
        case_is "$1" 1 "$(diff "$work/$1.expected" "$work/$1.said" | head -n 6)"
    fi
}

peak_of() {
    # peak_of <program>: prints the most memory it held, in MB; what it prints goes to $work/said
    if [ -n "${WINDIR:-}" ]; then
        powershell -NoProfile -Command "\$i = New-Object Diagnostics.ProcessStartInfo '$(cygpath -w "$1")'; \$i.UseShellExecute = \$false; \$i.RedirectStandardOutput = \$true; \$p = [Diagnostics.Process]::Start(\$i); \$null = \$p.Handle; \$most = 0; while (-not \$p.WaitForExit(20)) { \$p.Refresh(); try { \$most = [Math]::Max(\$most, \$p.PeakWorkingSet64) } catch {} }; [IO.File]::WriteAllText('$(cygpath -w "$work/said")', \$p.StandardOutput.ReadToEnd()); [int](\$most / 1MB)" | tr -d '\r'
    elif [ "$(uname)" = Darwin ]; then
        /usr/bin/time -l "$1" > "$work/said" 2> "$work/peak"
        echo $(( $(awk '/maximum resident set size/ { print $1 }' "$work/peak") / 1048576 ))
    else
        /usr/bin/time -f %M -o "$work/peak" "$1" > "$work/said"
        echo $(( $(tail -n 1 "$work/peak") / 1024 ))
    fi
}

cat > "$work/reads.flet" <<'END'
include std.json as json;
fun raw(bytes: List<UInt8>): String { return fromUtf8(bytes); }
fun show(j: Json): String {
    if (j.isNull) { return "null"; }
    if (j.isNumber) { return "${j.text}|${j.int}|${j.float}"; }
    if (j.isString) {
        try { return "${json.quote(j.text)}|${j.length}"; } catch (e) { return "${e.code} ${e.message}"; }
    }
    if (j.isArray) {
        List<String> parts = [];
        for (item in j.items()) { parts.add(show(item)); }
        return "${j.length}[${parts.join(", ")}]";
    }
    if (j.isObject) {
        try {
            List<String> parts = [];
            for (key in j.keys()) {
                Json? member = j.get(key);
                parts.add("${key}: ${if (member == null) "gone" else show(member)}");
            }
            return "${j.length}{${parts.join(", ")}}";
        } catch (e) { return "${e.code} ${e.message}"; }
    }
    return if (j.bool) "true" else "false";
}
fun read(input: String) {
    String line = "[${json.quote(input)}] ";
    try {
        line = line + show(json.parse(input));
        if (json.tryParse(input) == null) { line = line + " BUT tryParse IS null"; }
    } catch (e) {
        line = line + e.code + " " + e.message.replace("\n", "\\n");
        if (e.code == "FLET3303" && json.tryParse(input) != null) { line = line + " BUT tryParse IS NOT null"; }
    }
    print(line.replace(raw([239, 187, 191]), "<BOM>").replace(raw([194, 160]), "<NBSP>").replace(raw([127]), "<DEL>"));
}
fun main() {
    String pair = "😀";
    for (input in [
        // Scalars, and what is around them.
        "0", "-0", "-0.0", "7", "-12", "1.50", "0.1", "1e3", "1E+2", "25e-1", "-0e5", "true", "false", "null", " \t\r\n null \n",
        "9223372036854775807", "-9223372036854775808", "9223372036854775808", "-9223372036854775809", "9007199254740993",
        "9223372036854775807.0", "9199999999999999999.5", "-9.1e18", "123456789012345678901234567890", "1e400", "-1e400",
        "1e-400", "5e-324", "2.4703282292062328e-324", "1.7976931348623157e308", "1.7976931348623159e308",
        "1e99999999999", "0e99999999999", "0.30000000000000004", "2.99999999999999999999",
        // Strings.
        "\"\"", "\"a b\"", "\"é€😀\"", "\"\\u0041\\u00e9\\u20AC\\ud83d\\ude00\"", "\"\\\"\\\\\\/\\b\\f\\n\\r\\t\"", "\"\\u0000\"",
        "\"\\ud800\"", "\"\\ud800x\"", "\"\\udc00\"", "\"\\ud800\\u0041\"", "\"\\ud800\\ud800\"", "\"\\uD83D\\n\"",
        // Arrays and objects: the text's order, a name twice, names with escapes.
        "[]", "[ ]", "{}", "[[],{},[{}]]", "[1,\"a\",true,null,[2,[3]],{\"b\":4},5]", "{\"b\":1,\"a\":2,\"c\":{\"b\":[]}}",
        "{\"a\":1,\"b\":2,\"a\":3}", "{\"a\":1,\"\\u0061\":2,\"\\u0062\":3,\"b\":4}", "{\"\":1,\" \":2}", "{\"é\":1,\"\\u00e9\":2,\"€\":3}",
        "{\"\\ud800\":1}", "{\"a\":1,\"b\":2,\"c\":3,\"d\":4,\"e\":5,\"f\":6,\"g\":7,\"h\":8,\"i\":9,\"a\":10,\"\\u0062\":11}",
        "{\"k\":{\"k\":{\"k\":[{\"k\":1}]}}}", " [ 1 , 2 ] ", "{ \"a\" : 1 , \"b\" : [ ] }",
        // Not JSON: nothing, too much, not enough.
        "", " ", "\n\n  ", "1 2", "1\n 2", "[] []", "{}}", "[]]", "nullx", "\"a\"b", "[", "{", "[1", "[1,", "[1, ", "[1,\n", "{\"a\"", "{\"a\":", "{\"a\":1",
        "{\"a\":1,", "{\"a\" ", "[[1]", "[1]\n]",
        // The wrong character.
        "]", "}", ",", ":", "x", "'a'", "é", "€", pair, "[é]", "[1 2]", "[1;2]", "[1,]", "[1, ]", "[,1]", "[1,,2]", "{\"a\":1,}", "{\"a\":1 , }",
        "{,}", "{a:1}", "{'a':1}", "{1:2}", "{\"a\"1}", "{\"a\" 1}", "{\"a\":}", "{\"a\":1 \"b\":2}", "{\"a\":1:2}", "{\"a\":1]", "[1}", "[}", "{]",
        "\n\n [1,\n\t\"é\", x]", "[\"é😀\", x]",
        // Literals.
        "tru", "t", "trux", "True", "TRUE", "nul", "nulls", "none", "fals", "falze", "undefined", "NaN", "Infinity", "-Infinity", "[tru]", "[nule, 1]",
        // Numbers.
        "+1", "-", "--1", "-a", "01", "-01", "00", "1.", "1.e1", ".5", "1.5.2", "1e", "1e+", "1ex", "1e1.5", "1a", "1.5a", "0x10", "1_000", "1,5", "[1.", "[-]",
        "[1e", "[01]", "[1.x]", "1/",
        // Strings that do not end, or hold what must be escaped.
        "\"", "\"a", "\"a\\", "\"a\\\"", "\"\\x\"", "\"\\é\"", "\"\\U0041\"", "\"\\u12\"", "\"\\u12", "\"\\u12g4\"", "\"\\u", "\"a\tb\"", "\"a\nb\"", "\"\\\n\"",
        "[\"é\n\"]", "{\"a\nb\":1}",
        // Comments, a byte order mark, other spaces, a NUL.
        "//a\n1", "1//a", "[1/*a*/]", "[/", "{/", "{\"a\":/", "[1,/", "{\"a\":1,/", "/", raw([239, 187, 191]) + "1", raw([194, 160]) + "1", "1" + raw([0]), raw([0]),
        raw([11]) + "1", "\"a" + raw([0]) + "\"", "\"" + raw([127]) + "\"",
        // Half of a pair in the text itself.
        "\"" + pair.substring(0, 1) + "\"", "[" + pair.substring(1, 1) + "]"
    ]) { read(input); }
}
END
cat > "$work/reads.expected" <<'SAID'
["0"] 0|0|0
["-0"] -0|0|-0
["-0.0"] -0.0|0|-0
["7"] 7|7|7
["-12"] -12|-12|-12
["1.50"] 1.50|1|1.5
["0.1"] 0.1|0|0.1
["1e3"] 1e3|1000|1000
["1E+2"] 1E+2|100|100
["25e-1"] 25e-1|2|2.5
["-0e5"] -0e5|0|-0
["true"] true
["false"] false
["null"] null
[" \t\r\n null \n"] null
["9223372036854775807"] 9223372036854775807|9223372036854775807|9.223372036854776E+18
["-9223372036854775808"] -9223372036854775808|-9223372036854775808|-9.223372036854776E+18
["9223372036854775808"] 9223372036854775808|0|9.223372036854776E+18
["-9223372036854775809"] -9223372036854775809|0|-9.223372036854776E+18
["9007199254740993"] 9007199254740993|9007199254740993|9007199254740992
["9223372036854775807.0"] 9223372036854775807.0|0|9.223372036854776E+18
["9199999999999999999.5"] 9199999999999999999.5|0|9.2E+18
["-9.1e18"] -9.1e18|-9100000000000000000|-9.1E+18
["123456789012345678901234567890"] 123456789012345678901234567890|0|1.2345678901234568E+29
["1e400"] 1e400|0|Infinity
["-1e400"] -1e400|0|-Infinity
["1e-400"] 1e-400|0|0
["5e-324"] 5e-324|0|5E-324
["2.4703282292062328e-324"] 2.4703282292062328e-324|0|5E-324
["1.7976931348623157e308"] 1.7976931348623157e308|0|1.7976931348623157E+308
["1.7976931348623159e308"] 1.7976931348623159e308|0|Infinity
["1e99999999999"] 1e99999999999|0|Infinity
["0e99999999999"] 0e99999999999|0|0
["0.30000000000000004"] 0.30000000000000004|0|0.30000000000000004
["2.99999999999999999999"] 2.99999999999999999999|3|3
["\"\""] ""|0
["\"a b\""] "a b"|3
["\"é€😀\""] "é€😀"|4
["\"\\u0041\\u00e9\\u20AC\\ud83d\\ude00\""] "Aé€😀"|5
["\"\\\"\\\\\\/\\b\\f\\n\\r\\t\""] "\"\\/\b\f\n\r\t"|8
["\"\\u0000\""] "\u0000"|1
["\"\\ud800\""] FLET3001 Native function 'std.json.$Json.text' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
["\"\\ud800x\""] FLET3001 Native function 'std.json.$Json.text' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
["\"\\udc00\""] FLET3001 Native function 'std.json.$Json.text' failed: Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0xDC00'.
["\"\\ud800\\u0041\""] FLET3001 Native function 'std.json.$Json.text' failed: Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x41'.
["\"\\ud800\\ud800\""] FLET3001 Native function 'std.json.$Json.text' failed: Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0xD800'.
["\"\\uD83D\\n\""] FLET3001 Native function 'std.json.$Json.text' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
["[]"] 0[]
["[ ]"] 0[]
["{}"] 0{}
["[[],{},[{}]]"] 3[0[], 0{}, 1[0{}]]
["[1,\"a\",true,null,[2,[3]],{\"b\":4},5]"] 7[1|1|1, "a"|1, true, null, 2[2|2|2, 1[3|3|3]], 1{b: 4|4|4}, 5|5|5]
["{\"b\":1,\"a\":2,\"c\":{\"b\":[]}}"] 3{b: 1|1|1, a: 2|2|2, c: 1{b: 0[]}}
["{\"a\":1,\"b\":2,\"a\":3}"] 2{a: 3|3|3, b: 2|2|2}
["{\"a\":1,\"\\u0061\":2,\"\\u0062\":3,\"b\":4}"] 2{a: 2|2|2, b: 4|4|4}
["{\"\":1,\" \":2}"] 2{: 1|1|1,  : 2|2|2}
["{\"é\":1,\"\\u00e9\":2,\"€\":3}"] 2{é: 2|2|2, €: 3|3|3}
["{\"\\ud800\":1}"] FLET3001 Native function 'std.json.$Json.keys' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
["{\"a\":1,\"b\":2,\"c\":3,\"d\":4,\"e\":5,\"f\":6,\"g\":7,\"h\":8,\"i\":9,\"a\":10,\"\\u0062\":11}"] 9{a: 10|10|10, b: 11|11|11, c: 3|3|3, d: 4|4|4, e: 5|5|5, f: 6|6|6, g: 7|7|7, h: 8|8|8, i: 9|9|9}
["{\"k\":{\"k\":{\"k\":[{\"k\":1}]}}}"] 1{k: 1{k: 1{k: 1[1{k: 1|1|1}]}}}
[" [ 1 , 2 ] "] 2[1|1|1, 2|2|2]
["{ \"a\" : 1 , \"b\" : [ ] }"] 2{a: 1|1|1, b: 0[]}
[""] FLET3303 Not JSON: The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true. LineNumber: 0 | BytePositionInLine: 0.
[" "] FLET3303 Not JSON: The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true. LineNumber: 0 | BytePositionInLine: 1.
["\n\n  "] FLET3303 Not JSON: The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true. LineNumber: 2 | BytePositionInLine: 2.
["1 2"] FLET3303 Not JSON: '2' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 2.
["1\n 2"] FLET3303 Not JSON: '2' is invalid after a single JSON value. Expected end of data. LineNumber: 1 | BytePositionInLine: 1.
["[] []"] FLET3303 Not JSON: '[' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 3.
["{}}"] FLET3303 Not JSON: '}' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 2.
["[]]"] FLET3303 Not JSON: ']' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 2.
["nullx"] FLET3303 Not JSON: 'x' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 4.
["\"a\"b"] FLET3303 Not JSON: 'b' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 3.
["["] FLET3303 Not JSON: Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. LineNumber: 0 | BytePositionInLine: 1.
["{"] FLET3303 Not JSON: Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. LineNumber: 0 | BytePositionInLine: 1.
["[1"] FLET3303 Not JSON: '1' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 2.
["[1,"] FLET3303 Not JSON: Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 2.
["[1, "] FLET3303 Not JSON: Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 4.
["[1,\n"] FLET3303 Not JSON: Expected start of a property name or value, but instead reached end of data. LineNumber: 1 | BytePositionInLine: 0.
["{\"a\""] FLET3303 Not JSON: Expected a value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 4.
["{\"a\":"] FLET3303 Not JSON: Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. LineNumber: 0 | BytePositionInLine: 5.
["{\"a\":1"] FLET3303 Not JSON: '1' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 6.
["{\"a\":1,"] FLET3303 Not JSON: Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 6.
["{\"a\" "] FLET3303 Not JSON: Expected a value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 5.
["[[1]"] FLET3303 Not JSON: Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. LineNumber: 0 | BytePositionInLine: 4.
["[1]\n]"] FLET3303 Not JSON: ']' is invalid after a single JSON value. Expected end of data. LineNumber: 1 | BytePositionInLine: 0.
["]"] FLET3303 Not JSON: ']' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["}"] FLET3303 Not JSON: '}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
[","] FLET3303 Not JSON: ',' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
[":"] FLET3303 Not JSON: ':' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["x"] FLET3303 Not JSON: 'x' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["'a'"] FLET3303 Not JSON: ''' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["é"] FLET3303 Not JSON: '0xC3' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["€"] FLET3303 Not JSON: '0xE2' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["😀"] FLET3303 Not JSON: '0xF0' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["[é]"] FLET3303 Not JSON: '0xC3' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 1.
["[1 2]"] FLET3303 Not JSON: '2' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 3.
["[1;2]"] FLET3303 Not JSON: ';' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 2.
["[1,]"] FLET3303 Not JSON: The JSON array contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 3.
["[1, ]"] FLET3303 Not JSON: The JSON array contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 4.
["[,1]"] FLET3303 Not JSON: ',' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 1.
["[1,,2]"] FLET3303 Not JSON: ',' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 3.
["{\"a\":1,}"] FLET3303 Not JSON: The JSON object contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 7.
["{\"a\":1 , }"] FLET3303 Not JSON: The JSON object contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 9.
["{,}"] FLET3303 Not JSON: ',' is an invalid start of a property name. Expected a '"'. LineNumber: 0 | BytePositionInLine: 1.
["{a:1}"] FLET3303 Not JSON: 'a' is an invalid start of a property name. Expected a '"'. LineNumber: 0 | BytePositionInLine: 1.
["{'a':1}"] FLET3303 Not JSON: ''' is an invalid start of a property name. Expected a '"'. LineNumber: 0 | BytePositionInLine: 1.
["{1:2}"] FLET3303 Not JSON: '1' is an invalid start of a property name. Expected a '"'. LineNumber: 0 | BytePositionInLine: 1.
["{\"a\"1}"] FLET3303 Not JSON: '1' is invalid after a property name. Expected a ':'. LineNumber: 0 | BytePositionInLine: 4.
["{\"a\" 1}"] FLET3303 Not JSON: '1' is invalid after a property name. Expected a ':'. LineNumber: 0 | BytePositionInLine: 5.
["{\"a\":}"] FLET3303 Not JSON: '}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 5.
["{\"a\":1 \"b\":2}"] FLET3303 Not JSON: '"' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 7.
["{\"a\":1:2}"] FLET3303 Not JSON: ':' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 6.
["{\"a\":1]"] FLET3303 Not JSON: ']' is invalid without a matching open. LineNumber: 0 | BytePositionInLine: 6.
["[1}"] FLET3303 Not JSON: '}' is invalid without a matching open. LineNumber: 0 | BytePositionInLine: 2.
["[}"] FLET3303 Not JSON: '}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 1.
["{]"] FLET3303 Not JSON: ']' is an invalid start of a property name. Expected a '"'. LineNumber: 0 | BytePositionInLine: 1.
["\n\n [1,\n\t\"é\", x]"] FLET3303 Not JSON: 'x' is an invalid start of a value. LineNumber: 3 | BytePositionInLine: 7.
["[\"é😀\", x]"] FLET3303 Not JSON: 'x' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 11.
["tru"] FLET3303 Not JSON: 'tru' is an invalid JSON literal. Expected the literal 'true'. LineNumber: 0 | BytePositionInLine: 3.
["t"] FLET3303 Not JSON: 't' is an invalid JSON literal. Expected the literal 'true'. LineNumber: 0 | BytePositionInLine: 1.
["trux"] FLET3303 Not JSON: 'trux' is an invalid JSON literal. Expected the literal 'true'. LineNumber: 0 | BytePositionInLine: 3.
["True"] FLET3303 Not JSON: 'T' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["TRUE"] FLET3303 Not JSON: 'T' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["nul"] FLET3303 Not JSON: 'nul' is an invalid JSON literal. Expected the literal 'null'. LineNumber: 0 | BytePositionInLine: 3.
["nulls"] FLET3303 Not JSON: 's' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 4.
["none"] FLET3303 Not JSON: 'none' is an invalid JSON literal. Expected the literal 'null'. LineNumber: 0 | BytePositionInLine: 1.
["fals"] FLET3303 Not JSON: 'fals' is an invalid JSON literal. Expected the literal 'false'. LineNumber: 0 | BytePositionInLine: 4.
["falze"] FLET3303 Not JSON: 'falze' is an invalid JSON literal. Expected the literal 'false'. LineNumber: 0 | BytePositionInLine: 3.
["undefined"] FLET3303 Not JSON: 'u' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["NaN"] FLET3303 Not JSON: 'N' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["Infinity"] FLET3303 Not JSON: 'I' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["-Infinity"] FLET3303 Not JSON: 'I' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 1.
["[tru]"] FLET3303 Not JSON: 'tru]' is an invalid JSON literal. Expected the literal 'true'. LineNumber: 0 | BytePositionInLine: 4.
["[nule, 1]"] FLET3303 Not JSON: 'nule, 1]' is an invalid JSON literal. Expected the literal 'null'. LineNumber: 0 | BytePositionInLine: 4.
["+1"] FLET3303 Not JSON: '+' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["-"] FLET3303 Not JSON: Expected a digit ('0'-'9'), but instead reached end of data. LineNumber: 0 | BytePositionInLine: 1.
["--1"] FLET3303 Not JSON: '-' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 1.
["-a"] FLET3303 Not JSON: 'a' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 1.
["01"] FLET3303 Not JSON: Invalid leading zero before '1'. LineNumber: 0 | BytePositionInLine: 1.
["-01"] FLET3303 Not JSON: Invalid leading zero before '1'. LineNumber: 0 | BytePositionInLine: 2.
["00"] FLET3303 Not JSON: Invalid leading zero before '0'. LineNumber: 0 | BytePositionInLine: 1.
["1."] FLET3303 Not JSON: Expected a digit ('0'-'9'), but instead reached end of data. LineNumber: 0 | BytePositionInLine: 2.
["1.e1"] FLET3303 Not JSON: 'e' is invalid within a number, immediately after a decimal point ('.'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 2.
[".5"] FLET3303 Not JSON: '.' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["1.5.2"] FLET3303 Not JSON: '.' is an invalid end of a number. Expected 'E' or 'e'. LineNumber: 0 | BytePositionInLine: 3.
["1e"] FLET3303 Not JSON: Expected a digit ('0'-'9'), but instead reached end of data. LineNumber: 0 | BytePositionInLine: 2.
["1e+"] FLET3303 Not JSON: Expected a digit ('0'-'9'), but instead reached end of data. LineNumber: 0 | BytePositionInLine: 3.
["1ex"] FLET3303 Not JSON: 'x' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 2.
["1e1.5"] FLET3303 Not JSON: '.' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 3.
["1a"] FLET3303 Not JSON: 'a' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 1.
["1.5a"] FLET3303 Not JSON: 'a' is an invalid end of a number. Expected 'E' or 'e'. LineNumber: 0 | BytePositionInLine: 3.
["0x10"] FLET3303 Not JSON: 'x' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 1.
["1_000"] FLET3303 Not JSON: '_' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 1.
["1,5"] FLET3303 Not JSON: ',' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 1.
["[1."] FLET3303 Not JSON: Expected a digit ('0'-'9'), but instead reached end of data. LineNumber: 0 | BytePositionInLine: 3.
["[-]"] FLET3303 Not JSON: ']' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 2.
["[1e"] FLET3303 Not JSON: Expected a digit ('0'-'9'), but instead reached end of data. LineNumber: 0 | BytePositionInLine: 3.
["[01]"] FLET3303 Not JSON: Invalid leading zero before '1'. LineNumber: 0 | BytePositionInLine: 2.
["[1.x]"] FLET3303 Not JSON: 'x' is invalid within a number, immediately after a decimal point ('.'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 3.
["1/"] FLET3303 Not JSON: '/' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 1.
["\""] FLET3303 Not JSON: Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 1.
["\"a"] FLET3303 Not JSON: Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 2.
["\"a\\"] FLET3303 Not JSON: Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 3.
["\"a\\\""] FLET3303 Not JSON: Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 4.
["\"\\x\""] FLET3303 Not JSON: 'x' is an invalid escapable character within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["\"\\é\""] FLET3303 Not JSON: '0xC3' is an invalid escapable character within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["\"\\U0041\""] FLET3303 Not JSON: 'U' is an invalid escapable character within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["\"\\u12\""] FLET3303 Not JSON: '"' is not a hex digit following '\u' within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 5.
["\"\\u12"] FLET3303 Not JSON: Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 5.
["\"\\u12g4\""] FLET3303 Not JSON: 'g' is not a hex digit following '\u' within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 5.
["\"\\u"] FLET3303 Not JSON: Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 3.
["\"a\tb\""] FLET3303 Not JSON: '0x09' is invalid within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["\"a\nb\""] FLET3303 Not JSON: '0x0A' is invalid within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["\"\\\n\""] FLET3303 Not JSON: '0x0A' is an invalid escapable character within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["[\"é\n\"]"] FLET3303 Not JSON: '0x0A' is invalid within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 4.
["{\"a\nb\":1}"] FLET3303 Not JSON: '0x0A' is invalid within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 3.
["//a\n1"] FLET3303 Not JSON: '/' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["1//a"] FLET3303 Not JSON: '/' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 1.
["[1/*a*/]"] FLET3303 Not JSON: '/' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 2.
["[/"] FLET3303 Not JSON: '/' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 1.
["{/"] FLET3303 Not JSON: '/' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 1.
["{\"a\":/"] FLET3303 Not JSON: '/' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 5.
["[1,/"] FLET3303 Not JSON: '/' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 3.
["{\"a\":1,/"] FLET3303 Not JSON: '/' is an invalid start of a property name. Expected a '"'. LineNumber: 0 | BytePositionInLine: 7.
["/"] FLET3303 Not JSON: '/' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["<BOM>1"] FLET3303 Not JSON: '0xEF' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["<NBSP>1"] FLET3303 Not JSON: '0xC2' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["1\u0000"] FLET3303 Not JSON: '0x00' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 1.
["\u0000"] FLET3303 Not JSON: '0x00' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["\u000b1"] FLET3303 Not JSON: '0x0B' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.
["\"a\u0000\""] FLET3303 Not JSON: '0x00' is invalid within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.
["\"<DEL>\""] "<DEL>"|1
["\"\ud83d\""] FLET3001 Native function 'std.json.parse' failed: Cannot transcode invalid UTF-16 string to UTF-8 JSON text.
["[\ude00]"] FLET3001 Native function 'std.json.parse' failed: Cannot transcode invalid UTF-16 string to UTF-8 JSON text.
SAID
if said_by reads; then
    number=0
    while IFS= read -r expected <&3; do
        number=$((number + 1))
        IFS= read -r said <&4 || said="(nothing)"
        [ "$said" = "$expected" ]
        case_is "reads $number" $? "expected $expected, printed $said"
    done 3< "$work/reads.expected" 4< "$work/reads.said"
    [ "$(wc -l < "$work/reads.said")" -eq "$number" ]
    case_is "reads and nothing else" $? "printed $(wc -l < "$work/reads.said") lines for $number texts"
fi

cat > "$work/members.flet" <<'END'
include std.json as json;
fun attempt(name: String, body: fun(): Any) {
    try { print("${name}: ${body()}"); } catch (e) { print("${name}! ${e.code} ${e.message}"); }
}
fun or(value: Json?): Any { if (value == null) { return "null"; }; return value; }
fun all(name: String, j: Json) {
    print("${name}: length ${j.length} text ${json.quote(j.text)} int ${j.int} float ${j.float} bool ${j.bool} keys ${j.keys()} items ${j.items().length}");
    print("  null ${j.isNull} string ${j.isString} number ${j.isNumber} array ${j.isArray} object ${j.isObject} has ${j.has("a")} get ${j.get("a") != null} at ${j.at(0) != null}");
}
fun main() {
    for (text in ["null", "true", "false", "12.5", "\"héllo\"", "[1,2]", "{\"a\":1,\"b\":2}", "[]", "{}"]) { all(text, json.parse(text)); }

    // What a program shows of one, and what makes two of them the same.
    Json root = json.parse("{\"list\":[10,20,[30],40],\"flat\":[1,2,3],\"name\":\"x\"}");
    print(root);
    print(typeOf(root));
    print(str([root, root]) + " " + str({"k": root}));
    Json? list = root.get("list");
    Json? again = root.get("list");
    print("${root == root} ${list == again} ${list == list} ${[root].contains(root)}");
    if (list != null) {
        for (index in [-1, 0, 1, 2, 3, 4, 9223372036854775807]) {
            Json? item = list.at(index);
            print("${index} ${if (item == null) "none" else "${item.text} ${item.length}"}");
        }
    }
    print(root.get("flat")?.at(2)?.int ?? -1);
    print(root.get("nope") == null);
    print(root.at(0) == null);

    // Held as an Any: the same members, found by their names, and failures that name them another way.
    Any any = root;
    print("${any is Json} ${any is String} ${any is Json?}");
    attempt("any length", fun(): Any { return any.length; });
    attempt("any get", fun(): Any { return or(any.get("name")); });
    attempt("any keys", fun(): Any { return any.keys(); });
    attempt("any isObject", fun(): Any { return any.isObject; });
    attempt("any isEmpty", fun(): Any { return any.isEmpty; });
    attempt("any trim", fun(): Any { return any.trim(); });
    attempt("any get 1", fun(): Any { return or(any.get(1)); });
    attempt("any get 2", fun(): Any { return or(any.get("a", 2)); });
    attempt("any as Json", fun(): Any { return (any as Json).length; });
    attempt("any as String", fun(): Any { return any as String; });
    Any number = 7;
    attempt("7 as Json", fun(): Any { return number as Json; });
    attempt("get 7", fun(): Any { return or(root.get(number)); });
    attempt("parse 7", fun(): Any { return json.parse(number); });
    attempt("quote 7", fun(): Any { return json.quote(number); });
    var seen = Set<Any>();
    seen.add(any); seen.add(root); seen.add(json.parse("1"));
    print(seen.length);

    // Half of a pair: when it is the name's or the text's turn to be read, and not before.
    Any broken = json.parse("[\"\\ud800\",{\"\\ud800\":1,\"abcdefgh\":2,\"b\":3},{\"a\":1,\"\\udc00\":2}]");
    Json text = broken.at(0);
    Json first = broken.at(1);
    Json last = broken.at(2);
    attempt("text", fun(): Any { return text.text; });
    attempt("length", fun(): Any { return text.length; });
    attempt("any text", fun(): Any { return broken.at(0).text; });
    attempt("keys", fun(): Any { return first.keys(); });
    attempt("names", fun(): Any { return first.length; });
    attempt("get abcdefgh", fun(): Any { return first.get("abcdefgh")?.int ?? -1; });
    attempt("get b", fun(): Any { return first.get("b")?.int ?? -1; });
    attempt("get empty", fun(): Any { return first.get("") == null; });
    attempt("has half", fun(): Any { return first.has("😀".substring(0, 1)); });
    attempt("last has a", fun(): Any { return last.has("a"); });
    attempt("last get a", fun(): Any { return last.get("a")?.int ?? -1; });

    // JSON.stringify's String.
    String pair = "😀";
    String high = pair.substring(0, 1);
    String low = pair.substring(1, 1);
    for (value in ["", "plain", "\"\\/", "\n\r\t", json.parse("\"\\b\\f\\u0000\\u001f\"").text, "é€😀", high, low, low + high, "a" + high + "b", high + low + high]) {
        print(json.quote(value));
    }
}
END
cat > "$work/members.expected" <<'SAID'
null: length 0 text "null" int 0 float 0 bool false keys [] items 0
  null true string false number false array false object false has false get false at false
true: length 0 text "true" int 0 float 0 bool true keys [] items 0
  null false string false number false array false object false has false get false at false
false: length 0 text "false" int 0 float 0 bool false keys [] items 0
  null false string false number false array false object false has false get false at false
12.5: length 0 text "12.5" int 12 float 12.5 bool false keys [] items 0
  null false string false number true array false object false has false get false at false
"héllo": length 5 text "héllo" int 0 float 0 bool false keys [] items 0
  null false string true number false array false object false has false get false at false
[1,2]: length 2 text "" int 0 float 0 bool false keys [] items 2
  null false string false number false array true object false has false get false at true
{"a":1,"b":2}: length 2 text "" int 0 float 0 bool false keys [a, b] items 0
  null false string false number false array false object true has true get true at false
[]: length 0 text "" int 0 float 0 bool false keys [] items 0
  null false string false number false array true object false has false get false at false
{}: length 0 text "" int 0 float 0 bool false keys [] items 0
  null false string false number false array false object true has false get false at false
<Json #14>
Json
[<Json #14>, <Json #14>] {k: <Json #14>}
true false true true
-1 none
0 10 0
1 20 0
2  1
3 40 0
4 none
9223372036854775807 none
3
true
true
true false true
any length: 3
any get: <Json #23>
any keys: [list, flat, name]
any isObject: true
any isEmpty! FLET3004 Type 'Json' has no property 'isEmpty'.
any trim! FLET3004 Type 'Json' has no method 'trim'.
any get 1! FLET3001 Native member 'std.json.Json.get' failed: Expected String, found Integer.
any get 2! FLET9015 Native member 'std.json.Json.get' received an invalid argument count.
any as Json: 3
any as String! FLET2012 Cannot cast a 'Json' to 'String'.
7 as Json! FLET2012 Cannot cast an 'Int' to 'Json'.
get 7! FLET3001 Native function 'std.json.$Json.get' failed: Expected String, found Integer.
parse 7! FLET3001 Native function 'std.json.parse' failed: Expected String, found Integer.
quote 7! FLET3001 Native function 'std.json.quote' failed: Expected String, found Integer.
2
text! FLET3001 Native function 'std.json.$Json.text' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
length! FLET3001 Native function 'std.json.$Json.length' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
any text! FLET3001 Native member 'std.json.Json.text' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
keys! FLET3001 Native function 'std.json.$Json.keys' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
names! FLET3001 Native function 'std.json.$Json.length' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
get abcdefgh: 2
get b! FLET3001 Native function 'std.json.$Json.get' failed: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.
get empty: true
has half: false
last has a: true
last get a! FLET3001 Native function 'std.json.$Json.get' failed: Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0xDC00'.
""
"plain"
"\"\\/"
"\n\r\t"
"\b\f\u0000\u001f"
"é€😀"
"\ud83d"
"\ude00"
"\ude00\ud83d"
"a\ud83db"
"😀\ud83d"
SAID
prints members

cat > "$work/types.flet" <<'END'
include std.json as json;
record Item { name: String, price: Float, tags: List<String>, note: String? }
record Order { id: Int, items: List<Item>, paid: Bool, extra: Map<String, Int>, raw: Json?, parent: Order? }
fun read(text: String) {
    try {
        Order order = json.decode<Order>(text);
        String written = json.encode<Order>(order);
        print(written);
        if (json.encode<Order>(json.decode<Order>(written)) != written) { print("NOT THE SAME AGAIN"); }
    } catch (e) { print("${e.code} ${e.message}"); }
}
fun main() {
    read("{\"id\":1,\"items\":[{\"name\":\"a\\n\",\"price\":7,\"tags\":[\"x\",\"é\"],\"note\":null}],\"paid\":true,\"extra\":{\"k\":2,\"k\":3},\"raw\":[1.50, {\"z\" : 1e400}],\"parent\":null}");
    read("{\"id\":-9223372036854775808,\"items\":[],\"paid\":false,\"extra\":{},\"parent\":{\"id\":2,\"items\":[],\"paid\":true,\"extra\":{}},\"more\":1}");
    read("{\"id\":1.5,\"items\":[],\"paid\":true,\"extra\":{}}");
    read("{\"id\":9223372036854775808,\"items\":[],\"paid\":true,\"extra\":{}}");
    read("{\"id\":1,\"items\":[{\"name\":\"a\",\"price\":\"7\",\"tags\":[]}],\"paid\":true,\"extra\":{}}");
    read("{\"id\":1,\"items\":[],\"extra\":{}}");
    read("{\"id\":1,\"items\":[],\"paid\":true,\"extra\":{\"a b\":\"1\"}}");
    read("[]");
    read("{\"id\":1,");
    print(json.encode<List<Float?>>([1.0, 0.1, null, 100000000000000000000.0, -0.0]));
    print(json.encode<Map<String, List<Int>>>({"b": [1, 2], "a\"": [3]}));
    print(json.decode<List<Int?>>("[1,null,3]"));
    print(json.encode("a\"b"));
    print(json.encode<Json>(json.parse("{\"b\" : [ 1 , 2 ], \"a\":\"\\u00e9\", \"b\":null}")));
    // A text that holds a NUL, as UTF-8.
    String nul = json.parse("\"a\\u0000é\"").text;
    print("${toUtf8(nul)} ${nul.utf8Length} ${nul.length}");
}
END
cat > "$work/types.expected" <<'SAID'
{"id":1,"items":[{"name":"a\n","price":7,"tags":["x","é"],"note":null}],"paid":true,"extra":{"k":3},"raw":[1.50,{"z":1e400}],"parent":null}
{"id":-9223372036854775808,"items":[],"paid":false,"extra":{},"raw":null,"parent":{"id":2,"items":[],"paid":true,"extra":{},"raw":null,"parent":null}}
FLET2010 json.decode: at $.id: expected an Int, found the number 1.5.
FLET2010 json.decode: at $.id: expected an Int, found the number 9223372036854775808.
FLET2010 json.decode: at $.items[0].price: expected a Float, found a String.
FLET2010 json.decode: $.paid is missing (expected a Bool).
FLET2010 json.decode: at $.extra["a b"]: expected an Int, found a String.
FLET2010 json.decode: at $: expected an object (Order), found an array.
FLET3303 Not JSON: Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 7.
[1,0.1,null,1E+20,-0]
{"b":[1,2],"a\"":[3]}
[1, null, 3]
"a\"b"
{"b":null,"a":"é"}
[97, 0, 195, 169] 4 3
SAID
prints types

cat > "$work/limits.flet" <<'END'
include std.json as json;
fun said(text: String): String {
    try { return "${json.parse(text).length}"; } catch (e) {
        return "${if (json.tryParse(text) == null) "null, " else "NOT null, "}${e.code} ${e.message}";
    }
}
/// `part` written `count` times.
fun times(part: String, count: Int): String {
    String made = "";
    String unit = part;
    var left = count;
    while (left > 0) {
        if (left % 2 == 1) { made = made + unit; }
        left = left / 2;
        if (left > 0) { unit = unit + unit; }
    }
    return made;
}
fun main() {
    print(said(times("[", 256) + times("]", 256)));
    print(said(times("[", 257) + times("]", 257)));
    print(said(times("{\"a\":", 255) + "{}" + times("}", 255)));
    print(said(times("{\"a\":", 256) + "{}" + times("}", 256)));
    print(said(times("[", 256) + "1"));
    print(said("[" + times("0,", 999998) + "0]"));
    print(said("[" + times("0,", 999999) + "0]"));
    print(said("[" + times("0,", 1200000) + "0"));
    print(said("[" + times("{\"a\":{}},", 499999) + "0]"));
    print(said("[" + times("{\"a\":{}},", 500000) + "0}"));
    print(said("\"" + times("a", 33554430) + "\""));
    print(said("\"" + times("a", 33554431) + "\""));
    print(said("\"" + times("é", 16777215) + "\""));
    print(said("\"" + times("é", 16777216) + "\""));
    print(said("\"" + times("€", 11184811) + "\""));

    // An element far in, past values of every size, and an object of many names.
    Json mixed = json.parse("[" + times("[1,{\"b\":2}],", 5000) + "\"end\"]");
    print("${mixed.length} ${mixed.at(5000)?.text ?? "none"} ${mixed.at(4999)?.at(1)?.get("b")?.int ?? -1}");
    List<String> members = [];
    for (index in 0..20000) { members.add("\"k${index % 15000}\":${index}"); }
    Json wide = json.parse("{" + members.join(",") + "}");
    print("${wide.length} ${wide.keys().length} ${wide.keys()[14999]} ${wide.get("k7")?.int ?? -1} ${wide.get("k14999")?.int ?? -1}");
}
END
cat > "$work/limits.expected" <<'SAID'
1
null, FLET3303 Not JSON: The maximum configured depth of 256 has been exceeded. Cannot read next JSON array. LineNumber: 0 | BytePositionInLine: 256.
1
null, FLET3303 Not JSON: The maximum configured depth of 256 has been exceeded. Cannot read next JSON object. LineNumber: 0 | BytePositionInLine: 1280.
null, FLET3303 Not JSON: '1' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 257.
999999
null, FLET3303 The JSON text holds more than 1000000 values.
null, FLET3303 Not JSON: '0' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 2400002.
500000
null, FLET3303 Not JSON: '}' is invalid without a matching open. LineNumber: 0 | BytePositionInLine: 4500002.
33554430
null, FLET3303 The JSON text is longer than 33554432 bytes.
16777215
null, FLET3303 The JSON text is longer than 33554432 bytes.
null, FLET3303 The JSON text is longer than 33554432 bytes.
5001 end 2
15000 15000 k14999 15007 14999
SAID
prints limits

cat > "$work/crossing.flet" <<'END'
include std.json as json;
fun make(): Any { return json.parse("[1]"); }
fun hold(): List<Any> { return [1, json.parse("[1,2]")]; }
fun take(value: Any): String { return str(value); }
fun count(text: String): Int {
    var total = 0;
    for (round in 0..200) { for (item in json.parse(text).items()) { total += item.int; } }
    return total;
}
fun main() {
    Any one = json.parse("[7]");
    try { var worker = Worker.spawn(make); print(worker.joinBlocking()); } catch (e) { print("${e.code} ${e.message}"); }
    try { var worker = Worker.spawn(hold); print(worker.joinBlocking()); } catch (e) { print("${e.code} ${e.message}"); }
    try { var worker = Worker.spawn(take, one); print(worker.joinBlocking()); } catch (e) { print("${e.code} ${e.message}"); }
    var channel = WorkerChannel<Any>(4);
    try { channel.sendBlocking(one); print("sent"); } catch (e) { print("${e.code} ${e.message}"); }
    // The text crosses, and each worker reads its own document.
    List<Worker<Int>> workers = [];
    for (index in 0..4) { workers.add(Worker.spawn(count, "[1,2,${index}]")); }
    var total = 0;
    for (worker in workers) { total += worker.joinBlocking(); }
    print(total);
}
END
cat > "$work/crossing.expected" <<'SAID'
FLET2040 The worker returned the native object 'Json', which cannot cross back to the runtime that joins it.
FLET2040 The worker returned the native object 'Json', which cannot cross back to the runtime that joins it.
FLET2040 Argument 1 of Worker.spawn is the native object 'Json', which cannot cross to a worker: give it up with 'move', or pass an immutable value (a record, a PersistentList).
FLET2040 The value sent on a WorkerChannel is the native object 'Json', which cannot cross to another worker: give it up with 'move', or send an immutable value (a record, a PersistentList).
3600
SAID
prints crossing

cat > "$work/kinds.flet" <<'END'
include std.json as json;
record Row { n: Int }
class Thing { var n: Int = 1; }
struct Point { var x: Int = 0; }
enum Kind { A, B(Int) }
fun one(): Int { return 1; }
async fun later(): Int { return 1; }
fun said(body: fun(): Any?): String {
    try { return "${body()}"; } catch (e) { return "${e.code} ${e.message}"; }
}
fun main() {
    Json j = json.parse("{\"a\":[1]}");
    Any any = j;
    Any lambda = fun(): Int { return 1; };
    Any thrown = 1;
    try { json.parse("["); } catch (e) { thrown = e; }
    List<Any> values = [true, 1, 1.5, "a", [1], { "a": 1 }, Set<Int>(), Deque<Int>(), PriorityQueue<Int>(), PersistentList<Int>([1]),
        SortedSet<Int>(), SortedMap<Int, Int>(), Row(n: 1), Thing(), Point(), Kind.A,
        Kind.B(1), lambda, thrown, j, later(), Worker.spawn(one), WorkerChannel<Int>(1)];
    for (value in values) {
        print("${typeOf(value)}: ${said(fun(): Any? { return json.quote(value); })} | ${said(fun(): Any? { return any.at(value); })}");
    }
}
END
cat > "$work/kinds.expected" <<'SAID'
Bool: FLET3001 Native function 'std.json.quote' failed: Expected String, found Bool. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Bool.
Int: FLET3001 Native function 'std.json.quote' failed: Expected String, found Integer. | null
Float: FLET3001 Native function 'std.json.quote' failed: Expected String, found Float. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Float.
String: "a" | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found String.
List: FLET3001 Native function 'std.json.quote' failed: Expected String, found List. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found List.
Map: FLET3001 Native function 'std.json.quote' failed: Expected String, found Map. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Map.
Set: FLET3001 Native function 'std.json.quote' failed: Expected String, found Set. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Set.
Deque: FLET3001 Native function 'std.json.quote' failed: Expected String, found Deque. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Deque.
PriorityQueue: FLET3001 Native function 'std.json.quote' failed: Expected String, found PriorityQueue. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found PriorityQueue.
PersistentList: FLET3001 Native function 'std.json.quote' failed: Expected String, found PersistentList. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found PersistentList.
SortedSet: FLET3001 Native function 'std.json.quote' failed: Expected String, found SortedSet. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found SortedSet.
SortedMap: FLET3001 Native function 'std.json.quote' failed: Expected String, found SortedMap. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found SortedMap.
Row: FLET3001 Native function 'std.json.quote' failed: Expected String, found Record. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Record.
Thing: FLET3001 Native function 'std.json.quote' failed: Expected String, found Object. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Object.
Point: FLET3001 Native function 'std.json.quote' failed: Expected String, found Object. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Object.
Kind: FLET3001 Native function 'std.json.quote' failed: Expected String, found Enum. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Enum.
Kind: FLET3001 Native function 'std.json.quote' failed: Expected String, found Enum. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Enum.
Function: FLET3001 Native function 'std.json.quote' failed: Expected String, found Function. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Function.
Error: FLET3001 Native function 'std.json.quote' failed: Expected String, found Error. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Error.
Json: FLET3001 Native function 'std.json.quote' failed: Expected String, found NativeObject. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found NativeObject.
Future: FLET3001 Native function 'std.json.quote' failed: Expected String, found Future. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Future.
Worker: FLET3001 Native function 'std.json.quote' failed: Expected String, found Shared. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Shared.
WorkerChannel: FLET3001 Native function 'std.json.quote' failed: Expected String, found Shared. | FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Shared.
SAID
prints kinds

cat > "$work/named_reader.flet" <<'END'
include std.json as json;
export fun held(text: String): Any {
    Any value = json.parse(text);
    return value as Json;
}
export fun tells(value: Any): String {
    var said = "${value is Json} ${(value as? Json) == null}";
    try { if (value is Json one) { said = said + " is ${one.length}"; } } catch (e) { said = said + " ${e.code}"; }
    try { said = said + match (value) { Json one => " match ${one.length}"; _ => " no match"; }; } catch (e) { said = said + " ${e.code}"; }
    try { said = said + " as ${(value as Json).length}"; } catch (e) { said = said + " ${e.code} ${e.message}"; }
    return said;
}
END
cat > "$work/named.txt" <<'END'
import named_reader.{held, tells};
DECLARED
fun nameOf(value: Json): String { return NAME; }
fun here(value: Any): String { return "${value is Json} ${(value as? Json) == null}"; }
fun main() {
    Any theirs = held("[1,2,3]");
    Any ours = MADE;
    print("theirs: ${tells(theirs)}, here ${here(theirs)}");
    print("ours: ${tells(ours)}, here ${here(ours)}");
    print(nameOf(MADE));
    try { print(nameOf(theirs as Json).length); } catch (e) { print("${e.code} ${e.message}"); }
}
END
named() {
    # named <form> <the declaration of a type Json> <a value of it> <what nameOf gives>
    sed -e "s|DECLARED|$2|" -e "s|MADE|$3|" -e "s|NAME|$4|" "$work/named.txt" > "$work/named_$1.flet"
    prints "named_$1"
}
cat > "$work/named_class.expected" <<'SAID'
theirs: true false is 3 match 3 as 3, here true false
ours: true false FLET3001 FLET3001 FLET3001 Native function 'std.json.$Json.length' failed: Expected native object type 'Json'., here true false
mine
FLET2404 Method calls on Froglet objects require an object receiver.
SAID
named class 'class Json { var name: String = "mine"; fun told(): String { return this.name; } }' 'Json()' 'value.told()'
cat > "$work/named_struct.expected" <<'SAID'
theirs: true false is 3 match 3 as 3, here true false
ours: true false FLET3001 FLET3001 FLET3001 Native function 'std.json.$Json.length' failed: Expected native object type 'Json'., here true false
mine
FLET2401 Field access requires a Froglet object.
SAID
named struct 'struct Json { var name: String = "mine"; }' 'Json()' 'value.name'
cat > "$work/named_record.expected" <<'SAID'
theirs: true false is 3 match 3 as 3, here false true
ours: false true no match FLET2012 Cannot cast a 'Json' to 'Json'., here true false
mine
FLET2012 Cannot cast a 'Json' to 'Json'.
SAID
named record 'record Json { name: String }' 'Json(name: "mine")' 'value.name'
cat > "$work/named_enum.expected" <<'SAID'
theirs: true false is 3 match 3 as 3, here true false
ours: true false FLET3001 FLET3001 FLET3001 Native function 'std.json.$Json.length' failed: Expected native object type 'Json'., here true false
Mine
9
SAID
named enum 'enum Json { Mine, Named(String) }' 'Json.Mine' '"${value}"'

# Each value whose kind the code takes for granted, checked when it is loaded.
cat > "$work/checked_reader.flet" <<'END'
include std.json as json;
class Holder {
    var held: Json;
    init(first: Json) { this.held = first; }
}
export fun walk(text: String): Int {
    Json root = json.parse(text);
    Holder holder = Holder(root.get("a") as Json);
    var total = 0;
    for (round in 0..1000) {
        total += holder.held.int;
        holder.held = root.get("b") as Json;
        total += holder.held.int;
        holder.held = root.get("a") as Json;
    }
    return total;
}
END
cat > "$work/checked.flet" <<'END'
import checked_reader.{walk};
record Json { name: String, size: Int }
fun main() {
    Any mine = Json(name: "mine", size: 1);
    print("${mine is Json} ${mine}");
    print(walk("{\"a\":1,\"b\":2}"));
}
END
cat > "$work/checked.expected" <<'SAID'
true Json(mine, 1)
3000
SAID
export FROG_CHECK_KINDS=1
prints checked
unset FROG_CHECK_KINDS

cat > "$work/tells_left.flet" <<'END'
record Row { name: String }
enum Kind { A, B(Int) }
class Thing { var n: Int = 1; }
export fun leftValues(): List<Any> { return [Row(name: "left"), Kind.B(1), Thing()]; }
export fun leftTells(value: Any): String {
    String matched = match (value) { Row r => "row ${r.name}"; Kind k => "kind ${k}"; Thing t => "thing"; _ => "none"; };
    return "${value is Row} ${value is Kind} ${value is Thing} ${(value as? Row) == null} ${(value as? Kind) == null} ${matched}";
}
END
cat > "$work/tells_right.flet" <<'END'
record Row { name: String }
enum Kind { C, D(Int, Int) }
class Thing { var n: Int = 2; }
export fun rightValues(): List<Any> { return [Row(name: "right"), Kind.D(1, 2), Thing()]; }
export fun rightTells(value: Any): String {
    String matched = match (value) { Row r => "row ${r.name}"; Kind k => "kind ${k}"; Thing t => "thing"; _ => "none"; };
    return "${value is Row} ${value is Kind} ${value is Thing} ${(value as? Row) == null} ${(value as? Kind) == null} ${matched}";
}
END
cat > "$work/tells_forms.flet" <<'END'
export record Line { name: String }
export enum Sort { Up, Down(Int) }
export class Item { var n: Int = 1; }
END
cat > "$work/tells.flet" <<'END'
import tells_left.{leftValues, leftTells};
import tells_right.{rightValues, rightTells};
include tells_forms as forms;
record Pair { left: Int, right: String }
record Link { next: Any }
enum Color { Red, Mixed(Int) }
enum Chain { End, More(Chain) }
enum ResultKind { Good, Bad(Int) }
record StepRow { n: Int }
class Futures { var n: Int = 1; }
fun one(): Int { return 1; }
async fun later(): Int { return 1; }
fun split(text: String): Result<Pair, String> { return if (text == "") Err("empty") else Ok(Pair(left: 1, right: text)); }
fun told(value: Any): String {
    return match (value) { Pair p => "pair ${p.right}"; Link l => "link ${l.next}"; Color c => "color ${c}"; Chain c => "chain ${c}"; _ => "other"; };
}
fun known() {
    // Of a type the compiler knows, though the test is on an Any.
    Any pair = Pair(left: 1, right: "x");
    Any link = Link(next: 1);
    Any red = Color.Red;
    Any mixed = Color.Mixed(3);
    Any more = Chain.More(Chain.End);
    print("${pair is Pair} ${pair is Link} ${told(pair)} ${(pair as? Pair) == null} ${(pair as Pair).right}");
    print("${link is Link} ${link is Pair} ${told(link)} ${(link as? Link) == null} ${(link as Link).next}");
    print("${red is Color} ${mixed is Color} ${more is Color} ${told(mixed)} ${(red as? Color) == null}");
    print("${more is Chain} ${red is Chain} ${told(more)} ${(more as? Chain) == null}");
}
fun others(value: Any): String {
    List<Bool> bits = [value is Pair, value is Color, value is Chain, value is ResultKind, value is StepRow, value is Futures,
        value is forms.Line, value is forms.Sort, value is forms.Item, value is Result<Pair, String>, value is Future<Pair>,
        value is Worker<Pair>, value is WorkerChannel<Pair>, value is List<Pair>, value is Map<String, Pair>];
    var said = "";
    for (bit in bits) { said = said + (if (bit) "1" else "0"); }
    return said;
}
fun main() {
    known();
    for (value in leftValues()) { print("left: ${leftTells(value)} | ${rightTells(value)} | ${others(value)}"); }
    for (value in rightValues()) { print("right: ${leftTells(value)} | ${rightTells(value)} | ${others(value)}"); }
    List<Any> values = [Pair(left: 1, right: "x"), Color.Red, Chain.End, ResultKind.Bad(1), StepRow(n: 1), Futures(), forms.Line(name: "x"),
        forms.Sort.Down(1), forms.Item(), split("a"), split(""), later(), Worker.spawn(one), WorkerChannel<Int>(1), [1], { "a": 1 }, 1, "x"];
    for (value in values) { print("${others(value)} ${typeOf(value)}"); }
    // What an Any is stored as, and cast to.
    List<String> said = [];
    for (value in values) {
        try { Pair p = value as Pair; said.add(p.right); } catch (e) { if (value is Chain) { said.add(e.message); } }
        try { forms.Line line = value as forms.Line; said.add(line.name); } catch (e) { if (value is Pair) { said.add(e.message); } }
        try { ResultKind k = value as ResultKind; said.add("${k}"); } catch (e) { if (value is Color) { said.add(e.message); } }
        try { WorkerChannel<Pair> c = value as WorkerChannel<Pair>; said.add("channel"); } catch (e) { if (value is Color) { said.add(e.message); } }
    }
    for (line in said) { print(line); }
}
END
cat > "$work/tells.expected" <<'SAID'
true false pair x false x
true false link 1 false 1
true true false color Mixed(3) false
true false chain More(End) false
left: true false false false true row left | false false false true true none | 000000000000000
left: false true false true false kind B(1) | false true false true false kind B(1) | 000000000000000
left: false false true true true thing | false false true true true thing | 000000000000000
right: false false false true true none | true false false false true row right | 000000000000000
right: false true false true false kind D(1, 2) | false true false true false kind D(1, 2) | 000000000000000
right: false false true true true thing | false false true true true thing | 000000000000000
100000000000000 Pair
010000000000000 Color
001000000000000 Chain
000100000000000 ResultKind
000010000000000 StepRow
000001000000000 Futures
000000100000000 Line
000000010000000 Sort
000000001000000 Item
000000000100000 Result
000000000100000 Result
000000000010000 Future
000000000001000 Worker
000000000000100 WorkerChannel
000000000000010 List
000000000000001 Map
000000000000000 Int
000000000000000 String
x
Cannot cast a 'Pair' to 'forms.Line'.
Cannot cast a 'Color' to 'ResultKind'.
Cannot cast a 'Color' to 'WorkerChannel<Pair>'.
Cannot cast a 'Chain' to 'Pair'.
Bad(1)
x
channel
SAID
prints tells

cat > "$work/memory.flet" <<'END'
include std.json as json;
record Item { id: Int, name: String, tags: List<String>, ratio: Float?, extra: Json? }
record Message { kind: String, items: List<Item>, by: Map<String, Int> }
fun main() {
    var total = 0;
    var failed = 0;
    String text = "{\"kind\":\"up\\u00e9\",\"items\":[{\"id\":1,\"name\":\"first\",\"tags\":[\"a\",\"b\"],\"ratio\":1.5,\"extra\":{\"deep\":[1,2,{\"x\":null}]}},{\"id\":2,\"name\":\"s\\n\",\"tags\":[],\"ratio\":null,\"extra\":null}],\"by\":{\"x\":1,\"y\":2}}";
    for (round in 0..200000) {
        Json j = json.parse(text);
        Json? items = j.get("items");
        if (items != null) {
            for (item in items.items()) { total += (item.get("id")?.int ?? 0) + item.keys().length; }
            total += items.at(1)?.get("name")?.text?.length ?? 0;
        }
        Any any = j;
        if (any is Json again) { total += again.get("kind")?.length ?? 0; }
        if (json.tryParse("[1,2") == null) { failed += 1; }
        try { json.parse("{\"a\":tru}"); } catch (e) { failed += 1; }
        try { total += json.parse("\"\\ud800\"").text.length; } catch (e) { failed += 1; }
        if (round % 10 == 0) {
            Message m = json.decode<Message>(text);
            total += m.items.length + json.encode<Message>(m).length;
            try { json.decode<Message>("{\"kind\":1}"); } catch (e) { failed += 1; }
        }
    }
    print("${total} ${failed}");
}
END
if "$frog" build --native --quiet --entry main ${more[@]+"${more[@]}"} -o "$work/memory.exe" "$work/memory.flet" > "$work/memory.log" 2>&1; then
    peak=$(peak_of "$work/memory.exe")
    said=$(tr -d '\r' < "$work/said")
    [ "$said" = "7400000 620000" ] && [ "${peak:-999}" -le $most ]
    case_is memory $? "held $peak MB, printed '$said'"
else
    case_is memory 1 "$(head -n 3 "$work/memory.log")"
fi

echo "Json.sh: $passed of $total cases"
[ "$passed" = "$total" ]
