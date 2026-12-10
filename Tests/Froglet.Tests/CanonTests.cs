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

    // ------------------------------------------------------------------------------------------------- canon.math

    [ForeignFact(ForeignRequirement.Cargo)]
    public void IntegerHelpersAndBigIntegersAgreeWithExactArithmetic()
    {
        Assert.Equal("""
            -3 -1 -4 2 -2 2 12
            4611686018427387904 445 976371285 3 3037000499 3
            0 -9223372036854775808 9223372036854775807 1000000000
            Ok(-1000000000000000000000) Err(Syntax(a digit, 2)) Err(Syntax(a digit, 2)) Err(Syntax(a digit, 1)) Ok(7)
            -987654320975308643097530864309753086431 987654321222222221122222222112222222211 -121932631137021795226185032733744855963362292333223746380111126352690
            Ok(-8000000072) Ok(-111111192011111119202098766241) Ok(-8000000073) Ok(12345597001234559699135801649)
            Ok(-3) Ok(-4) Err(DivisionByZero)
            1267650600228229401496703205376 265252859812191058636308480000000 33 1
            Ok(52601652673686724608000) Ok(0) 274877906944
            9999999999 10000000000 4
            Ok(445) Ok(781156298657593347)
            -9223372036854775808 1 1 Ok(9223372036854775807)
            1200000000000000000000 -5000 1 -1 true 1.2345678901234568E+29
            true division by zero
            11557273497909217179100931833126962991209560795805734489905062 665673494517849355193648264786703224745 true true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.math.{MathError, floorDiv, floorMod, gcd, lcm, powInt, powMod, isqrt, clamp, describeError};
            import canon.math.bigint.{BigInt, factorial, parseOrNull};

            fun big(text: String): BigInt {
                return match (BigInt.parse(text)) { Ok(v) => v, Err(e) => BigInt.zero() };
            }

            fun kernel(n: Int): Int {
                print(-7 / 2, -7 % 2, floorDiv(-7, 2), floorMod(-7, 3), floorMod(7, -3), gcd(-4, 6), lcm(4, 6));
                print(powInt(2, 62), powMod(4, 13, 497), powMod(2, 100, 1000000007), isqrt(15), isqrt(9223372036854775807), clamp(9, 0, 3));
                print(BigInt.of(0), BigInt.of(-9223372036854775807 - 1), BigInt.of(9223372036854775807), BigInt.of(1000000000));
                print(BigInt.parse("-1_000_000_000_000_000_000_000"), BigInt.parse("12a"), BigInt.parse("1__2"), BigInt.parse("-"), BigInt.parse("007"));
                BigInt a = big("123456789012345678901234567890");
                BigInt b = big("-987654321098765432109876543210987654321");
                print(a.plus(b), a.minus(b), a.times(b));
                print(b.divide(a), b.remainder(a), b.floorDiv(a), b.floorMod(a));
                print(BigInt.of(-7).divide(BigInt.of(2)), BigInt.of(-7).floorDiv(BigInt.of(2)), BigInt.of(7).divide(BigInt.zero()));
                print(BigInt.of(2).pow(100), factorial(30), factorial(30).digitCount(), factorial(0));
                BigInt f = factorial(40);
                BigInt g = factorial(25);
                print(f.divide(g), f.remainder(g), f.gcd(BigInt.of(2).pow(64)));
                print(big("99999999999999999999").sqrt(), big("100000000000000000000").sqrt(), BigInt.of(17).sqrt());
                print(BigInt.of(4).powMod(BigInt.of(13), BigInt.of(497)), BigInt.of(3).powMod(big("1000000000000"), big("1000000000000000003")));
                print(BigInt.of(-9223372036854775807 - 1).toIntOrNull() ?? 1, big("9223372036854775808").toIntOrNull() ?? 1, big("-9223372036854775809").toIntOrNull() ?? 1, big("9223372036854775807").toInt());
                print(BigInt.of(12).timesPowerOfTen(20), BigInt.of(-5).timesPowerOfTen(3), a.compareTo(b), b.compareTo(a), a.isEqual(big("123456789012345678901234567890")), a.toFloat());
                print(parseOrNull("x") == null, describeError(MathError.DivisionByZero));
                // A quotient checked by multiplying back, on a long division.
                BigInt x = big("31415926535897932384626433832795028841971693993751058209749445923078164062862089986280348253421170679");
                BigInt y = big("2718281828459045235360287471352662497757");
                BigInt q = match (x.divide(y)) { Ok(v) => v, Err(e) => BigInt.zero() };
                BigInt r = match (x.remainder(y)) { Ok(v) => v, Err(e) => BigInt.zero() };
                print(q, r, q.times(y).plus(r).isEqual(x), r.compareTo(y) < 0);
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void DecimalsParseRoundInEverySevenModesAndDivideAtAScale()
    {
        Assert.Equal("""
            Ok(12.50) Ok(-0.05) Ok(0.5) Ok(3) Ok(1500) Ok(0.00602)
            Err(Syntax(a digit, '.' or an exponent, 1)) Err(Syntax(a digit, 0)) Err(Syntax(a digit, 2)) Err(Syntax(a digit, 1)) Err(Syntax(a digit, '.' or an exponent, 3))
            2 -2 12.50 -7 Ok(0.1) Err(OutOfRange(inf is not a decimal number))
            60.02 Ok(8.57) 0.3 1.00
            Ok(0.3333) Ok(0) Err(DivisionByZero)
            HalfEven: 2 4 -2 3 -2 2
            HalfUp: 3 4 -3 3 -2 2
            HalfDown: 2 3 -2 3 -2 2
            Up: 3 4 -3 3 -3 2
            Down: 2 3 -2 2 -2 2
            Ceiling: 3 4 -2 3 -2 2
            Floor: 2 3 -3 2 -3 2
            2.34 2.36 1.500 1300
            12.5 100 0 -1.2
            0 true -1 1
            -12 12 0.1 -250 1000 0
            Ok(1.5) Ok(-1.5) -123456789012345678901.234567890123456789
            Ok(-0.334) Ok(-0.333) Ok(4.0) Ok(0)
            true -0.050 0.0050
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.text.number.{parseFloatOrNull};
            import canon.math.{MathError};
            import canon.math.bigint.{BigInt};
            import canon.math.decimal.{Decimal, Rounding, parseOrNull, parseOrZero};

            fun d(text: String): Decimal {
                return parseOrZero(text);
            }

            fun kernel(n: Int): Int {
                print(Decimal.parse("12.50"), Decimal.parse("-0.05"), Decimal.parse(".5"), Decimal.parse("3."), Decimal.parse("1.5e3"), Decimal.parse("6.02E-3"));
                print(Decimal.parse("1,5"), Decimal.parse(""), Decimal.parse("1e"), Decimal.parse("-"), Decimal.parse("1.2.3"));
                print(d("12.50").scale, d("1.5e3").scale, Decimal.ofUnscaled(1250, 2), Decimal.of(-7), Decimal.ofFloat(0.1), Decimal.ofFloat(parseFloatOrNull("inf") ?? 0.0));
                Decimal price = d("19.99");
                Decimal total = price.times(Decimal.of(3)).plus(d("0.05"));
                print(total, total.divide(Decimal.of(7), 2, Rounding.HalfEven), d("0.1").plus(d("0.2")), d("1.10").minus(d("0.1")));
                print(Decimal.of(1).divide(Decimal.of(3), 4, Rounding.HalfEven), Decimal.of(2).divide(Decimal.of(3), 0, Rounding.Down), Decimal.of(1).divide(Decimal.of(0), 2, Rounding.Up));
                List<Rounding> modes = [Rounding.HalfEven, Rounding.HalfUp, Rounding.HalfDown, Rounding.Up, Rounding.Down, Rounding.Ceiling, Rounding.Floor];
                List<String> values = ["2.5", "3.5", "-2.5", "2.51", "-2.49", "2.0"];
                for (m in modes) {
                    String line = "${m}:";
                    for (v in values) {
                        line = line + " " + d(v).setScale(0, m).toString();
                    }
                    print(line);
                }
                print(d("2.345").setScale(2, Rounding.HalfEven), d("2.355").setScale(2, Rounding.HalfEven), d("1.5").setScale(3, Rounding.Down), d("1250").setScale(-2, Rounding.HalfUp));
                print(d("12.500").stripTrailingZeros(), d("100").stripTrailingZeros(), d("0.000").stripTrailingZeros(), d("-1.20").stripTrailingZeros());
                print(d("1.0").compareTo(d("1.00")), d("1.0").isEqual(d("1.00")), d("-0.5").compareTo(d("0.1")), d("10").compareTo(d("9.99")));
                print(d("-12.7").toBigInt(), d("12.7").toBigInt(), d("0.1").toFloat(), d("-2.5e2").toFloat(), d("1e3"), d("0e5"));
                print(d("7.5").remainder(d("2")), d("-7.5").remainder(d("2")), d("123456789012345678901234567890.123456789").times(d("-0.000000001")));
                print(d("-1").divide(d("3"), 3, Rounding.Floor), d("-1").divide(d("3"), 3, Rounding.Ceiling), d("2").divide(d("0.5"), 1, Rounding.HalfEven), d("10").divide(d("4"), -1, Rounding.HalfEven));
                print(parseOrNull("x") == null, d("-0.050"), d("0.0050").negate().abs());
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void TheGeneratorFollowsLEcuyersStreamAndTheSystemGivesRandomBytes()
    {
        Assert.Equal("""
            [545508589, 1368065410, 1327943761, 3546985096, 951893194]
            Err(OutOfRange(a state is six numbers)) Err(OutOfRange(neither half of a state may be all zero)) Err(OutOfRange(state[0] must be in 0..4294967087))
            [734, 321, 887, 158, 480, 256, 997, 485] true false
            true true
            true true true
            true true
            10 true true 4
            16 16 true Ok([])
            true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.math.{MathError};
            import canon.math.random.{Random, randomBytes};

            fun kernel(n: Int): Int {
                Random reference = match (Random.fromState([12345, 12345, 12345, 12345, 12345, 12345])) { Ok(r) => r, Err(e) => Random.seeded(0) };
                List<Int> first = [];
                for (i in 0..5) { first.add(reference.next()); }
                print(first);
                print(Random.fromState([1, 2]), Random.fromState([0, 0, 0, 1, 1, 1]), Random.fromState([4294967087, 1, 1, 1, 1, 1]));
                var a = Random.seeded(42);
                var b = Random.seeded(42);
                var c = Random.seeded(43);
                List<Int> fromA = [];
                List<Int> fromB = [];
                List<Int> fromC = [];
                for (i in 0..8) { fromA.add(a.nextInt(1000)); fromB.add(b.nextInt(1000)); fromC.add(c.nextInt(1000)); }
                print(fromA, str(fromA) == str(fromB), str(fromA) == str(fromC));
                var saved = Random.seeded(-9223372036854775807);
                List<Int> state = saved.state();
                Int next1 = saved.nextInt(1000000);
                Random restored = match (Random.fromState(state)) { Ok(r) => r, Err(e) => Random.seeded(0) };
                print(next1 == restored.nextInt(1000000), str(Random.seeded(0).state()) == str(Random.seeded(0).state()));
                var r = Random.seeded(2026);
                List<Int> counts = [0, 0, 0, 0, 0, 0];
                Float sum = 0.0;
                Bool inside = true;
                for (i in 0..150) {
                    Int face = r.nextInt(6);
                    counts[face] = counts[face] + 1;
                    Float f = r.nextFloat();
                    sum = sum + f;
                    if (f < 0.0 || f >= 1.0) { inside = false; }
                    Int wide = r.nextInt(9000000000000000000);
                    if (wide < 0 || wide >= 9000000000000000000) { inside = false; }
                    Int ranged = r.nextRange(-5, 5);
                    if (ranged < -5 || ranged >= 5) { inside = false; }
                }
                Bool even = true;
                for (count in counts) { if (count < 10 || count > 45) { even = false; } }
                Float mean = sum / 150.0;
                print(even, inside, mean > 0.38 && mean < 0.62);
                Float g = 0.0;
                Float g2 = 0.0;
                for (i in 0..100) { Float x = r.nextGaussian(10.0, 2.0); g = g + x; g2 = g2 + x * x; }
                Float gm = g / 100.0;
                Float variance = g2 / 100.0 - gm * gm;
                print(gm > 9.4 && gm < 10.6, variance > 2.4 && variance < 5.6);
                List<Int> order = Random.seeded(5).permutation(10);
                List<Int> seen = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
                for (i in order) { seen[i] = seen[i] + 1; }
                print(order.length, str(seen) == "[1, 1, 1, 1, 1, 1, 1, 1, 1, 1]", str(Random.seeded(5).sample(10, 3)) == str(order[0:3]), Random.seeded(1).nextBytes(4).length);
                List<UInt8> none = [];
                List<UInt8> one = match (randomBytes(16)) { Ok(bytes) => bytes, Err(e) => none };
                List<UInt8> two = match (randomBytes(16)) { Ok(bytes) => bytes, Err(e) => none };
                print(one.length, two.length, str(one) != str(two), randomBytes(0));
                Bool systemWorks = match (Random.fromSystem()) { Ok(s) => s.nextInt(10) < 10, Err(e) => false };
                print(systemWorks);
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void UuidsVersionFourAndSevenParseAndSort()
    {
        Assert.Equal("""
            00000000-0000-0000-0000-000000000000 true 0
            Ok(f81d4fae-7dec-11d0-a765-00a0c91e6bf6) Ok(f81d4fae-7dec-11d0-a765-00a0c91e6bf6) Ok(f81d4fae-7dec-11d0-a765-00a0c91e6bf6)
            Err(Syntax(a hexadecimal digit, 0)) Err(Syntax('-', 8)) Err(Syntax(a UUID of 32 hexadecimal digits, 0))
            7a022f5a-39ba-4140-a9d8-464dc4293d0b 4 2 36
            7 1733800000000 0193ae88-7a00 -1 1 true
            true 1
            true true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.math.{MathError};
            import canon.math.random.{Random};
            import canon.math.uuid.{Uuid};

            fun kernel(n: Int): Int {
                print(Uuid.nil(), Uuid.nil().isNil(), Uuid.nil().version());
                print(Uuid.parse("{F81D4FAE-7DEC-11D0-A765-00A0C91E6BF6}"), Uuid.parse("urn:uuid:f81d4fae-7dec-11d0-a765-00a0c91e6bf6"), Uuid.parse("f81d4fae7dec11d0a76500a0c91e6bf6"));
                print(Uuid.parse("f81d4fae-7dec-11d0-a765-00a0c91e6bfz"), Uuid.parse("f81d4fae+7dec-11d0-a765-00a0c91e6bf6"), Uuid.parse("abc"));
                var random = Random.seeded(9);
                Uuid a = Uuid.v4With(random);
                print(a, a.version(), a.bytes[8] / 64, a.toString().length);
                Uuid t = Uuid.v7At(1733800000000, random);
                Uuid later = Uuid.v7At(1733800000001, random);
                print(t.version(), t.timestamp(), t.toString().substring(0, 13), t.compareTo(later), later.compareTo(t), t.isEqual(t));
                Uuid back = match (Uuid.parse(t.toString())) { Ok(u) => u, Err(e) => Uuid.nil() };
                print(back.isEqual(t), back.compareTo(Uuid.nil()));
                Bool v4ok = match (Uuid.v4()) { Ok(u) => u.version() == 4 && u.bytes[8] / 64 == 2, Err(e) => false };
                Bool v7ok = match (Uuid.v7()) { Ok(u) => u.version() == 7 && u.timestamp() > 1733800000000, Err(e) => false };
                print(v4ok, v7ok);
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------------- canon.time

    [ForeignFact(ForeignRequirement.Cargo)]
    public void SpansInstantsDatesAndOffsetsFollowIso8601()
    {
        Assert.Equal("""
            PT1H30M PT0.25S P2DT3S -PT5S PT0S PT0.000000001S
            Ok(PT1H30M) Ok(P2DT3.5S) Ok(-PT0.001S) Err(OutOfRange(years, months and weeks have no fixed length)) Err(Syntax(a number, 2)) Err(Syntax('P', 0))
            PT0.25S PT1.5S true 1.5 -1
            0 PT45M PT3S true
            Ok(2024-02-29) Err(OutOfRange(2023-02 has no day 29)) Err(OutOfRange(month 13 is not 1 to 12)) false true 28
            20067 2024-12-10 1970-01-01 1969-12-31 0000-01-01 Tuesday 4
            2024-02-29 2023-02-28 2022-12-15 2025-02-28 2024-11-30 345 365
            Ok(2024-12-10) Ok(2024-12-10) Err(Syntax(a two-digit month, 5)) Err(OutOfRange(2024-02 has no day 30)) Err(Syntax(the end of the date, 10)) 344
            Ok(09:30:00) Ok(23:59:59.5) Ok(23:59:59) Err(OutOfRange(24:0:0.0 is not a time of day)) 23:59:59.999999999 Err(OutOfRange(12:60:0.0 is not a time of day))
            2024-12-10T03:44:05.123Z 1733802245 123000000 1969-12-31T23:59:59.999Z 1970-01-01T00:00:00Z 1733802245123 999999999
            2024-12-10T03:44:06Z 2023-12-11T03:44:05.123Z 1733802245 true 0
            Ok(2024-12-10T09:30:00+01:00) Ok(2024-12-10T09:30:00+01:00) Ok(2024-12-10T00:00:00Z) Ok(2024-12-10T03:44:05.123456789Z) Ok(2024-12-10T09:30:00-05:30)
            Err(OutOfRange(an offset is at most 18 hours)) Err(Syntax('T' or a space, 10)) Err(Syntax(the end of the date-time, 25)) Ok(2024-12-10T03:44:05.123Z)
            2024-12-10T11:00:00+01:00 2024-12-10T08:30:00Z 2024-12-10T03:30:00-05:00 1733819400000 2025-03-10T09:30:00+01:00 2024-11-30T09:30:00+01:00
            Tuesday 10 December 2024 at 9:30 AM 2024-12-10T09:30:00.000+01:00 24/12/10 Tue Dec +0100 ' Tue, 10 Dec 2024 08:30:00 GMT
            Ok(2024-12-10T08:30:00Z) Err(Syntax(a month name, 8)) Err(Syntax(an HTTP date such as 'Tue, 10 Dec 2024 08:30:00 GMT', 0))
            true 0 PT0S 1969-12-31T23:59:59Z -0001-03-01 +10000-01-01
            expected a digit at byte 3 true 0 true
            true true true
            true false 49995000
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.time.{TimeError, TimeSpan, Instant, Date, TimeOfDay, DateTime, Stopwatch, Weekday, weekdayNumber, isLeapYear, daysInMonth, parseDateTime, parseDateTimeOrNull, parseHttpDate, localOffset, describeError};

            fun kernel(n: Int): Int {
                print(TimeSpan.ofMinutes(90), TimeSpan.ofMillis(250), TimeSpan.ofDays(2).plus(TimeSpan.ofSeconds(3)), TimeSpan.ofSeconds(-5), TimeSpan.zero(), TimeSpan.ofNanos(1));
                print(TimeSpan.parse("PT1H30M"), TimeSpan.parse("P2DT3.5S"), TimeSpan.parse("-PT0.001S"), TimeSpan.parse("P1M"), TimeSpan.parse("PT"), TimeSpan.parse("1H"));
                print(TimeSpan.ofDuration(250ms), TimeSpan.ofDuration(1.5s), TimeSpan.ofSeconds(3).toDuration() == 3s, TimeSpan.ofMillis(1500).toSecondsFloat(), TimeSpan.ofMillis(-1500).toSeconds());
                print(TimeSpan.ofHours(1).compareTo(TimeSpan.ofMinutes(60)), TimeSpan.ofHours(1).times(3).dividedBy(4), TimeSpan.ofSeconds(-3).abs(), TimeSpan.ofSeconds(1).minus(TimeSpan.ofSeconds(2)).isNegative());
                print(Date.of(2024, 2, 29), Date.of(2023, 2, 29), Date.of(2024, 13, 1), isLeapYear(1900), isLeapYear(2000), daysInMonth(2023, 2));
                Date d = Date(2024, 12, 10);
                print(d.toEpochDay(), Date.ofEpochDay(20067), Date.ofEpochDay(0), Date.ofEpochDay(-1), Date.ofEpochDay(-719528), d.weekday(), weekdayNumber(Date(1970, 1, 1).weekday()));
                print(Date(2024, 1, 31).plusMonths(1), Date(2023, 1, 31).plusMonths(1), Date(2024, 3, 15).plusMonths(-15), Date(2024, 2, 29).plusYears(1), d.plusDays(-10), d.dayOfYear(), Date(2023, 12, 31).dayOfYear());
                print(Date.parse("2024-12-10"), Date.parse("20241210"), Date.parse("2024-1-10"), Date.parse("2024-02-30"), Date.parse("2024-12-10x"), d.daysSince(Date(2024, 1, 1)));
                print(TimeOfDay.parse("09:30"), TimeOfDay.parse("23:59:59.5"), TimeOfDay.parse("235959"), TimeOfDay.parse("24:00"), TimeOfDay.ofNanoOfDay(-1), TimeOfDay.of(12, 60));
                Instant i = Instant.ofEpochMillis(1733802245123);
                print(i, i.seconds, i.nano, Instant.ofEpochMillis(-1), Instant.ofEpochSeconds(0), i.toEpochMillis(), Instant.ofEpochNanos(0, -1).nano);
                print(i.plus(TimeSpan.ofMillis(877)), i.minus(TimeSpan.ofDays(365)), i.since(Instant.epoch()).toSeconds(), i.isAfter(Instant.epoch()), i.compareTo(i));
                print(parseDateTime("2024-12-10T09:30:00+01:00"), parseDateTime("2024-12-10 09:30+01:00"), parseDateTime("2024-12-10"), parseDateTime("2024-12-10T03:44:05.123456789Z"), parseDateTime("2024-12-10T09:30:00-0530"));
                print(parseDateTime("2024-12-10T09:30:00+19:00"), parseDateTime("2024-12-10X09:30"), parseDateTime("2024-12-10T09:30:00+01:00junk"), Instant.parse("2024-12-10T04:44:05.123+01:00"));
                DateTime meeting = parseDateTimeOrNull("2024-12-10T09:30:00+01:00") ?? DateTime.epoch();
                print(meeting.plus(TimeSpan.ofMinutes(90)), meeting.toUtc(), meeting.atOffset(-18000), meeting.toInstant().toEpochMillis(), meeting.plusMonths(3), meeting.plusDays(-10));
                print(meeting.format("EEEE d MMMM yyyy 'at' h:mm a"), meeting.format("yyyy-MM-dd'T'HH:mm:ss.SSSXXX"), meeting.format("yy/M/d EEE MMM xx ''"), meeting.toHttpDate());
                print(parseHttpDate("Tue, 10 Dec 2024 08:30:00 GMT"), parseHttpDate("Tue, 10 Foo 2024 08:30:00 GMT"), parseHttpDate("x"));
                DateTime a = parseDateTimeOrNull("2024-12-10T09:30:00+01:00") ?? DateTime.epoch();
                DateTime b = parseDateTimeOrNull("2024-12-10T08:30:00Z") ?? DateTime.epoch();
                print(a.isEqual(b), a.compareTo(b), a.since(b), DateTime.ofInstant(Instant.ofEpochSeconds(-1), 0), Date(-1, 3, 1), Date(10000, 1, 1));
                print(describeError(TimeError.Syntax("a digit", 3)), Instant.now().isAfter(i), DateTime.nowUtc().offsetSeconds, Date.todayUtc().year >= 2024);
                Int offset = localOffset(i);
                print(offset >= -50400 && offset <= 50400, offset % 900 == 0, i.toLocal().toInstant().isEqual(i));
                var watch = Stopwatch.start();
                Int spin = 0;
                for (k in 0..10000) { spin = spin + k; }
                print(watch.elapsed().nanos >= 0, watch.lap().isNegative(), spin);
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------------- canon.data
    [ForeignFact(ForeignRequirement.Cargo)]
    public void JsonIsReadStrictlyAndWrittenBack()
    {
        Assert.Equal("""
            {"name":"frog","legs":4,"tags":["green",true,null,-0.5,1000.0]}
            [] {} 0 -12 9223372036854775807 -9223372036854775808 9223372036854776000.0 1.0 0.0025
            "a\"b\\c/d\n\té🐸" "\u0001"
            error 1:1: expected a value, found the end of the text error 1:4: expected a value error 1:6: expected ':' error 1:4: expected ',' or ']' error 1:2: unexpected text after the value error 1:3: expected a digit after '.' error 1:2: expected a digit error 1:1: expected a value error 1:5: unterminated string error 1:3: unknown escape
            error 1:8: a high surrogate must be followed by a low one error 1:8: a low surrogate without a high one error 2:2: unexpected text after the value error 4:1: expected a value error 1:1: expected a value error 1:3: a control character must be escaped in a string
            {"a":2} [1]
            error 1:502: nested more than 500 levels
            443 x true true 0.25 2
            {
              "server": {
                "ports": [
                  80,
                  443
                ],
                "host": "x"
              },
              "ok": true,
              "ratio": 0.25
            }
            {"name":"toad","ports":[80],"none":null} [name, ports, pi, none] true false {"name":"toad","ports":[80],"none":null} 3
            true false false true
            "a\"b\n\u0001é" 1.0 0.1 -2.5 10000000000000000000000.0 ["x","y"] [false]
            true 3 true true true true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.data.{Value, Kind, DataError, describeError, quoteJson, jsonFloat};
            import canon.text.{fromCodePoint};
            include canon.data.json as json;

            fun show(text: String): String {
                return match (json.parse(text)) {
                    Ok(value) => json.stringify(value),
                    Err(error) => "error " + describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                print(show("{\"name\": \"frog\", \"legs\": 4, \"tags\": [\"green\", true, null, -0.5, 1e3]}"));
                print(show(" [ ] "), show("{}"), show("0"), show("-12"), show("9223372036854775807"), show("-9223372036854775808"), show("9223372036854775808"), show("1.0"), show("2.5E-3"));
                print(show("\"a\\\"b\\\\c\\/d\\n\\t\\u00e9\\ud83d\\udc38\""), show("\"\\u0001\""));
                print(show(""), show("[1,]"), show("{\"a\" 1}"), show("[1 2]"), show("01"), show("1."), show("-"), show("tru"), show("\"abc"), show("\"\\x\""));
                print(show("\"\\ud83d\""), show("\"\\udc38\""), show("{\"a\":1}\n x"), show("[\n1,\n2,\n]"), show("'a'"), show("\"a\tb\""));
                print(show("{\"a\": 1, \"a\": 2}"), show(fromCodePoint(65279) + "[1]"));
                String deep = "";
                for (i in 0..600) { deep = deep + "["; }
                print(show(deep));
                Value v = json.parseOrNull("{\"server\": {\"ports\": [80, 443], \"host\": \"x\"}, \"ok\": true, \"ratio\": 0.25}") ?? Value.ofNull();
                print(v.find("server.ports[1]")?.asInt() ?? -1, v.find("server.host")?.asString() ?? "-", v.find("server.ports[9]") == null, v.find("ok")?.asBool() ?? false, v.get("ratio")?.asFloat() ?? -1.0, v.find("server.ports")?.length() ?? -1);
                print(json.pretty(v));
                var built = Value.object().set("name", Value.ofString("frog")).set("ports", Value.array().add(Value.ofInt(80))).set("pi", Value.ofFloat(3.0)).set("none", Value.ofNull());
                built.set("name", Value.ofString("toad"));
                print(built, built.keys(), built.remove("pi"), built.remove("pi"), built, built.length());
                Value again = json.parseOrNull(json.stringify(v)) ?? Value.ofNull();
                Value ba = json.parseOrNull("{\"b\":1,\"a\":2}") ?? v;
                Value ab = json.parseOrNull("{\"a\":2,\"b\":1}") ?? v;
                print(again.isEqual(v), v.isEqual(built), Value.ofInt(1).isEqual(Value.ofFloat(1.0)), ba.isEqual(ab));
                print(quoteJson("a\"b\n" + fromCodePoint(1) + "é"), jsonFloat(1.0), jsonFloat(0.1), jsonFloat(-2.5), jsonFloat(10000000000000000000000.0), Value.ofStrings(["x", "y"]), Value.arrayOf([Value.ofBool(false)]));
                print(Value.ofString("s").asInt() == null, Value.ofInt(3).asFloat() ?? -1.0, Value.ofNull().isNull(), Value.array().at(0) == null, Value.ofInt(1).get("x") == null, v.kind == Kind.Object);
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void CsvFieldsQuoteSeparatorsAndLineBreaks()
    {
        Assert.Equal(""""
            [[a, b, c], [1, 2, 3]] [[a, b], [1, 2]] [] [] [[x]]
            [[a,b, say "hi", line
            break], [z]] [[, , ]] [[a,  b , c]] [[é, ü	1]]
            [[a, b], [1, 2]] error 1:1: a quoted field is not closed error 1:4: expected a separator or the end of the line after a quoted field [[a"b, c]] error the separator must be one ASCII character other than a quote or a line break
            3 spider, big 4  none none [4, 8, ]
            error row 2 has 2 fields, the header 1
            true
            a,"b,c"
            "say ""hi""",
            " pad","line
            break"

            [[a, b,c], [say "hi", ], [ pad, line
            break]] "x;y" x;y true
            ok 0
            """".ReplaceLineEndings("\n"), Run(""""
            import canon.data.{DataError, describeError};
            include canon.data.csv as csv;

            fun show(text: String, separator: String): String {
                return match (csv.parse(text, separator)) {
                    Ok(rows) => str(rows),
                    Err(error) => "error " + describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                print(show("a,b,c\n1,2,3\n", ","), show("a,b\r\n1,2", ","), show("", ","), show("\n\n", ","), show("x", ","));
                print(show("\"a,b\",\"say \"\"hi\"\"\",\"line\nbreak\"\nz", ","), show(",,\n", ","), show("a, b ,c", ","), show("é;ü\t1", ";"));
                print(show("a\tb\n1\t2", "\t"), show("\"open", ","), show("\"a\"x,b", ","), show("a\"b,c", ","), show("a", "ab"));
                match (csv.parseWithHeader("name,legs\nfrog,4\n\"spider, big\",8\nant\n", ",")) {
                    Ok(table) => print(table.length(), table.get(1, "name") ?? "-", table.get(0, "legs") ?? "-", table.get(2, "legs") ?? "-", table.get(5, "legs") ?? "none", table.get(0, "x") ?? "none", table.columnValues("legs")),
                    Err(error) => print("error", describeError(error))
                }
                match (csv.parseWithHeader("a\n1,2", ",")) {
                    Ok(table) => print(table.length()),
                    Err(error) => print("error", describeError(error))
                }
                List<List<String>> none = [];
                String text = csv.format([["a", "b,c"], ["say \"hi\"", ""], [" pad", "line\nbreak"]], ",", "\r\n");
                print(csv.format([["a", "b"], ["c", "d"]], ",", "\r\n") == "a,b\r\nc,d\r\n");
                print(csv.format([["a", "b,c"], ["say \"hi\"", ""], [" pad", "line\nbreak"]], ",", "\n"));
                print(show(text, ","), csv.quoteField("x;y", ";"), csv.quoteField("x;y", ","), csv.format(none, ",", "\n") == "");
                return 0;
            }
            """"));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void IniSectionsAndKeysRoundTrip()
    {
        Assert.Equal("""
            {"name":"frog","title":"  padded  ","server":{"port":"9090","host":"localhost"},"client":{"url":"http://x/?a=b"}}
            error 1:1: expected a section name in '[' and ']' error 1:1: expected 'key = value' error 1:1: expected 'key = value' {} {"a":{"k":"v"}}
            9090 http://x/?a=b   padded  
            name = frog
            title = "  padded  "

            [server]
            port = 9090
            host = localhost

            [client]
            url = http://x/?a=b

            true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.data.{Value, DataError, describeError};
            include canon.data.ini as ini;

            fun show(text: String): String {
                return match (ini.parse(text)) {
                    Ok(value) => str(value),
                    Err(error) => "error " + describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                String text = "; settings\nname = frog\r\ntitle: \"  padded  \"\n\n[server]\nport = 8080\nhost=localhost\n# again\n[client]\nurl = http://x/?a=b\n[server]\nport = 9090\n";
                print(show(text));
                print(show("[open"), show("novalue"), show("= x"), show(""), show("[a]\n[a]\nk = v"));
                Value v = ini.parseOrNull(text) ?? Value.ofNull();
                print(v.find("server.port")?.asString() ?? "-", v.find("client.url")?.asString() ?? "-", v.get("title")?.asString() ?? "-");
                print(ini.format(v));
                Value back = ini.parseOrNull(ini.format(v)) ?? Value.ofNull();
                print(back.isEqual(v));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void TomlReadsTheWholeSpecificationAndRefusesRedefinitions()
    {
        Assert.Equal("""
            {"title":"TOML \"example\"","owner":{"name":"Tom Preston-Werner","dob":"1979-05-27T07:32:00-08:00"},"database":{"enabled":true,"ports":[8000,8001,8002],"data":[["delta","phi"],[3.14]],"temp_targets":{"cpu":79.5,"case":72.0}},"servers":{"alpha":{"ip":"10.0.0.1"}},"products":[{"name":"Hammer","sku":738594937},{},{"name":"Nail","color":"gray"}]}
            {"a":{"b":{"c":1},"d":2},"quoted key":3,"lit":4,"site":{"google.com":true}}
            {"hex":3735928559,"oct":493,"bin":13,"big":1000000,"neg":-17,"pos":3,"zero":0,"f1":0.0000000000000000000000000000000006626,"f2":-0.01,"f3":50000000000000000000000.0,"f4":1000.5,"sinf":null,"snan":null}
            {"s1":"Rosesare red","s2":"C:\\path\\","s3":"tab\there é 🐸","s4":"two \"\"quotes\"","s5":"C:\\Users"}
            {"ld":"1979-05-27","lt":"07:32:00.999","ldt":"1979-05-27 07:32:00","odt":"1979-05-27T00:32:00.999999Z"}
            {"arr":[1,2],"empty":[],"mixed":[1,"a",{"x":1}]}
            error 2:6: the key 'a' is defined twice error 2:4: the table 't' is defined twice error 2:6: the table 'a.b' is defined twice error 1:7: a number may not start with 0 error 1:9: '_' must be between two digits error 1:7: '_' must be between two digits error 1:7: a '.' needs digits on both sides error 1:10: unterminated string error 1:7: expected the end of the line
            error 1:12: expected a key error 3:6: the table 'a.b' is defined twice error 2:4: the table 'a' is defined twice error 1:1: expected a key error 1:7: unknown escape error 1:8: not a number: tru error 1:2: expected '='
            8001 gray 10.0.0.1 3
            title = "TOML \"example\""

            [owner]
            name = "Tom Preston-Werner"
            dob = "1979-05-27T07:32:00-08:00"

            [database]
            enabled = true
            ports = [8000, 8001, 8002]
            data = [["delta", "phi"], [3.14]]

            [database.temp_targets]
            cpu = 79.5
            case = 72.0

            [servers]

            [servers.alpha]
            ip = "10.0.0.1"

            [[products]]
            name = "Hammer"
            sku = 738594937

            [[products]]

            [[products]]
            name = "Nail"
            color = "gray"

            true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.data.{Value, DataError, describeError};
            include canon.data.toml as toml;
            include canon.data.json as json;

            fun show(text: String): String {
                return match (toml.parse(text)) {
                    Ok(value) => json.stringify(value),
                    Err(error) => "error " + describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                String doc = "# A config\ntitle = \"TOML \\\"example\\\"\"\n\n[owner]\nname = 'Tom Preston-Werner'\ndob = 1979-05-27T07:32:00-08:00\n\n[database]\nenabled = true\nports = [ 8000, 8001, 8002 ]\ndata = [ [\"delta\", \"phi\"], [3.14] ]\ntemp_targets = { cpu = 79.5, case = 72.0 }\n\n[servers.alpha]\nip = \"10.0.0.1\"\n\n[[products]]\nname = \"Hammer\"\nsku = 738594937\n\n[[products]]  # empty\n\n[[products]]\nname = \"Nail\"\ncolor = \"gray\"\n";
                print(show(doc));
                print(show("a.b.c = 1\na.d = 2\n\"quoted key\" = 3\n'lit' = 4\nsite.\"google.com\" = true"));
                print(show("hex = 0xDEAD_beef\noct = 0o755\nbin = 0b1101\nbig = 1_000_000\nneg = -17\npos = +3\nzero = 0\nf1 = 6.626e-34\nf2 = -0.01\nf3 = 5e+22\nf4 = 1_000.5\nsinf = -inf\nsnan = nan"));
                print(show("s1 = \"\"\"\nRoses\\\n    are red\"\"\"\ns2 = '''\nC:\\path\\'''\ns3 = \"tab\\there \\u00e9 \\U0001F438\"\ns4 = \"\"\"two \"\"quotes\"\"\"\"\ns5 = 'C:\\Users'"));
                print(show("ld = 1979-05-27\nlt = 07:32:00.999\nldt = 1979-05-27 07:32:00\nodt = 1979-05-27T00:32:00.999999Z"));
                print(show("arr = [\n  1, # one\n  2,\n]\nempty = []\nmixed = [1, \"a\", {x = 1}]"));
                print(show("a = 1\na = 2"), show("[t]\n[t]"), show("a.b = 1\n[a.b]"), show("x = 01"), show("x = 1__0"), show("x = _1"), show("x = 1."), show("x = \"open"), show("x = 1 y = 2"));
                print(show("x = {a = 1,}"), show("[a]\nb = 1\n[a.b]"), show("[[a]]\n[a]"), show("= 1"), show("x = \"\\q\""), show("x = tru"), show("x"));
                Value v = toml.parseOrNull(doc) ?? Value.ofNull();
                print(v.find("database.ports[1]")?.asInt() ?? -1, v.find("products[2].color")?.asString() ?? "-", v.find("servers.alpha.ip")?.asString() ?? "-", v.find("products")?.length() ?? -1);
                String written = toml.format(v);
                print(written);
                Value back = toml.parseOrNull(written) ?? Value.ofNull();
                print(back.isEqual(v));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void XmlElementsEntitiesAndCdataNeverExpandDeclarations()
    {
        Assert.Equal("""
            <frogs count="2"><frog name="Kassina" legs="4">jumps &amp; swims</frog><frog name="Pipa &quot;flat&quot;">&lt;raw&gt; &amp; text</frog><!-- inside --><empty/><text>café 🐸 &lt;b&gt;</text></frogs>
            frogs 2 4 2 4
            Pipa "flat" <raw> & text café 🐸 <b> true true
            <frogs count="2">
              <frog name="Kassina" legs="4">jumps &amp; swims</frog>
              <frog name="Pipa &quot;flat&quot;">&lt;raw&gt; &amp; text</frog>
              <!-- inside -->
              <empty/>
              <text>café 🐸 &lt;b&gt;</text>
            </frogs>
            error 1:4: the element 'a' is not closed error 1:7: expected '</a>', found '</b>' error 1:6: expected a quoted attribute value error 1:15: the attribute 'x' is given twice error 1:4: unknown entity '&nope;' error 1:4: '&#0;' is not a character error 1:5: unexpected text after the root element error 1:1: expected the root element error 1:7: '<' is not allowed in an attribute value error 1:1: expected the root element
            <a><b> x </b></a> Ok(<a>
              <b/>
            </a>)
            <svg width="20" note="a &quot;q&quot; &lt;&amp;&gt;&#10;"><rect x="1"/>1 &lt; 2<!-- c --></svg> a&lt;b&amp;c&gt; &quot;x&quot;
            true a "q" <&>
             3 true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.data.{DataError, describeError};
            import canon.data.xml.{XmlNode, NodeKind};
            include canon.data.xml as xml;

            fun show(text: String): String {
                return match (xml.parse(text, false)) {
                    Ok(node) => node.toString(),
                    Err(error) => "error " + describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                String doc = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE frogs [ <!ENTITY lol \"lol\"> ]>\n<!-- a list -->\n<frogs count='2'>\n  <frog name=\"Kassina\" legs=\"4\">jumps &amp; swims</frog>\n  <frog name=\"Pipa &quot;flat&quot;\"><![CDATA[<raw> & text]]></frog>\n  <!-- inside -->\n  <empty/>\n  <?pi data?>\n  <text>caf&#233; &#x1F438; &lt;b&gt;</text>\n</frogs>\n";
                print(show(doc));
                XmlNode root = xml.parseOrNull(doc) ?? XmlNode.element("none");
                print(root.name, root.attribute("count") ?? "-", root.elements().length, root.childrenNamed("frog").length, root.child("frog")?.attribute("legs") ?? "-");
                print(root.childrenNamed("frog")[1].attribute("name") ?? "-", root.childrenNamed("frog")[1].textContent(), root.child("text")?.textContent() ?? "-", root.child("nope") == null, root.attribute("x") == null);
                print(root.pretty("  "));
                print(show("<a>"), show("<a></b>"), show("<a x=1/>"), show("<a x='1' x='2'/>"), show("<a>&nope;</a>"), show("<a>&#0;</a>"), show("<a/><b/>"), show("text"), show("<a x='<'/>"), show(""));
                print(show("<a>\n  <b> x </b>\n</a>"), xml.parse("<a>\n  <b/>\n</a>", true));
                var built = XmlNode.element("svg").setAttribute("width", "10").setAttribute("note", "a \"q\" <&>\n");
                built.append(XmlNode.element("rect").setAttribute("x", "1")).appendText("1 < 2").append(XmlNode.comment(" c "));
                built.setAttribute("width", "20");
                print(built, xml.escapeText("a<b&c>"), xml.escapeAttribute("\"x\""));
                XmlNode back = xml.parseOrNull(built.toString()) ?? XmlNode.element("none");
                print(back.toString() == built.toString(), back.attribute("note") ?? "-", back.children.length, back.children[2].kind == NodeKind.Comment);
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------------ canon.regex
    [ForeignFact(ForeignRequirement.Cargo)]
    public void PatternsMatchWithoutBacktrackingInLinearTime()
    {
        Assert.Equal("""
            bbb@2 abc@4 a
            c@1 color@4 c@3 none
            234@3 xyz@3 -az@1 cat@7 cat@7 @0
            hello@4 abc@3 été@3 Ж@0 abc@1
            abcd@0 a@0 aa@0 <a><b>@0 <a>@0 🐸🐸@1
            4 2024-12 2024 12 absent 3 10
            2025-01-31 31 Match(15..25: 2025-01-31) true
            [1, 22, 333] [, aa, , ] [it, s, 3, frogs] [, , ]
            12/2024 to 01/2025 world hello $ hello world f0o
            [a, b, c, , d] [abc] [a, b]
            true false true true 1\+1=2\?\ \(a\|b\)\ \$5
            unclosed group at 1 unmatched ')' at 1 unclosed class '[' at 0 nothing to repeat at 0 a repetition of a repetition at 2 a backreference at 0: this engine does not backtrack lookahead at 0: this engine does not backtrack lookbehind at 0: this engine does not backtrack a repetition {n,m} with m below n at 1 a repetition count above 1000 a range out of order at 3 unknown escape at 0
            the group name 'n' is used twice at 10 unknown group kind '(?' at 0 ok a{,3}@0 x{@0 /\d/
            false false false true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.regex.{Regex, Match, RegexError, describeError, escape, compileOrNull};

            fun re(pattern: String, flags: String): Regex {
                return compileOrNull(pattern, flags) ?? (compileOrNull("x", "") ?? Regex());
            }

            fun first(pattern: String, flags: String, text: String): String {
                return match (Regex.compile(pattern, flags)) {
                    Ok(regex) => describe(regex.find(text, 0)),
                    Err(error) => "error " + describeError(error)
                };
            }

            fun describe(found: Match?): String {
                if (found == null) {
                    return "none";
                }
                return found.text() + "@" + str(found.start);
            }

            fun all(pattern: String, text: String): List<String> {
                List<String> texts = [];
                for (m in re(pattern, "").findAll(text)) {
                    texts.add(m.text());
                }
                return texts;
            }

            fun compiles(pattern: String): String {
                return match (Regex.compile(pattern, "")) {
                    Ok(regex) => "ok",
                    Err(error) => describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                print(first("b+", "", "aabbbc"), first("a.c", "", "xa\ncabc"), first("a.c", "s", "xa\ncabc"), first("colou?r", "", "the color red"), first("^c", "m", "ab\ncd"), first("^c", "", "ab\ncd"));
                print(first("\\d{2,3}", "", "a1b2345"), first("[^a-c]+", "", "abcxyzab"), first("[a\\-z]+", "", "q-az"), first("\\bcat\\b", "", "concat cat"), first("\\Bcat", "", "cat concat"), first("x*", "", "abc"));
                print(first("HELLO", "i", "say hello"), first("[A-Z]+", "i", "123abc"), first("ÉTÉ", "i", "un été"), first("ж", "i", "Ж"), first("a b # comment\n c", "x", "xabc"));
                print(first("(a|ab)(c|bcd)(d*)", "", "abcd"), first("a+?", "", "aaa"), first("a{2}?", "", "aaaa"), first("<.+>", "", "<a><b>"), first("<.+?>", "", "<a><b>"), first("\\u{1F438}+", "", "x🐸🐸y"));
                Regex date = re("(?<year>\\d{4})-(?<month>\\d{2})(-(\\d{2}))?", "");
                Match m = date.find("on 2024-12 and 2025-01-31", 0) ?? Match();
                print(m.groupCount(), m.group(0) ?? "-", m.named("year") ?? "-", m.named("month") ?? "-", m.group(3) ?? "absent", m.groupStart(1), m.groupEnd(2));
                Match second = date.find("on 2024-12 and 2025-01-31", 5) ?? Match();
                print(second.text(), second.group(4) ?? "-", second, date.find("no dates", 0) == null);
                print(all("\\d+", "a1b22c333"), all("a*", "baac"), all("\\w+", "it's 3 frogs"), all("", "ab"));
                print(date.replace("2024-12 to 2025-01-31", "\${month}/\${year}"), re("(\\w+) (\\w+)", "").replace("hello world", "$2 $1 $$ $0"), re("o", "").replaceFirst("foo", "0"));
                print(re(",\\s*", "").split("a, b,c,,  d"), re("x", "").split("abc"), re("", "").split("ab"));
                print(re("\\d+", "").matchesAll("123"), re("\\d+", "").matchesAll("12a"), re("a|ab", "").matchesAll("ab"), re("x?", "").isMatch(""), escape("1+1=2? (a|b) $5"));
                print(compiles("a("), compiles("a)"), compiles("[a-"), compiles("*a"), compiles("a**"), compiles("\\1"), compiles("(?=a)"), compiles("(?<!a)"), compiles("a{3,2}"), compiles("a{2000}"), compiles("[z-a]"), compiles("\\q"));
                print(compiles("(?<n>a)(?<n>b)"), compiles("(?x"), compiles("a{,3}"), first("a{,3}", "", "a{,3}"), first("x{", "", "x{"), re("\\d", "").toString());
                // A pattern that makes a backtracking engine run for 2^n steps: here it is linear.
                String many = "";
                for (i in 0..30) {
                    many = many + "a";
                }
                print(re("(a+)+$", "").isMatch(many + "!"), re("(a|aa)*b", "").isMatch(many), re("(x+x+)+y", "").isMatch("xxxxxxxxxxxxxxxxxxxxxxxx"), re("(a*)*b", "").find(many, 0) == null);
                return 0;
            }
            """));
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
