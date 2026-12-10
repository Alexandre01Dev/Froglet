using System.Globalization;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Froglet Canon (<c>Packages/canon</c>), the base library written in Froglet over frogsys, a Rust crate: each
/// program runs on the virtual machine, the typed IL tier and natively, and the three transcripts must be one
/// (<see cref="ForeignLibraryHarness"/>). The crate is built once per run with cargo, offline; the packages' main
/// files are staged as <c>canon/&lt;name&gt;.flet</c>, so <c>import canon.fs.{File}</c> resolves as it does once
/// the packages are installed.
/// </summary>
public sealed class CanonTests(CanonTests.Canon canon) : IClassFixture<CanonTests.Canon>
{
    private string Run(string source) => canon.Harness().RunEverywhereIn(source, canon.EntryPath, 1);

    // ------------------------------------------------------------------------------------------- canon.text

    [ForeignFact(ForeignRequirement.Cargo)]
    public void StringBuilderJoinsPiecesAndKeepsWhatItBuilt()
    {
        Assert.Equal("""
            frog 42🐸 é 2.5 null
            9 false
            frog 42🐸 é 2.5 null!
            0 true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.text.{StringBuilder};

            fun kernel(n: Int): Int {
                var builder = StringBuilder();
                builder.append("frog").appendChar(32).appendInt(42).appendChar(128056).appendChar(32);
                builder.appendChar(233).append(" ").appendFloat(2.5).append(" ").appendValue(null);
                print(builder.toString());
                print(builder.toString().substring(0, 9).length, builder.isEmpty());
                builder.append("!");
                print(builder.toString());
                builder.clear();
                print(builder.length(), builder.isEmpty());
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void IntegersReadAndWriteInEveryRadixWithTheWholeRange()
    {
        Assert.Equal("""
            Ok(-42) Ok(255) Ok(-9223372036854775808) Ok(9223372036854775807)
            Err(InvalidAt(1)) Err(Empty) Err(InvalidAt(1)) Err(Overflow) Err(Overflow)
            12 -1
            ff -101 0 -8000000000000000 zz
            invalid character at byte 1
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.text as text;

            fun kernel(n: Int): Int {
                print(text.parseInt("-42"), text.parseInt("ff", 16), text.parseInt("-9223372036854775808"),
                    text.parseInt("+9223372036854775807"));
                print(text.parseInt("4x"), text.parseInt(""), text.parseInt("-"), text.parseInt("9223372036854775808"),
                    text.parseInt("-9223372036854775809"));
                print(text.parseIntOrNull("12") ?? -1, text.parseIntOrNull("twelve") ?? -1);
                print(text.intToString(255, 16), text.intToString(-5, 2), text.intToString(0, 7),
                    text.intToString(-9223372036854775807 - 1, 16), text.intToString(1295, 36));
                match (text.parseInt("1x")) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print(text.describeError(error)); }
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void StringViewScansBytesWithoutCopying()
    {
        Assert.Equal("""
            let x = 42; 11 108 Ok(42)
            true true false true 4 6 -1 0
            [a, b, , c] [one, two, ] true
            233 2 128056 4 97 1 -1 65533
            r - 169 -1
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.text as text;
            import canon.text.{StringView};

            fun kernel(n: Int): Int {
                var view = StringView.of("  let x = 42;  ").trim();
                print(view.toString(), view.length(), view.byteAt(0), view.slice(8, 10).parseInt());
                print(view.startsWith("let"), view.endsWith("42;"), view.equalsText("let"), view.slice(0, 3).equalsText("let"),
                    view.indexOf("x"), view.indexOfByte(61), view.indexOf("y"), view.indexOf(""));
                List<String> parts = [];
                for (part in StringView.of("a,b,,c").split(",")) {
                    parts.add(part.toString());
                }
                List<String> lines = [];
                for (line in StringView.of("one\r\ntwo\n\n").lines()) {
                    lines.add(line.toString());
                }
                print(parts, lines, StringView.of("abc").contains("bc"));
                var unicode = StringView.of("é🐸a");
                List<UInt8> broken = [200, 65];
                var bad = StringView.ofBytes(broken);
                print(unicode.codePointAt(0), unicode.codePointLength(0), unicode.codePointAt(2), unicode.codePointLength(2),
                    unicode.codePointAt(6), unicode.codePointLength(6), unicode.codePointAt(7), bad.codePointAt(0));
                print(text.charAt("frog", 1) ?? "-", text.charAt("frog", 9) ?? "-", text.byteAt("é", 1), text.byteAt("é", 2));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void SplitJoinFormatPadAndCodecs()
    {
        Assert.Equal("""
            [a, b, , c] [one, two] a, b [abc]
            Lily has 12 frogs, Lily! {x} {9}
            007 ab.. abcabc 🐸
            ZnJvZw== Zg== Zm8= Ok([102, 114, 111, 103]) Ok([251, 255]) Err(BadLength(5)) Err(InvalidAt(1))
            -_8 Ok([251, 255])
            000fff Ok([0, 255, 160]) Err(InvalidAt(1)) Err(BadLength(1))
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.text as text;

            fun kernel(n: Int): Int {
                print(text.split("a,b,,c", ","), text.lines("one\r\ntwo\n"), text.join(["a", "b"], ", "), text.split("abc", ""));
                print(text.format("{} has {} frogs, {0}! {{x}} {9}", ["Lily", 12]));
                print(text.padStart("7", 3, "0"), text.padEnd("ab", 4, "."), text.repeat("abc", 2), text.fromCodePoint(128056));
                List<UInt8> fb = [251, 255];
                print(text.base64Encode(toUtf8("frog")), text.base64Encode(toUtf8("f")), text.base64Encode(toUtf8("fo")),
                    text.base64Decode("ZnJvZw=="), text.base64Decode("+/8="), text.base64Decode("Zm9vY"), text.base64Decode("Z!=="));
                print(text.base64Encode(fb, true), text.base64Decode("-_8"));
                List<UInt8> hex = [0, 15, 255];
                print(text.hexEncode(hex), text.hexDecode("00FfA0"), text.hexDecode("0g"), text.hexDecode("a"));
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------- canon.path

    [ForeignFact(ForeignRequirement.Cargo)]
    public void PathsJoinNormalizeAndSplitInBothStyles()
    {
        Assert.Equal("""
            / C:\ true
            true true false true
            a/c/d .. / .
            C:\b \\srv\sh\b C:..\b
            a/b/c.txt /etc C:\x\y C:y a/b/c
            c.txt b y.flet true
            a/b / none none C:\ a
            gz true true b.tar .gitignore a/b.md a/b.flet
            c/d ../../x . b none
            a/b/c [a, ., b, c]
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.path as path;
            import canon.path.{PathStyle};

            fun kernel(n: Int): Int {
                PathStyle P = PathStyle.Posix;
                PathStyle W = PathStyle.Windows;
                print(path.root("/usr/bin", P), path.root("C:/x", W), path.root("a/b", P) == "");
                print(path.isAbsolute("/a", P), path.isAbsolute("C:\\a", W), path.isAbsolute("\\a", W),
                    path.isAbsolute("\\\\srv\\sh\\x", W));
                print(path.normalize("a/./b/../c//d/", P), path.normalize("../x/..", P), path.normalize("/..", P),
                    path.normalize("", P));
                print(path.normalize("C:/a/../b", W), path.normalize("\\\\srv\\sh\\a\\..\\b", W),
                    path.normalize("C:a\\..\\..\\b", W));
                print(path.join("a/b", "c.txt", P), path.join("a/", "/etc", P), path.join("C:\\x", "y", W),
                    path.join("C:", "y", W), path.joinAll(["a", "b", "c"], P));
                print(path.fileName("a/b/c.txt", P), path.fileName("a/b/", P), path.fileName("C:\\x\\y.flet", W),
                    path.fileName("/", P) == "");
                print(path.parent("a/b/c", P) ?? "none", path.parent("/a", P) ?? "none", path.parent("a", P) ?? "none",
                    path.parent("/", P) ?? "none", path.parent("C:\\a", W) ?? "none", path.parent("a//b/", P) ?? "none");
                print(path.extension("a/b.tar.gz", P), path.extension(".gitignore", P) == "", path.extension("Makefile", P) == "",
                    path.stem("a/b.tar.gz", P), path.stem(".gitignore", P), path.withExtension("a/b.txt", "md", P),
                    path.withExtension("a/b", "flet", P));
                print(path.relativeTo("/a/b/c/d", "/a/b", P) ?? "none", path.relativeTo("/a/x", "/a/b/c", P) ?? "none",
                    path.relativeTo("/a", "/a", P) ?? "none", path.relativeTo("C:\\A\\b", "c:\\a", W) ?? "none",
                    path.relativeTo("/a", "b", P) ?? "none");
                print(path.toPortable("a\\b\\c", W), path.segments("a/./b//c", P));
                return 0;
            }
            """));
    }

    // --------------------------------------------------------------------------------------------- canon.fs

    [ForeignFact(ForeignRequirement.Cargo)]
    public void WholeFilesReadAndWriteAndFailuresNameThePath()
    {
        Assert.Equal("""
            16 [one, two é, three]
            [one, two é, three, four]
            26 3
            not found: missing.txt
            missing.txt: not found
            invalid: true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.fs as fs;
            include canon.path as path;
            import canon.fs.{File, FsError};

            fun body(root: String): Result<Int, FsError> {
                String file = path.join(root, "notes.txt");
                List<UInt8> withBom = [239, 187, 191];
                for (byte in toUtf8("one\r\ntwo é\nthree")) {
                    withBom.add(byte);
                }
                File.writeBytes(file, withBom)?;
                String whole = File.readText(file)?;
                List<String> lines = File.readLines(file)?;
                print(whole.length, lines);
                File.appendText(file, "\nfour\n")?;
                List<String> more = File.readLines(file)?;
                print(more);
                List<UInt8> bytes = File.readBytes(file)?;
                File.writeText(file, "new")?;
                String replaced = File.readText(file)?;
                print(bytes.length, replaced.length);
                match (File.readText(path.join(root, "missing.txt"))) {
                    Ok(_) => { print("unexpected"); },
                    Err(FsError.NotFound(p)) => { print("not found:", path.fileName(p)); },
                    Err(other) => { print("other", fs.describeError(other)); }
                }
                match (File.readText(path.join(root, "missing.txt"))) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print(fs.describeError(error).substring(root.length + 1)); }
                }
                match (File.readText("")) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print("invalid:", error == FsError.InvalidPath("")); }
                }
                return Ok(0);
            }

            fun kernel(n: Int): Int {
                String root = "";
                match (fs.createTempDir("canon-")) {
                    Ok(made) => { root = made; },
                    Err(error) => { print(fs.describeError(error)); return 1; }
                }
                match (body(root)) {
                    Ok(_) => {},
                    Err(error) => { print("failed:", fs.describeError(error)); }
                }
                match (fs.removeAll(root)) {
                    Ok(_) => {},
                    Err(error) => { print("cleanup:", fs.describeError(error)); }
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void StreamsReadLinesWriteSeekAndCloseOnce()
    {
        Assert.Equal("""
            line: [one]
            line: [two é]
            line: []
            line: [last]
            row 0
            row 1
            row 2

            o 2 true
            closed: true
            a long line of 20000 bytes: 20000
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.fs as fs;
            include canon.path as path;
            import canon.fs.{File, FsError, OpenMode, SeekFrom, FileStream};
            import canon.text.{StringBuilder};

            fun body(root: String): Result<Int, FsError> {
                String file = path.join(root, "lines.txt");
                File.writeText(file, "one\r\ntwo é\n\nlast")?;
                using var reader = File.openText(file)? {
                    while (true) {
                        String? line = reader.readLine()?;
                        if (line == null) {
                            break;
                        }
                        print("line: [" + line + "]");
                    }
                }
                String out = path.join(root, "out.txt");
                using var writer = File.createText(out)? {
                    Int i = 0;
                    while (i < 3) {
                        writer.writeLine("row ${i}")?;
                        i = i + 1;
                    }
                }
                String written = File.readText(out)?;
                print(written);
                FileStream kept = FileStream();
                using var stream = File.open(out, OpenMode.ReadWrite)? {
                    stream.seek(1, SeekFrom.Start)?;
                    List<UInt8> one = stream.read(1)?;
                    Int at = stream.position()?;
                    print(fromUtf8(one), at, stream.isOpen());
                    kept = stream;
                }
                match (kept.read(1)) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print("closed:", error == FsError.Closed(out)); }
                }
                kept.dispose();
                var long = StringBuilder();
                Int count = 0;
                while (count < 2000) {
                    long.append("0123456789");
                    count = count + 1;
                }
                String big = path.join(root, "big.txt");
                File.writeText(big, long.toString() + "\nend\n")?;
                using var bigReader = File.openText(big)? {
                    String? first = bigReader.readLine()?;
                    print("a long line of 20000 bytes:", (first ?? "").length);
                }
                return Ok(0);
            }

            fun kernel(n: Int): Int {
                String root = "";
                match (fs.createTempDir("canon-")) {
                    Ok(made) => { root = made; },
                    Err(error) => { print(fs.describeError(error)); return 1; }
                }
                match (body(root)) {
                    Ok(_) => {},
                    Err(error) => { print("failed:", fs.describeError(error)); }
                }
                match (fs.removeAll(root)) {
                    Ok(_) => {},
                    Err(error) => { print("cleanup:", fs.describeError(error)); }
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void FoldersListWalkStatRenameCopyAndRemove()
    {
        Assert.Equal("""
            [notes.txt, sub]
            [notes.txt, sub/a.md, sub/deep/x.flet]
            [notes.txt, sub, sub/a.md, sub/deep, sub/deep/x.flet]
            File 5 true false false Directory
            false true
            [copy.txt, moved.txt, sub]
            true false
            not empty: true
            true false
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.fs as fs;
            include canon.path as path;
            import canon.fs.{File, Dir, FsError, FileKind};

            fun relative(paths: List<String>, root: String): List<String> {
                List<String> result = [];
                for (found in paths) {
                    result.add(path.toPortable(path.relativeTo(found, root) ?? "?"));
                }
                return result;
            }

            fun body(root: String): Result<Int, FsError> {
                String file = path.join(root, "notes.txt");
                File.writeText(file, "notes")?;
                Bool made = Dir.create(path.joinAll([root, "sub", "deep"]))?;
                File.writeText(path.joinAll([root, "sub", "deep", "x.flet"]), "x")?;
                File.writeText(path.joinAll([root, "sub", "a.md"]), "a")?;
                List<String> names = Dir.list(root)?;
                print(names);
                List<String> files = Dir.walk(root)?;
                print(relative(files, root));
                List<String> all = Dir.walk(root, true)?;
                print(relative(all, root));
                var info = fs.stat(file)?;
                var folder = fs.stat(root)?;
                print(info.kind, info.size, fs.isDir(root), fs.isFile(root), fs.exists(path.join(root, "nope")), folder.kind);
                Bool again = Dir.create(path.join(root, "sub"))?;
                print(again, made);
                fs.rename(file, path.join(root, "moved.txt"))?;
                File.copy(path.join(root, "moved.txt"), path.join(root, "copy.txt"))?;
                List<String> after = Dir.list(root)?;
                print(after);
                Bool first = fs.remove(path.join(root, "copy.txt"))?;
                Bool second = fs.remove(path.join(root, "copy.txt"))?;
                print(first, second);
                match (fs.remove(path.join(root, "sub"))) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print("not empty:", error == FsError.NotEmpty(path.join(root, "sub"))); }
                }
                Bool removed = fs.removeAll(root)?;
                print(removed, fs.exists(root));
                return Ok(0);
            }

            fun kernel(n: Int): Int {
                match (fs.createTempDir("canon-")) {
                    Ok(root) => {
                        match (body(root)) {
                            Ok(_) => {},
                            Err(error) => { print("failed:", fs.describeError(error)); }
                        }
                    },
                    Err(error) => { print(fs.describeError(error)); }
                }
                return 0;
            }
            """));
    }

    // ---------------------------------------------------------------------------------------- canon.process

    [ForeignFact(ForeignRequirement.Cargo)]
    public void EnvironmentCurrentFolderAndClocks()
    {
        Assert.Equal("""
            true unset true
            42 42
            removed invalid
            true true
            true true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            include canon.process as process;
            import canon.process.{ProcessError};

            fun body(): Result<Int, ProcessError> {
                print(process.env("PATH") != null, process.env("CANON_SURELY_UNSET") ?? "unset", process.pid() > 0);
                process.setEnv("CANON_X", "42")?;
                print(process.env("CANON_X") ?? "-", process.envAll().get("CANON_X") ?? "-");
                process.setEnv("CANON_X", null)?;
                String refused = match (process.setEnv("A=B", "x")) {
                    Ok(_) => "accepted",
                    Err(_) => "invalid"
                };
                print(process.env("CANON_X") ?? "removed", refused);
                String here = process.cwd()?;
                process.setCwd(here)?;
                String again = process.cwd()?;
                print(here == again, here.length > 0);
                Int start = process.monotonicNanos();
                process.sleepMillis(5);
                print(process.monotonicNanos() - start >= 5000000, process.wallMillis() > 1700000000000);
                return Ok(0);
            }

            fun kernel(n: Int): Int {
                match (body()) {
                    Ok(_) => {},
                    Err(error) => { print("failed:", process.describeError(error)); }
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void ChildProcessesRunWithPipesAndExitCodes()
    {
        string echo = OperatingSystem.IsWindows()
            ? """Command("cmd").args(["/c", "echo hi& echo err 1>&2& exit 3"])"""
            : """Command("sh").args(["-c", "echo hi; echo err 1>&2; exit 3"])""";
        // A program that copies its input to its output: findstr matching every line, or cat.
        string copy = OperatingSystem.IsWindows() ? """Command("findstr").arg("^")""" : """Command("cat")""";
        Assert.Equal("""
            3 hi err
            0 b|a
            surely-not-a-program-canon: program not found
            7
            ok 0
            """.ReplaceLineEndings("\n"), Run($$"""
            include canon.process as process;
            import canon.process.{Command, Stdio, ProcessError};

            fun body(): Result<Int, ProcessError> {
                var result = {{echo}}.output()?;
                print(result.code, result.stdout.trim(), result.stderr.trim());
                var sorted = {{copy}}.output("b\na\n")?;
                print(sorted.code, sorted.stdout.trim().replace("\r\n", "|").replace("\n", "|"));
                match (process.run("surely-not-a-program-canon")) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print(process.describeError(error)); }
                }
                Int code = {{(OperatingSystem.IsWindows() ? """Command("cmd").args(["/c", "exit 7"])""" : """Command("sh").args(["-c", "exit 7"])""")}}.stdout(Stdio.Null).status()?;
                print(code);
                return Ok(0);
            }

            fun kernel(n: Int): Int {
                match (body()) {
                    Ok(_) => {},
                    Err(error) => { print("failed:", process.describeError(error)); }
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void ArgumentsComeFromTheHostOnTheVmAndFromArgvNatively()
    {
        // On the VM and the IL tier the program runs inside this process, whose argv is the test runner's: the
        // host names the program's arguments, with its own process id (frog run does it for the words after --).
        // Natively the harness starts the binary with one argument, "1".
        const string source = """
            include canon.process as process;

            fun kernel(n: Int): Int {
                print(process.args());
                return 0;
            }
            """;
        ForeignLibraryHarness harness = canon.Harness();
        Froglet.Bytecode.BytecodeModule module = harness.Compile(source, canon.EntryPath);
        string? previousArgs = Environment.GetEnvironmentVariable("FROGLET_PROGRAM_ARGS");
        string? previousPid = Environment.GetEnvironmentVariable("FROGLET_PROGRAM_ARGS_PID");
        try
        {
            Environment.SetEnvironmentVariable("FROGLET_PROGRAM_ARGS", "--verbose\u001Fsrc dir\u001Fé");
            Environment.SetEnvironmentVariable("FROGLET_PROGRAM_ARGS_PID",
                Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            Assert.Equal("[--verbose, src dir, é]\nok 0", harness.RunOnVirtualMachine(module, 1));
            Assert.Equal("[--verbose, src dir, é]\nok 0", harness.RunOnIl(module, 1));
            // A child inherits the variables, but not the process id: it sees its own argv.
            Assert.Equal("[1]\nok 0", harness.RunNatively(module, 1));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FROGLET_PROGRAM_ARGS", previousArgs);
            Environment.SetEnvironmentVariable("FROGLET_PROGRAM_ARGS_PID", previousPid);
        }
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void FloatsReadAndFormatAndStringsCompare()
    {
        Assert.Equal("""
            Ok(3.25) Ok(-1000) Err(InvalidAt(0)) Err(Empty)
            0.30000000000000004 1 -0.000000025 0.667 -0.2
            1.5 -1
            -1 -1 1 0 1
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.text.number.{parseFloat, parseFloatOrNull, formatFloat, formatFixed};
            import canon.text.{compare};

            fun kernel(n: Int): Int {
                print(parseFloat("3.25"), parseFloat("-1e3"), parseFloat("x"), parseFloat(""));
                print(formatFloat(0.1 + 0.2), formatFloat(1.0), formatFloat(-0.000000025), formatFixed(2.0 / 3.0, 3), formatFixed(-0.25, 1));
                print(parseFloatOrNull("1.5") ?? -1.0, parseFloatOrNull("1.5x") ?? -1.0);
                print(compare("abc", "abd"), compare("ab", "abc"), compare("é", "z"), compare("x", "x"), compare("b", "a"));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void CommandLinesParseFlagsOptionsPositionalsAndSubCommands()
    {
        Assert.Equal("""
            true rs 3 src 2
            true flet 5 -odd 0
            false unknown option '--nope'
            false option '--ext' needs a value
            false invalid value '1' for '--verbose': a flag takes no value
            true count — Counts lines

            usage: count [options] [dir] [more...]

            arguments:
              dir                    folder to walk
              more                   other folders

            options:
              -v, --verbose          talk more
              -e, --ext <EXT>        only this extension
              -d, --depth <N>        max depth (default: 3)
              -h, --help             show this help
            [a, b] commit true hi
            a command is required
            unknown command 'push'
            Err(InvalidValue(depth, x, not an integer))
            Ok(7)
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.cli.{Cli, Matches, describeError, isHelp};

            fun show(cli: Cli, words: List<String>) {
                match (cli.parse(words)) {
                    Ok(found) => {
                        print(found.flag("verbose"), found.value("ext") ?? "-", found.value("depth") ?? "-", found.positional("dir") ?? "-",
                            found.rest("more").length);
                    },
                    Err(error) => { print(isHelp(error), describeError(error)); }
                }
            }

            fun kernel(n: Int): Int {
                var cli = Cli("count", "Counts lines");
                cli.flag("verbose", "v", "talk more");
                cli.option("ext", "e", "only this extension", "EXT", null);
                cli.option("depth", "d", "max depth", "N", "3");
                cli.positional("dir", "folder to walk", false);
                cli.restOf("more", "other folders", false);
                List<String> a = ["-v", "--ext=rs", "src", "x", "y"];
                show(cli, a);
                List<String> b = ["-ve", "flet", "-d5", "--", "-odd"];
                show(cli, b);
                List<String> c = ["--nope"];
                show(cli, c);
                List<String> d = ["--ext"];
                show(cli, d);
                List<String> e = ["--verbose=1"];
                show(cli, e);
                List<String> f = ["-h"];
                show(cli, f);
                var git = Cli("git", "");
                var commit = Cli("commit", "record changes");
                commit.flag("all", "a", "every change");
                commit.option("message", "m", "the message", "TEXT", null);
                git.command(commit).requireCommand();
                git.repeated("include", "I", "a folder", "DIR");
                List<String> g = ["-I", "a", "-Ib", "commit", "-am", "hi"];
                match (git.parse(g)) {
                    Ok(found) => {
                        print(found.allValues("include"), found.command() ?? "-", found.commandArgs().flag("all"),
                            found.commandArgs().value("message") ?? "-");
                    },
                    Err(error) => { print(describeError(error)); }
                }
                List<String> none = [];
                List<String> wrong = ["push"];
                match (git.parse(none)) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print(describeError(error)); }
                }
                match (git.parse(wrong)) {
                    Ok(_) => { print("unexpected"); },
                    Err(error) => { print(describeError(error)); }
                }
                var depth = Cli("d", "");
                depth.option("depth", "d", "", "N", null);
                List<String> x = ["-d", "x"];
                List<String> seven = ["-d", "7"];
                match (depth.parse(x)) {
                    Ok(found) => { print(found.intValue("depth", 1)); },
                    Err(error) => { print(describeError(error)); }
                }
                match (depth.parse(seven)) {
                    Ok(found) => { print(found.intValue("depth", 1)); },
                    Err(error) => { print(describeError(error)); }
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void LoggerWritesLevelledTextAndJsonLines()
    {
        Assert.Equal("""
            false true
            1970-01-01T00:00:00.000Z INFO  start files=3 dir=src
            1970-01-01T00:00:00.000Z DEBUG odd "quote"
            1970-01-01T00:00:00.000Z ERROR boom job=count ratio=0.5 none=null ok=true path="a b" eq="k=v"
            {"time":"2024-12-10T00:00:00.123Z","level":"info","message":"tab\there","n":-4,"s":"a\nb","q":"say \"hi\""}
            2000-02-29T00:00:00.000Z 1969-12-31T23:59:59.999Z 9999-12-31T23:59:59.999Z
            WARN true
            "a\u0001\u001fé\\"
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.log.{Logger, Entry, Level, LogFormat, parseLevel, levelName, isoTime, jsonString};
            import canon.text.{fromCodePoint};

            fun kernel(n: Int): Int {
                var log = Logger(Level.Debug).toMemory(LogFormat.Text).fixedClock(0);
                log.at(Level.Info).field("files", 3).field("dir", "src").write("start");
                log.trace("hidden");
                log.debug("odd \"quote\"");
                var child = log.withField("job", "count");
                child.at(Level.Error).field("ratio", 0.5).field("none", null).field("ok", true).field("path", "a b").field("eq", "k=v").write("boom");
                child.at(Level.Trace).field("x", 1).write("hidden");
                print(log.enabled(Level.Trace), log.enabled(Level.Warn));
                for (line in log.memoryLines()) {
                    print(line);
                }
                var json = Logger(Level.Info).toMemory(LogFormat.Json).fixedClock(1733788800123);
                json.at(Level.Info).field("n", -4).field("s", "a\nb").field("q", "say \"hi\"").write("tab\there");
                json.debug("hidden");
                for (line in json.memoryLines()) {
                    print(line);
                }
                print(isoTime(951782400000), isoTime(-1), isoTime(253402300799999));
                print(levelName(parseLevel("WARN") ?? Level.Trace), parseLevel("loud") == null);
                print(jsonString("a" + fromCodePoint(1) + fromCodePoint(31) + "é\\"));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void SuiteRunsAssertionsAndSnapshotsOnEveryTier()
    {
        Assert.Equal("""
            ok    demo › lists
            FAIL  demo › lists differ: lists differ at index 1: expected 3, got 2
            FAIL  demo › lists shorter: expected 2 elements, got 1
            ok    demo › scalars
            FAIL  demo › scalars differ: expected "abd", got "abc"
            ok    demo › ok
            FAIL  demo › err: expected Err, got Ok(4)
            ok    demo › near
            FAIL  demo › null: x: expected null, got "a"
            ok    demo › not null
            FAIL  demo › contains: expected "hello" to contain "xyz"
            ok    demo › throws
            FAIL  demo › nothing thrown: expected an error, nothing was thrown
            ok    demo › snapshots
            7 of 14 failed
            7
            true false false "s" null 2
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.test.{expect, expectEqual, expectNotEqual, expectStringsEqual, expectIntsEqual, expectNear, expectNull, expectNotNull, expectContains, expectOk, expectErr, expectThrows, Snapshots, Suite, sameValue, show};
            import canon.fs.{createTempDir, removeAll};

            fun kernel(n: Int): Int {
                var suite = Suite("demo");
                suite.test("lists", fun() { List<Int> a = [1, 2]; List<Int> b = [1, 2]; expectIntsEqual(a, b); });
                suite.test("lists differ", fun() { List<Int> a = [1, 2]; List<Int> b = [1, 3]; expectIntsEqual(a, b); });
                suite.test("lists shorter", fun() { List<String> a = ["x"]; List<String> b = ["x", "y"]; expectStringsEqual(a, b); });
                suite.test("scalars", fun() { expectEqual(2 + 2, 4); expectEqual("a" + "b", "ab"); expectNotEqual(1, 2); expectEqual(true, true); });
                suite.test("scalars differ", fun() { expectEqual("abc", "abd"); });
                suite.test("ok", fun() { Result<Int, String> r = Ok(4); expectEqual(expectOk(r) + 1, 5); });
                suite.test("err", fun() { Result<Int, String> r = Ok(4); expectErr(r); });
                suite.test("near", fun() { expectNear(0.1 + 0.2, 0.3, 0.000001); });
                suite.test("null", fun() { String? x = "a"; expectNull(x, "x"); });
                suite.test("not null", fun() { String? x = "a"; expectEqual(expectNotNull(x).length, 1); });
                suite.test("contains", fun() { expectContains("hello", "xyz"); });
                suite.test("throws", fun() { Error e = expectThrows(fun() { panic("boom"); }, "FLET2010"); expectEqual(e.message, "boom"); });
                suite.test("nothing thrown", fun() { expectThrows(fun() {}); });
                suite.test("snapshots", fun() {
                    String folder = expectOk(createTempDir("canon-snap-"));
                    var snapshots = Snapshots(folder + "/snaps");
                    snapshots.check("one", "a\nb");
                    snapshots.check("one", "a\nb");
                    Error e = expectThrows(fun() { snapshots.check("one", "a\nc"); });
                    expectContains(e.message, "line 2: expected \"b\", got \"c\"");
                    expectOk(removeAll(folder));
                });
                print(suite.run());
                print(sameValue(null, null), sameValue(1, null), sameValue("1", 1), show("s"), show(null), show(2));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void DeepEqualityGenericListsAndCaughtRuntimeErrorsOnTheVmAndIl()
    {
        // Natively these do not compile or run yet: the C backend has no list as Any, no generic list, and a
        // runtime error (an index out of bounds) ends the program instead of reaching a catch.
        const string source = """
            import canon.test.{expectEqual, expectDeepEqual, expectListEqual, deepEqual, sameValue, Suite};

            fun kernel(n: Int): Int {
                var suite = Suite("deep");
                suite.test("nested", fun() {
                    List<List<Int>> a = [[1], [2, 3]];
                    List<List<Int>> b = [[1], [2, 3]];
                    expectDeepEqual(a, b);
                });
                suite.test("maps in any order", fun() {
                    Map<String, Int> a = {"x": 1, "y": 2};
                    Map<String, Int> b = {"y": 2, "x": 1};
                    expectDeepEqual(a, b);
                });
                suite.test("printed form counts order", fun() {
                    Map<String, Int> a = {"x": 1, "y": 2};
                    Map<String, Int> b = {"y": 2, "x": 1};
                    expectEqual(a, b);
                });
                suite.test("generic lists", fun() {
                    List<Float> a = [1.5, 2.0];
                    List<Float> b = [1.5, 2.5];
                    expectListEqual(a, b);
                });
                suite.test("crash", fun() { List<Int> a = []; print(a[3]); });
                print(suite.run());
                List<String> s = ["1"];
                List<Int> i = [1];
                print(deepEqual(s, i), sameValue(s, i));
                return 0;
            }
            """;
        const string expected = """
            ok    deep › nested
            ok    deep › maps in any order
            FAIL  deep › printed form counts order: expected {y: 2, x: 1}, got {x: 1, y: 2}
            FAIL  deep › generic lists: lists differ at index 1: expected 2.5, got 2
            FAIL  deep › crash: FLET2501: List index must be an Int within bounds.
            3 of 5 failed
            3
            false true
            ok 0
            """;
        ForeignLibraryHarness harness = canon.Harness();
        Froglet.Bytecode.BytecodeModule module = harness.Compile(source, canon.EntryPath);
        Assert.Equal(expected.ReplaceLineEndings("\n"), harness.RunOnVirtualMachine(module, 1));
        Assert.Equal(expected.ReplaceLineEndings("\n"), harness.RunOnIl(module, 1));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void LoggerTakesFieldsAsAMapOnTheVmAndIl()
    {
        // Natively a map of any value type cannot be read yet; the field-by-field form (Logger.at) is the one
        // for every tier.
        const string source = """
            import canon.log.{Logger, Level, LogFormat};

            fun kernel(n: Int): Int {
                var log = Logger(Level.Info).toMemory(LogFormat.Text).fixedClock(0);
                log.write(Level.Info, "start", {"files": 3, "dir": "src"});
                var child = log.with({"job": "count"});
                child.write(Level.Warn, "odd", {"path": "a b"});
                log.write(Level.Debug, "hidden", {"x": 1});
                for (line in log.memoryLines()) {
                    print(line);
                }
                return 0;
            }
            """;
        const string expected = """
            1970-01-01T00:00:00.000Z INFO  start files=3 dir=src
            1970-01-01T00:00:00.000Z WARN  odd job=count path="a b"
            ok 0
            """;
        ForeignLibraryHarness harness = canon.Harness();
        Froglet.Bytecode.BytecodeModule module = harness.Compile(source, canon.EntryPath);
        Assert.Equal(expected.ReplaceLineEndings("\n"), harness.RunOnVirtualMachine(module, 1));
        Assert.Equal(expected.ReplaceLineEndings("\n"), harness.RunOnIl(module, 1));
    }

    /// <summary>frogsys built once, and the packages staged as the modules a program imports.</summary>
    public sealed class Canon : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("froglet-canon").FullName;
        private readonly Lazy<(string Cdylib, string Staticlib, string[] Native)> _frogsys;

        public Canon()
        {
            _frogsys = new Lazy<(string, string, string[])>(BuildFrogsys);
            string stage = Path.Combine(_directory, "stage");
            string modules = Path.Combine(stage, "canon");
            Directory.CreateDirectory(modules);
            string packages = Path.Combine(RepositoryRoot(), "Packages", "canon");
            foreach (string package in Directory.EnumerateDirectories(packages))
            {
                string name = Path.GetFileName(package);
                string main = Path.Combine(package, name + ".flet");
                if (File.Exists(main))
                    File.Copy(main, Path.Combine(modules, name + ".flet"));
                // A package's own sub-modules (canon/text/number.flet), beside its main module.
                string sub = Path.Combine(package, name);
                if (Directory.Exists(sub))
                {
                    Directory.CreateDirectory(Path.Combine(modules, name));
                    foreach (string file in Directory.EnumerateFiles(sub, "*.flet"))
                        File.Copy(file, Path.Combine(modules, name, Path.GetFileName(file)));
                }
            }
            File.WriteAllText(Path.Combine(stage, "project.pad"), """
                project {
                    include std
                    native frogsys
                }
                """);
            EntryPath = Path.Combine(stage, "program.flet");
        }

        /// <summary>The file a test program is compiled as, so its imports find the staged modules.</summary>
        public string EntryPath { get; }

        internal ForeignLibraryHarness Harness()
        {
            (string cdylib, string staticlib, string[] native) = _frogsys.Value;
            // With MSVC the native binary links the DLL's import library, so the program and frogsys share the one
            // C runtime DLL, and the DLL's folder is put on the PATH (BoundedProcess.WindowsDllPath). Elsewhere it
            // links the staticlib and the system libraries rustc names.
            string importLibrary = cdylib + ".lib";
            IReadOnlyList<string> link = OperatingSystem.IsWindows() && File.Exists(importLibrary)
                ? [importLibrary]
                : [staticlib, .. native];
            return new ForeignLibraryHarness(options => options.Map("frogsys", cdylib), link);
        }

        private (string, string, string[]) BuildFrogsys()
        {
            string crate = Path.Combine(RepositoryRoot(), "Packages", "canon", "sys", "frogsys");
            string target = Path.Combine(_directory, "target");
            string? triple = ForeignToolchains.RustTarget;
            List<string> cargo = ["rustc", "--offline", "--release", "--lib", "--target-dir", target];
            if (triple is not null)
                cargo.AddRange(["--target", triple]);
            cargo.AddRange(["--", "--print", "native-static-libs"]);
            (int exitCode, string output, string error) = BoundedProcess.Run(ForeignToolchains.Cargo!, cargo, crate,
                TimeSpan.FromMinutes(5));
            Assert.True(exitCode == 0, $"frogsys did not build:{Environment.NewLine}{output}{Environment.NewLine}{error}");
            string line = (output + "\n" + error).Split('\n')
                .FirstOrDefault(text => text.Contains("native-static-libs:", StringComparison.Ordinal)) ?? string.Empty;
            string[] nativeLibraries = line.Length == 0
                ? []
                : line[(line.IndexOf("native-static-libs:", StringComparison.Ordinal) + "native-static-libs:".Length)..]
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string release = triple is null ? Path.Combine(target, "release") : Path.Combine(target, triple, "release");
            string cdylib = Path.Combine(release, OperatingSystem.IsWindows() ? "frogsys.dll"
                : OperatingSystem.IsMacOS() ? "libfrogsys.dylib" : "libfrogsys.so");
            string staticlib = Path.Combine(release,
                OperatingSystem.IsWindows() && triple is null ? "frogsys.lib" : "libfrogsys.a");
            Assert.True(File.Exists(cdylib) && File.Exists(staticlib), "cargo did not produce both crate types.");
            return (cdylib, staticlib, nativeLibraries);
        }

        private static string RepositoryRoot()
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
        }

        public void Dispose()
        {
            // Loaded libraries stay mapped for the process; a leftover folder is not a failure.
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
