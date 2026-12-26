"""Compare the standalone Froglet reader and the installed std.json against Json.sh."""
import argparse
import difflib
import json
import os
from pathlib import Path
import random
import re
import statistics
import subprocess
import time


here = Path(__file__).resolve().parent
library = here.parents[1] / "FletSelfHost/Bundled/std.json"
suite = (here / "Json.sh").read_text()


def fixture(name, suffix, marker):
    head = f'cat > "$work/{name}.{suffix}" <<\'{marker}\'\n'
    return suite.split(head, 1)[1].split(f"\n{marker}\n", 1)[0] + "\n"


def standalone(source):
    # Ordinary Froglet classes expose computed values as methods. Only rewrite Json
    # properties here: length on a String or a List stays a property.
    source = source.replace("include std.json as json;", "import reader.{Value, parse, tryParse, quote};")
    source = re.sub(r"\bjson\.(parse|tryParse|quote)\(", r"\1(", source)
    source = re.sub(r"\bJson\b", "Value", source)
    source = re.sub(r"\.(text|int|float|bool|isNull|isNumber|isString|isArray|isObject)\b", r".\1()", source)
    return re.sub(r'\b(j|item|mixed|wide|parse\(text\))\.length\b', r'\1.length()', source)


def members(source, expected):
    # Static access, escaped names and quoting. Host identity, worker rules and
    # calls through Any remain tests of the native object in Json.sh.
    start = source.index("    // What a program shows")
    end = source.index("    // Half of a pair:", start)
    source = source[:start] + source[end:]
    source = source.replace("Any broken =", "Json broken =")
    source = re.sub(r"= broken.at\((\d)\);", r"= broken.at(\1) as Json;", source)
    source = source.replace("text.length", "text.length()").replace("first.length", "first.length()")
    source = "\n".join(line for line in source.splitlines() if 'attempt("any text"' not in line)
    expected = expected[:expected.index("<Json #")] + expected[expected.index("text! FLET3001"):]
    expected = "".join(line for line in expected.splitlines(True) if not line.startswith("any text!"))
    return source, expected


def check(name, actual, expected):
    if actual != expected:
        diff = difflib.unified_diff(expected.splitlines(), actual.splitlines(), "Json.sh", name, lineterm="")
        raise SystemExit("\n".join(list(diff)[:60]))
    print(f"{name}: {len(actual.splitlines())} matching lines", flush=True)


def embedded(build, work, frog, runtime):
    # Check the new embedding even when testing with a frog built before this change.
    module = library.parents[1] / "Compilation/JsonLibrary.flet"
    # FletSelfHost's project.pad does not grant the generator file or environment access.
    # Check copies in the test directory, preserving the relative path to the target.
    source = work / "Bundled/std.json"
    source.mkdir(parents=True, exist_ok=True)
    for name in ("generate.flet", "decoder.flet", "encoder.flet"):
        (source / name).write_bytes((library / name).read_bytes())
    (work / "Compilation").mkdir(exist_ok=True)
    (work / "Compilation" / module.name).write_bytes(module.read_bytes())
    subprocess.run([frog, "run", "generate.flet", "--runtime", runtime], check=True, cwd=source,
                   env=dict(os.environ, FROG_JSON_CHECK="1"))
    (work / module.name).write_bytes(module.read_bytes())
    driver = """import JsonLibrary.{decoderSource, encoderSource};
fun main() {
    for (name in ["json", "wire", "__jdom"]) {
        print(decoderSource(name));
        print(encoderSource(name));
    }
}
"""
    expected = ""
    for alias in ("json", "wire", "__jdom"):
        for name in ("decoder", "encoder"):
            body = (library / f"{name}.flet").read_text().split("\n", 1)[1]
            expected += body.replace("__jdom.", alias + ".") + "\n"
    check("embedded", subprocess.check_output([build("embedded", driver)], text=True), expected)


def compare_integers(build, work, frog, targets):
    source = (here / "json_library/integers.flet").read_text()
    expected = subprocess.check_output([build("integer_reference", source)], text=True)
    if not expected:
        raise SystemExit("Empty integer reference output")
    source = standalone(source)
    check("integers (native)", subprocess.check_output([build("integers", source)], text=True), expected)
    if "jvm" in targets:
        subprocess.run([frog, "build", "--target", "jvm", "--java-release", "8", "--entry", "main",
                        "integers.flet", "-o", "integers.jar"], cwd=work, check=True)
        command = [os.environ.get("JAVA", "java"), "-jar", "integers.jar"]
        check("integers (jvm)", subprocess.check_output(command, cwd=work, text=True), expected)
    if "web" in targets:
        (work / "integer_page.flet").write_text(source + "\nmain();\n")
        subprocess.run([frog, "build", "--target", "web", "integer_page.flet", "-o", "integer_web"],
                       cwd=work, check=True)
        command = ["node", here / "page_values.mjs", "integer_web/integer_page.js"]
        check("integers (web)", subprocess.check_output(command, cwd=work, text=True), expected)


def compare_corpus(build, work):
    rng = random.Random(631)

    def value(depth):
        kind = rng.randrange(8 if depth < 4 else 6)
        if kind == 0:
            return rng.randint(-10**22, 10**22)
        if kind == 1:
            return rng.random() * 10**rng.randint(-300, 300)
        if kind < 4:
            return rng.choice([None, True, False])
        if kind < 6:
            return "".join(rng.choices('a😀€☘é/ \n\r\t"\\\0', k=rng.randrange(12)))
        if kind == 6:
            return [value(depth + 1) for _ in range(rng.randrange(5))]
        return {str(i) + "😀": value(depth + 1) for i in range(rng.randrange(5))}

    cases = ['n\0ul', 'nü\nll', '["\\ud800\\u0000"]', '"\\ud801\\udc01"', '"\\udbff\\udfff"',
             '1.0e+34567890', '{"x\\u0000":1,"x":2}', '"\\ufffd"', '"a😀\\u0000"']
    for i in range(1500):
        text = json.dumps(value(0), ensure_ascii=i % 2 == 0)
        at = rng.randrange(len(text))
        change = rng.choice(['\n', ':', ',', ']', '/', '\\', '{', 'é', ' ', 't', '💙', '\0', '1'])
        cases.extend([text, text[:at] + change + text[at + 1:], text[:at]])
    helpers = fixture("reads", "flet", "END").split("fun main()")[0]
    source = "include std.fs as fs;\n" + helpers + (here / "json_library/corpus.flet").read_text()
    native = build("reference", source)
    candidate = build("candidate", standalone(source))

    def compare(name, inputs):
        (work / "inputs").write_bytes(("\x1e".join(inputs) + "\x1e").encode())
        expected = subprocess.check_output([native], cwd=work)
        actual = subprocess.check_output([candidate], cwd=work)
        if not expected:
            raise SystemExit("Empty reference output")
        check(f"{name} ({len(inputs)} inputs)", actual.decode(), expected.decode())

    boundaries = [
        '[0,[],1,{},2]', '[{},[[],{"":3}],[],4]',
        '{"a":1,"\\u0061":[{},2],"b":{},"a":3}',
        '[-0,999999999999999999,-999999999999999999,1000000000000000000,1e2,-1.25]',
        '"\\t' + 'é' * 2048 + '\\n' + '😀' * 1024 + '"',
        '"' + '\\u0000' * 4096 + '\\ud83d\\ude00"',
    ]
    # A multi-byte scalar can cross the decoder's buffer boundary. Exercise
    # both raw and escaped forms, then access a malformed surrogate after it.
    for size in range(4093, 4098):
        for tail in ('😀', '\\ud83d\\ude00', 'é€\\ud800'):
            boundaries.append('"' + 'a' * size + tail + '\\n"')
    # Count UTF-8 bytes from the last LF and show the offending scalar's first byte.
    for scalar in ('\x7f', '\x80', '\u07ff', '\u0800', '\ufffd', '𐀀', '😀', '\U0010ffff'):
        boundaries.extend(['["😀",\n"é€😀",' + scalar + ']', '"\\u01' + scalar + '"'])
    boundaries.extend([
        '"\\t' + '😀' * 2047 + '\\n😀\\u0000"',
        '"\\n' + '😀' * 2048 + '\\t"',
        '{"😀":0,"\\ud83d\\ude00":1,"é\\u0000😀":"\\n€😀"}',
        '["é\\ud800",true,1234,-5.5e+02,"😀\\t"]',
    ])
    # Exercise the bulk string scan, then cross a window in the middle of
    # an escape or a token. Include a short name read after the long string.
    for offset in (-11, -7, -4, -1, 0):
        prefix = '"' + 'x' * (17 * 16384 - 1 + offset)
        boundaries.extend([prefix + '\\ud83d\\ude00\\t"', prefix + '\\u123X"',
                           '[' + prefix + '",-9223372036854775808,9223372036854775808]',
                           '[' + prefix + '",-123456789012345678,{"b":true}]'])
    boundaries.extend(['"' + 'a' * 150000 + '\\n' + 'b' * 150000 + '"',
                       '{"' + 'z' * 270000 + '":123,"x":false}'])
    compare("reader boundaries", boundaries)
    compare("corpus", cases)


def measure(build):
    source = (here / "json_library/measure.flet").read_text()
    binaries = [build("native", source), build("standalone", standalone(source))]
    results = [[], []]
    reference = subprocess.check_output([binaries[0]])
    for round_number in range(6):
        for index in (round_number % 2, 1 - round_number % 2):
            start = time.perf_counter()
            output = subprocess.check_output([binaries[index]])
            elapsed = time.perf_counter() - start
            if output != reference:
                raise SystemExit(f"Different totals: {output!r} vs {reference!r}")
            if round_number:
                results[index].append(elapsed * 1000)
    print("Totals:", reference.decode().strip())
    for binary, times in zip(binaries, results):
        print(f"{binary.name}: {binary.stat().st_size} bytes, median {statistics.median(times):.2f} ms",
              [round(t, 2) for t in times])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("work", type=Path, help="dedicated output directory")
    parser.add_argument("--runtime", type=Path, default=here.parents[2])
    parser.add_argument("--integer-target", action="append", choices=("web", "jvm"), default=[],
                        help="also compare integer access on this target (repeatable)")
    parser.add_argument("--limits", action="store_true", help="include Json.sh's large inputs")
    parser.add_argument("--corpus", action="store_true", help="compare generated texts with the native reader")
    parser.add_argument("--measure", action="store_true", help="time the two compiled readers")
    args = parser.parse_args()
    frog = args.frog.resolve()
    runtime = args.runtime.resolve()
    work = args.work.resolve()
    work.mkdir(parents=True, exist_ok=True)
    (work / "reader.flet").write_bytes((library / "reader.flet").read_bytes())

    def build(name, source):
        path = work / f"{name}.flet"
        binary = work / f"{name}.exe"
        path.write_text(source)
        subprocess.run([frog, "build", "--native", "--quiet", "--entry", "main", "--runtime", runtime,
                        "-o", binary, path], check=True, cwd=work)
        return binary

    embedded(build, work, frog, runtime)
    compare_integers(build, work, frog, args.integer_target)
    for case in ["reads", "members", "types"] + (["limits"] if args.limits else []):
        source = fixture(case, "flet", "END")
        expected = fixture(case, "expected", "SAID")
        if case == "members":
            source, expected = members(source, expected)
        if case != "types":
            source = standalone(source)
        binary = build(case, source)
        check(case, subprocess.check_output([binary], text=True), expected)
    if args.corpus:
        compare_corpus(build, work)
    if args.measure:
        measure(build)


if __name__ == "__main__":
    main()
