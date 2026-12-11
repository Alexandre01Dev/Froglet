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
[Collection(CanonCollection.Name)]
public sealed class CanonTests(CanonTests.Canon canon)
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
            true true true true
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
                // CRLF by default (RFC 4180); lineEnding, the third argument, replaces it.
                print(csv.format([["a", "b"], ["c", "d"]], ",", "\r\n") == "a,b\r\nc,d\r\n", csv.format([["a", "b"], ["c", "d"]]) == "a,b\r\nc,d\r\n", csv.format([["a", "b"]], ";") == "a;b\r\n", csv.format([["a"], ["b"]], ",", "|") == "a|b|");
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

    /// <summary>
    /// findAll is linear in the text, matches included: it used to find each match's code point by scanning the
    /// offsets from the start, so 100,000 matches cost five billion steps, far past the VM's budget of a billion
    /// instructions (natively, 10 MB of words took longer than fifteen minutes).
    /// </summary>
    [ForeignFact(ForeignRequirement.Cargo)]
    public void FindAllIsLinearInTheNumberOfMatches()
    {
        Assert.Equal("100000 100009\nok 0", Run("""
            import canon.regex.{Regex, Match, compileOrNull};
            import canon.text.{repeat};

            fun kernel(n: Int): Int {
                String text = repeat("é", 10) + repeat("x", 100000);
                Regex x = compileOrNull("x", "") ?? Regex();
                List<Match> all = x.findAll(text);
                print(all.length, all[all.length - 1].start);
                return 0;
            }
            """));
    }

    // --------------------------------------------------------------------------- canon.math.bits and canon.crypto
    [ForeignFact(ForeignRequirement.Cargo)]
    public void WordOperationsWithoutBitOperatorsAndSha1FollowFips180()
    {
        Assert.Equal("""
            4026593280 65535 65280 4294967295 0 255
            2147483648 2147483648 15 1 878082066 2014458966 305419896
            1 32 0 [18, 52, 86, 120]
            4026593280 65535 1412567294 85 10
            [127, 159, 77, 81, 88] Hello
            a9993e364706816aba3e25717850c26c9cd0d89d
            da39a3ee5e6b4b0d3255bfef95601890afd80709
            84983e441c3bd26ebaae4aa1f95129e5e54670f1
            b37a4f2cc0624f1690f64606cf385945b2bec4ea 20
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.math.bits.{and32, or32, xor32, not32, shl32, shr32, rotl32, rotr32, add32, popCount32, Bits, wordToBytes};
            import canon.crypto.{sha1, sha1Hex};

            fun kernel(n: Int): Int {
                print(and32(4042322160, 4278255360), or32(61680, 3855), xor32(61680, 4080), not32(0), not32(4294967295), and32(-1, 255));
                print(shl32(1, 31), shl32(3, 31), shr32(4294967295, 28), rotl32(2147483648, 1), rotl32(305419896, 8), rotr32(305419896, 8), rotl32(305419896, 0));
                print(add32(4294967295, 2), popCount32(4294967295), popCount32(0), wordToBytes(305419896));
                var bits = Bits();
                print(bits.and32(4042322160, 4278255360), bits.or32(61680, 3855), bits.xor32(2882400001, 4294967295), bits.xor8(170, 255), bits.and8(170, 15));
                List<UInt8> data = toUtf8("Hello");
                List<UInt8> mask = [55, 250, 33, 61];
                List<UInt8> masked = bits.xorBytes(data, mask);
                print(masked, fromUtf8(bits.xorBytes(masked, mask)));
                print(sha1Hex(toUtf8("abc")));
                print(sha1Hex(toUtf8("")));
                print(sha1Hex(toUtf8("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq")));
                print(sha1Hex(toUtf8("dGhlIHNhbXBsZSBub25jZQ==258EAFA5-E914-47DA-95CA-C5AB0DC85B11")), sha1(toUtf8("x")).length);
                return 0;
            }
            """));
    }

    // -------------------------------------------------------------------------------------------------- canon.net
    [ForeignFact(ForeignRequirement.Cargo)]
    public void AddressesParseAndPrintAndTcpAndUdpCarryBytesOnLoopback()
    {
        Assert.Equal("""
            192.168.0.1 ::1 ::1 2001:db8::1:0:0:1 2001:db8::1:0:0:1 ::ffff:10.0.0.1 fe80::1 :: 1:: 2001:db8:0:1:1:1:1:1
            bad bad bad bad bad bad bad bad bad
            4L 4P 4P 4 4K 6L 6P 6K 4U
            localhost 8080 localhost:8080 ::1 443 [::1]:443 1.2.3.4 0 1.2.3.4:0 the port of 'x:65536': not valid the address '::1:80': not valid the address 'x': not valid the address '[::1]': not valid
            true true false text the address 'x': not valid
            1 127.0.0.1
            unresolved
            true
            HELLO frog|second line|last without newline|true 1234 5678 127.0.0.1 true
            TimedOut / TimedOut
            not connected true
            listening on 127.0.0.1:0: the connection is closed 0
            ping true pon
            listening on 127.0.0.1:70000: not valid unbound
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.net.{IpAddress, SocketAddress, parseSocketAddress, formatSocketAddress, resolve, TcpServer, TcpStream,
                UdpEndpoint, Datagram, NetError, describeError};

            fun ip(text: String): String {
                return match (IpAddress.parse(text)) {
                    Ok(address) => address.toString(),
                    Err(error) => "bad"
                };
            }

            fun flags(text: String): String {
                return match (IpAddress.parse(text)) {
                    Ok(a) => "${a.version()}${if (a.isLoopback()) "L" else ""}${if (a.isPrivate()) "P" else ""}${if (a.isLinkLocal()) "K" else ""}${if (a.isUnspecified()) "U" else ""}",
                    Err(error) => "bad"
                };
            }

            fun kind(error: NetError): String {
                return match (error) {
                    NetError.Unreachable(what) => "Unreachable",
                    NetError.TimedOut(what) => "TimedOut",
                    NetError.Closed(what) => "Closed",
                    NetError.Invalid(what) => "Invalid",
                    NetError.Denied(what) => "Denied",
                    NetError.Tls(what, why) => "Tls " + why,
                    NetError.Io(what, message) => "Io " + message
                };
            }

            fun resolved(host: String): Result<String, NetError> {
                List<IpAddress> found = resolve(host)?;
                return Ok("${found.length} ${found[0].toString()}");
            }

            fun same(text: String, bytes: List<Int>): String {
                return match (IpAddress.parse(text)) {
                    Ok(a) => match (IpAddress.ofBytes(bytes)) {
                        Ok(b) => str(a.isEqual(b)),
                        Err(error) => "bytes " + describeError(error)
                    },
                    Err(error) => "text " + describeError(error)
                };
            }

            fun sa(text: String): String {
                return match (parseSocketAddress(text)) {
                    Ok(address) => address.host + " " + str(address.port) + " " + formatSocketAddress(address),
                    Err(error) => describeError(error)
                };
            }

            fun conversation(server: TcpServer): Result<String, NetError> {
                using var client = TcpStream.connect("127.0.0.1", server.port(), 2000)? {
                    using var peer = server.accept(2000)? {
                        client.setNoDelay(true)?;
                        peer.setTimeouts(2000, 2000)?;
                        client.writeText("HELLO frog\r\nsecond line\nlast without newline")?;
                        client.shutdownWrite()?;
                        String first = peer.readLine()? ?? "-";
                        String second = peer.readLine()? ?? "-";
                        String third = peer.readLine()? ?? "-";
                        String? fourth = peer.readLine()?;
                        peer.writeText("12345678")?;
                        peer.dispose();
                        List<UInt8> four = client.readExact(4)?;
                        List<UInt8> rest = client.readAll()?;
                        SocketAddress local = client.localAddress()?;
                        SocketAddress remote = client.peerAddress()?;
                        return Ok("${first}|${second}|${third}|${fourth == null} ${fromUtf8(four)} ${fromUtf8(rest)} ${local.host} ${remote.port == server.port()}");
                    }
                }
            }

            fun datagrams(): Result<String, NetError> {
                using var a = UdpEndpoint.bind("127.0.0.1", 0)? {
                    using var b = UdpEndpoint.bind("127.0.0.1", 0)? {
                        b.setTimeout(2000)?;
                        SocketAddress whereB = b.address()?;
                        SocketAddress whereA = a.address()?;
                        a.sendTo(toUtf8("ping"), "127.0.0.1", whereB.port)?;
                        Datagram got = b.receive(1024)?;
                        b.sendTo(toUtf8("pong!"), got.from.host, got.from.port)?;
                        a.setTimeout(2000)?;
                        Datagram back = a.receive(3)?;
                        return Ok("${fromUtf8(got.data)} ${got.from.port == whereA.port} ${fromUtf8(back.data)}");
                    }
                }
            }

            fun timeouts(server: TcpServer): Result<String, NetError> {
                String accept = match (server.accept(50)) {
                    Ok(stream) => "accepted?",
                    Err(error) => kind(error)
                };
                using var client = TcpStream.connect("127.0.0.1", server.port(), 2000)? {
                    client.setTimeouts(50, 0)?;
                    String read = match (client.read(10)) {
                        Ok(bytes) => "read?",
                        Err(error) => kind(error)
                    };
                    return Ok(accept + " / " + read);
                }
            }

            fun kernel(n: Int): Int {
                print(ip("192.168.0.1"), ip("::1"), ip("0:0:0:0:0:0:0:1"), ip("2001:DB8:0:0:1:0:0:1"), ip("2001:db8::1:0:0:1"), ip("::ffff:10.0.0.1"), ip("fe80::1%eth0"), ip("[::]"), ip("1::"), ip("2001:db8:0:1:1:1:1:1"));
                print(ip("256.1.1.1"), ip("01.2.3.4"), ip("1.2.3"), ip("1:2:3:4:5:6:7:8:9"), ip("1::2::3"), ip("12345::"), ip("g::"), ip(""), ip("1.2.3.4."));
                print(flags("127.0.0.1"), flags("10.1.2.3"), flags("172.20.0.1"), flags("172.32.0.1"), flags("169.254.1.1"), flags("::1"), flags("fd00::1"), flags("fe80::1"), flags("0.0.0.0"));
                print(sa("localhost:8080"), sa("[::1]:443"), sa("1.2.3.4:0"), sa("x:65536"), sa("::1:80"), sa("x"), sa("[::1]"));
                print(same("1.2.3.4", [1, 2, 3, 4]), same("::1", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1]), same("1.2.3.5", [1, 2, 3, 4]), same("x", [1, 2, 3]));
                match (resolved("127.0.0.1")) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (resolve("no-such-host.invalid")) {
                    Ok(found) => print("resolved?"),
                    Err(error) => print("unresolved")
                }
                match (TcpServer.listen("127.0.0.1", 0)) {
                    Ok(server) => {
                        print(server.port() > 0);
                        match (conversation(server)) {
                            Ok(text) => print(text),
                            Err(error) => print("tcp", describeError(error))
                        }
                        match (timeouts(server)) {
                            Ok(text) => print(text),
                            Err(error) => print("timeouts", describeError(error))
                        }
                        Int port = server.port();
                        server.dispose();
                        match (TcpStream.connect("127.0.0.1", port, 2000)) {
                            Ok(stream) => print("connected?"),
                            Err(error) => print("not connected", kind(error) == "Unreachable" || kind(error) == "TimedOut")
                        }
                        String closed = match (server.accept(10)) {
                            Ok(stream) => "accepted?",
                            Err(error) => describeError(error)
                        };
                        print(closed, server.port());
                    }
                    Err(error) => print(describeError(error))
                }
                match (datagrams()) {
                    Ok(text) => print(text),
                    Err(error) => print("udp", describeError(error))
                }
                String bad = match (TcpServer.listen("127.0.0.1", 70000)) {
                    Ok(server) => "listening?",
                    Err(error) => describeError(error)
                };
                String nowhere = match (UdpEndpoint.bind("no-such-host.invalid", 0)) {
                    Ok(endpoint) => "bound?",
                    Err(error) => "unbound"
                };
                print(bad, nowhere);
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------------- canon.http
    [ForeignFact(ForeignRequirement.Cargo)]
    public void MessagesUrlsAndTheClientFollowRfc9110And9112()
    {
        Assert.Equal("""
            http||example.com|-1|/|||80|example.com|/
            http|User:pw|example.com|8080|/a/b|c=d&e|frag|8080|example.com:8080|/a/b?c=d&e
            https||[::1]|8443|/x|||8443|[::1]:8443|/x ws||h|-1|/|||80|h|/
            not a URL: 'example.com' has no scheme not a URL: 'http://' has no host not a URL: 'http://h:99999/': the port '99999' not a URL: 'http://h:x/': the port 'x' not a URL: '1http://h': a scheme starts with a letter
            http://a/b/c/g http://a/b/c/g http://a/g http://g/ http://a/b/c/d;p?y
            http://a/b/c/d;p?q#s http://a/b/g http://a/g http://a/b/c/g/i https://x/y
            5 1 [1, é] x y  none a=1&b=x%20y&c=&a=%C3%A9&=v
            a%20b%2F%C3%A9~ a b/c%zz%4 a b
            text/plain [a, b] false 3 true
            Not Found Client Error OK Server Error
            GET /a b q=frog host=x body= | POST /p q=- host=y body=hello | end
            POST /c q=- host=z body=Wikipedia  | end
            malformed HTTP: an HTTP/1.1 request without Host not supported: the version 'HTTP/2' malformed HTTP: the request line 'GET /'
            malformed HTTP: both Transfer-Encoding and Content-Length malformed HTTP: two different Content-Length values
            malformed HTTP: a folded header line malformed HTTP: the header name 'Host ' too large: a body of 100 bytes (the limit is 64)
            too large: more than 5 headers malformed HTTP: the connection ended inside the body
            malformed HTTP: a Transfer-Encoding that does not end with chunked malformed HTTP: the chunk size 'zz'
            200 OK [hi] text/plain
            404 Not Here [until the end] -
            200 OK [abc] - 200 OK [] - 204 No Content [] -
            malformed HTTP: the status line 'SPDY 200' malformed HTTP: the status line 'HTTP/1.1 2000 x' malformed HTTP: the connection ended before a response
            201 {"ok":true} yes / POST /frogs?x=1 12 7 true name=Kassina
            not supported: the scheme 'ftp' (http and https only)
            303 See Other true /next false
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.http.{Url, Fields, Request, Response, Limits, Client, HttpError, describeError, readRequest, writeRequest,
                readResponse, writeResponse, parseQuery, formatQuery, percentEncode, percentDecode, reasonPhrase};
            import canon.http.{fromNetError};
            import canon.net.{TcpServer, TcpStream, NetError};

            fun listen(): Result<TcpServer, HttpError> {
                return match (TcpServer.listen("127.0.0.1", 0)) {
                    Ok(server) => Ok(server),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun connect(port: Int): Result<TcpStream, HttpError> {
                return match (TcpStream.connect("127.0.0.1", port, 2000)) {
                    Ok(stream) => Ok(stream),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun accept(server: TcpServer): Result<TcpStream, HttpError> {
                return match (server.accept(2000)) {
                    Ok(stream) => Ok(stream),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun step(result: Result<Void, NetError>): Result<Bool, HttpError> {
                return match (result) {
                    Ok(nothing) => Ok(true),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun url(text: String): String {
                return match (Url.parse(text)) {
                    Ok(u) => "${u.scheme}|${u.user}|${u.host}|${u.port}|${u.path}|${u.query}|${u.fragment}|${u.effectivePort()}|${u.authority()}|${u.target()}",
                    Err(error) => describeError(error)
                };
            }

            fun resolved(base: String, reference: String): String {
                return match (Url.parse(base)) {
                    Ok(u) => match (u.resolve(reference)) {
                        Ok(r) => r.toString(),
                        Err(error) => describeError(error)
                    },
                    Err(error) => describeError(error)
                };
            }

            /// A raw request through a socket pair, read by readRequest.
            fun parsed(raw: String): String {
                return match (roundTrip(raw)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun roundTrip(raw: String): Result<String, HttpError> {
                TcpServer server = listen()?;
                using var listening = server {
                    TcpStream client = connect(listening.port())?;
                    using var sending = client {
                        step(sending.writeText(raw))?;
                        step(sending.shutdownWrite())?;
                        TcpStream peer = accept(listening)?;
                        using var receiving = peer {
                            Limits limits = Limits();
                            limits.bodyBytes = 64;
                            limits.headerCount = 5;
                            limits.lineBytes = 200;
                            String text = "";
                            while (true) {
                                Request? next = readRequest(receiving, limits)?;
                                if (next == null) {
                                    return Ok(text + "end");
                                }
                                Request request = next;
                                text = text + "${request.method} ${request.path()} q=${request.query().get("q") ?? "-"} host=${request.headers.get("host") ?? "-"} body=${request.text()} | ";
                            }
                        }
                    }
                }
            }

            fun response(raw: String, method: String): String {
                return match (responseTrip(raw, method)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun responseTrip(raw: String, method: String): Result<String, HttpError> {
                TcpServer server = listen()?;
                using var listening = server {
                    TcpStream client = connect(listening.port())?;
                    using var reading = client {
                        TcpStream peer = accept(listening)?;
                        step(peer.writeText(raw))?;
                        peer.dispose();
                        Response r = readResponse(reading, method, Limits())?;
                        return Ok("${r.status} ${r.reason} [${r.text()}] ${r.headers.get("content-type") ?? "-"}");
                    }
                }
            }

            /// The client against a server that answers before reading: the response is waiting in the socket.
            fun clientTrip(): Result<String, HttpError> {
                TcpServer server = listen()?;
                using var listening = server {
                    TcpStream client = connect(listening.port())?;
                    using var stream = client {
                        TcpStream peer = accept(listening)?;
                        using var answering = peer {
                            Response prepared = Response.of(201).setJson("{\"ok\":true}").withHeader("X-Frog", "yes");
                            writeResponse(answering, prepared, "POST")?;
                            var http = Client();
                            http.timeoutMs = 2000;
                            Url target = Url.parse("http://127.0.0.1:${listening.port()}/frogs?x=1")?;
                            Request request = http.prepare("POST", target, Fields.headers().set("X-Trace", "7"), toUtf8("name=Kassina"));
                            Response got = http.exchange(stream, request)?;
                            Request? maybe = readRequest(answering, Limits())?;
                            Request seen = maybe ?? Request();
                            String host = seen.headers.get("host") ?? "-";
                            return Ok("${got.status} ${got.text()} ${got.headers.get("x-frog") ?? "-"} / ${seen.method} ${seen.target} ${seen.headers.get("content-length") ?? "-"} ${seen.headers.get("x-trace") ?? "-"} ${host == "127.0.0.1:" + str(listening.port())} ${seen.text()}");
                        }
                    }
                }
            }

            fun kernel(n: Int): Int {
                print(url("http://example.com"));
                print(url("HTTP://User:pw@Example.COM:8080/a/b?c=d&e#frag"));
                print(url("https://[::1]:8443/x"), url("ws://h/"));
                print(url("example.com"), url("http://"), url("http://h:99999/"), url("http://h:x/"), url("1http://h"));
                print(resolved("http://a/b/c/d;p?q", "g"), resolved("http://a/b/c/d;p?q", "./g"), resolved("http://a/b/c/d;p?q", "/g"), resolved("http://a/b/c/d;p?q", "//g"), resolved("http://a/b/c/d;p?q", "?y"));
                print(resolved("http://a/b/c/d;p?q", "#s"), resolved("http://a/b/c/d;p?q", "../g"), resolved("http://a/b/c/d;p?q", "../../../g"), resolved("http://a/b/c/d;p?q", "g/./h/../i"), resolved("http://a/b/c/d;p?q", "https://x/y"));
                Fields q = parseQuery("a=1&b=x+y&c&a=%C3%A9&=v&");
                print(q.length(), q.get("a") ?? "-", q.getAll("a"), q.get("b") ?? "-", q.get("c") ?? "-", q.get("A") ?? "none", formatQuery(q));
                print(percentEncode("a b/é~"), percentDecode("a%20b%2fc%zz%4"), percentDecode("a+b", true));
                Fields h = Fields.headers().add("Content-Type", "text/html").add("Set-Cookie", "a").add("set-cookie", "b");
                h.set("CONTENT-TYPE", "text/plain");
                print(h.get("content-type") ?? "-", h.getAll("Set-Cookie"), h.has("x"), h.length(), Fields.headers().add("Connection", "keep-alive, Upgrade").hasToken("connection", "upgrade"));
                print(reasonPhrase(404), reasonPhrase(418), reasonPhrase(299), reasonPhrase(599));
                print(parsed("GET /a%20b?q=frog HTTP/1.1\r\nHost: x\r\n\r\nPOST /p HTTP/1.1\r\nHost: y\r\nContent-Length: 5\r\n\r\nhello"));
                print(parsed("\r\nPOST /c HTTP/1.1\nHost: z\nTransfer-Encoding: chunked\n\n4;ext=1\r\nWiki\r\n6\r\npedia \r\n0\r\nTrailer: x\r\n\r\n"));
                print(parsed("GET / HTTP/1.1\r\n\r\n"), parsed("GET / HTTP/2\r\nHost: x\r\n\r\n"), parsed("GET /\r\n\r\n"));
                print(parsed("POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 3\r\nTransfer-Encoding: chunked\r\n\r\n"), parsed("POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 3\r\nContent-Length: 4\r\n\r\n"));
                print(parsed("GET / HTTP/1.1\r\nHost: x\r\n folded\r\n\r\n"), parsed("GET / HTTP/1.1\r\nHost : x\r\n\r\n"), parsed("POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 100\r\n\r\n"));
                print(parsed("GET / HTTP/1.1\r\nA: 1\r\nB: 2\r\nC: 3\r\nD: 4\r\nE: 5\r\nHost: x\r\n\r\n"), parsed("POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 9\r\n\r\nshort"));
                print(parsed("POST / HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: gzip\r\n\r\n"), parsed("POST / HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\nzz\r\n"));
                print(response("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\n\r\nhi", "GET"));
                print(response("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.0 404 Not Here\r\n\r\nuntil the end", "GET"));
                print(response("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabc\r\n0\r\n\r\n", "GET"), response("HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\n", "HEAD"), response("HTTP/1.1 204 No Content\r\n\r\n", "GET"));
                print(response("SPDY 200\r\n\r\n", "GET"), response("HTTP/1.1 2000 x\r\n\r\n", "GET"), response("", "GET"));
                match (clientTrip()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (Client().get("ftp://example.com/")) {
                    Ok(r) => print("fetched?"),
                    Err(error) => print(describeError(error))
                }
                var redirected = Response.of(200).redirect("/next", 303);
                print(redirected.status, redirected.reason, redirected.isRedirect(), redirected.headers.get("location") ?? "-", Response.of(302).isRedirect());
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void TheServerRoutesKeepsConnectionsAliveAndRefusesBadRequests()
    {
        Assert.Equal("""
            200 ["Kassina","Pipa"] | 200 Hello, Pipa pipa! | 404 Not Found | 200 Hello, x!
            405 Method Not Allowed allow=GET, POST, HEAD | 405 Method Not Allowed allow=GET, HEAD | 404 Not Found | 200 file a/b/c.txt q=2 | 200 file  q=-
            301  | 200 ["Kassina","Pipa"]
            404 no frog at /a/b
            true x=b | false x=b | true | false | true all= | true rest=x/y/ | false
            3: [200 ["Kassina","Pipa"] keep-alive 18] [201 created Hyla box keep-alive 16] [200 Hello, z! close 9]
            1: [200 ["Kassina","Pipa"] close 18] / 1: [200 ["Kassina","Pipa"] keep-alive 18]
            0: [400 malformed HTTP: an HTTP/1.1 request without Host close 49] / 0: [505 not supported: the version 'HTTP/3' close 36] / 1:
            0: [431 too large: more than 3 headers close 31]
            1: [200 stopping close 8] true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.http.{Request, Response, Fields, Limits, HttpError, describeError, readResponse, fromNetError};
            import canon.http.server.{Server, matchPattern};
            import canon.net.{TcpServer, TcpStream, NetError};

            fun frogs(request: Request, response: Response): Void {
                response.setJson("[\"Kassina\",\"Pipa\"]");
            }

            fun app(): Server {
                var server = Server();
                server.name = "";
                server.get("/frogs", frogs);
                String greeting = "Hello";
                server.get("/frogs/{name}", fun(request: Request, response: Response): Void {
                    response.setText("${greeting}, ${request.params.get("name") ?? "?"}!");
                });
                server.post("/frogs", fun(request: Request, response: Response): Void {
                    response.withStatus(201).setText("created " + (request.form().get("name") ?? "?"));
                });
                server.get("/files/{*path}", fun(request: Request, response: Response): Void {
                    response.setText("file " + (request.params.get("path") ?? "-") + " q=" + (request.query().get("v") ?? "-"));
                });
                server.get("/old", fun(request: Request, response: Response): Void {
                    response.redirect("/frogs", 301);
                });
                server.get("/stop", fun(request: Request, response: Response): Void {
                    response.setText("stopping");
                    server.stop();
                });
                return server;
            }

            fun direct(server: Server, method: String, target: String): String {
                Request request = Request.of(method, target);
                Response response = server.handle(request);
                return "${response.status} ${response.text().trim()}${if (response.headers.has("Allow")) " allow=" + (response.headers.get("Allow") ?? "") else ""}";
            }

            fun pattern(p: String, path: String): String {
                Fields params = Fields.parameters();
                Bool fits = matchPattern(p, path, params);
                String text = str(fits);
                for (i in 0..params.names.length) {
                    text = text + " " + params.names[i] + "=" + params.values[i];
                }
                return text;
            }

            fun lift(result: Result<Void, NetError>): Result<Bool, HttpError> {
                return match (result) {
                    Ok(nothing) => Ok(true),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun listen(): Result<TcpServer, HttpError> {
                return match (TcpServer.listen("127.0.0.1", 0)) {
                    Ok(s) => Ok(s),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun connect(port: Int): Result<TcpStream, HttpError> {
                return match (TcpStream.connect("127.0.0.1", port, 2000)) {
                    Ok(s) => Ok(s),
                    Err(error) => Err(fromNetError(error))
                };
            }

            fun accept(server: TcpServer): Result<TcpStream, HttpError> {
                return match (server.accept(2000)) {
                    Ok(s) => Ok(s),
                    Err(error) => Err(fromNetError(error))
                };
            }

            /// Sends `raw` on a fresh connection, lets the server answer it, then reads `count` responses.
            fun conversation(server: Server, raw: String, count: Int, useServe: Bool): Result<String, HttpError> {
                TcpServer listener = listen()?;
                using var listening = listener {
                    TcpStream client = connect(listening.port())?;
                    using var talking = client {
                        Bool sent = lift(talking.writeText(raw))?;
                        Bool closed = lift(talking.shutdownWrite())?;
                        Int answered = 0;
                        if (useServe) {
                            answered = server.serve(listening, 1)?;
                        } else {
                            TcpStream peer = accept(listening)?;
                            answered = server.serveConnection(peer)?;
                        }
                        String text = "${answered}:";
                        for (i in 0..count) {
                            Response r = readResponse(talking, "GET", null)?;
                            text = text + " [${r.status} ${r.text().trim()} ${r.headers.get("connection") ?? "-"} ${r.headers.get("content-length") ?? "-"}]";
                        }
                        return Ok(text);
                    }
                }
            }

            fun talk(server: Server, raw: String, count: Int, useServe: Bool): String {
                return match (conversation(server, raw, count, useServe)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                Server server = app();
                print(direct(server, "GET", "/frogs"), "|", direct(server, "GET", "/frogs/Pipa%20pipa"), "|", direct(server, "GET", "/frogs/"), "|", direct(server, "HEAD", "/frogs/x"));
                print(direct(server, "DELETE", "/frogs"), "|", direct(server, "PUT", "/old"), "|", direct(server, "GET", "/nope"), "|", direct(server, "GET", "/files/a/b%2Fc.txt?v=2"), "|", direct(server, "GET", "/files"));
                print(direct(server, "GET", "/old"), "|", direct(server, "GET", "/frogs?x=1"));
                server.notFound(fun(request: Request, response: Response): Void {
                    response.setText("no frog at " + request.path());
                });
                print(direct(server, "GET", "/a/b"));
                print(pattern("/a/{x}/c", "/a/b/c"), "|", pattern("/a/{x}", "/a/b/c"), "|", pattern("/", "/"), "|", pattern("/", "/x"), "|", pattern("/{*all}", "/"), "|", pattern("/s/{*rest}", "/s/x/y/"), "|", pattern("/a/", "/a"));
                print(talk(server, "GET /frogs HTTP/1.1\r\nHost: x\r\n\r\nPOST /frogs HTTP/1.1\r\nHost: x\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: 13\r\n\r\nname=Hyla+box\r\nGET /frogs/z HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\nGET /never HTTP/1.1\r\nHost: x\r\n\r\n", 3, false));
                print(talk(server, "GET /frogs HTTP/1.0\r\n\r\n", 1, false), "/", talk(server, "GET /frogs HTTP/1.0\r\nConnection: keep-alive\r\n\r\n", 1, false));
                print(talk(server, "GET /frogs HTTP/1.1\r\n\r\n", 1, false), "/", talk(server, "BREW / HTTP/3\r\nHost: x\r\n\r\n", 1, false), "/", talk(server, "HEAD /frogs HTTP/1.1\r\nHost: x\r\n\r\n", 0, false));
                server.limits.headerCount = 3;
                print(talk(server, "GET / HTTP/1.1\r\nHost: x\r\nA: 1\r\nB: 2\r\nC: 3\r\n\r\n", 1, false));
                server.limits.headerCount = 100;
                print(talk(server, "GET /stop HTTP/1.1\r\nHost: x\r\n\r\nGET /frogs HTTP/1.1\r\nHost: x\r\n\r\n", 1, true), server.stopped);
                return 0;
            }
            """));
    }

    // --------------------------------------------------------------------------------------------------- canon.ws
    [ForeignFact(ForeignRequirement.Cargo)]
    public void WebSocketsHandshakeFrameAndCloseAsRfc6455Says()
    {
        Assert.Equal("""
            s3pPLMBiTxaQ9kYGzzhZRbK+xOo=
            true false false false false false true
            websocket 13 chat chat | text:hello frog | binary:70000 binary:300 | text:é🐸 | text:after pong | close:1000:bye close:1000: WebSocket closed (1005: the peer has closed) | WebSocket closed (0: the close frame has been sent)
            WebSocket protocol: the client sent an unmasked frame -> 1002
            WebSocket protocol: a reserved bit is set (no extension was agreed) -> 1002
            WebSocket protocol: the opcode 3 -> 1002
            WebSocket protocol: a text message that is not UTF-8 -> 1007
            WebSocket message too large: more than 5 bytes -> 1009
            WebSocket protocol: a control frame fragmented or longer than 125 bytes -> 1002
            WebSocket protocol: a continuation frame with no message to continue -> 1002
            WebSocket protocol: the close code 999 -> 1002 / WebSocket protocol: the close code 1004 -> 1002 / WebSocket protocol: a close frame of one byte -> 1002 / close:1005: -> 1000
            text:fragmented -> 1000
            WebSocket protocol: a new message inside a fragmented one -> 1002
            WebSocket handshake: Sec-WebSocket-Version is not 13 / WebSocket handshake: Sec-WebSocket-Key is not 16 bytes in base64 / WebSocket handshake: no 'Upgrade: websocket'
            WebSocket handshake: the server answered 200 OK <!doctype html><html lang=en><head><meta charset=utf-8><link rel=icon href=data:,><meta name=viewport content="width=device-width,initial-scale=1"><title>Example Domain</title><style>html{color-scheme:light dark;background:light-dark(#eee,#222)}body{font:16px/1.6 system-ui,sans-serif;max-width:26em;margin:auto;padding:25vh 2em 2em;text-align:center}</style></head><body><p>This domain is for use in documentation examples without needing permission. This is not a service; avoid relying on it for testing and monitoring purposes.</p><script src=/s.js></script></body></html>
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.ws.{WebSocket, Message, MessageKind, WsError, describeError, acceptKey, isValidUtf8};
            import canon.http.{Url, Request, Response, Fields, readRequest};
            import canon.net.{TcpServer, TcpStream, NetError};

            /// A TCP pair: the server's end first.
            class Pair {
                var server: TcpStream;
                var client: TcpStream;

                init(server: TcpStream, client: TcpStream) {
                    this.server = server;
                    this.client = client;
                }
            }

            fun pairOf(listener: TcpServer): Result<Pair, WsError> {
                TcpStream client = match (TcpStream.connect("127.0.0.1", listener.port(), 2000)) {
                    Ok(s) => s,
                    Err(error) => TcpStream()
                };
                TcpStream server = match (listener.accept(2000)) {
                    Ok(s) => s,
                    Err(error) => TcpStream()
                };
                if (!client.isOpen() || !server.isOpen()) {
                    return Err(WsError.Network("no pair"));
                }
                return Ok(Pair(server, client));
            }

            fun upgradeRequest(key: String, version: String, protocols: String): Request {
                Request request = Request.of("GET", "/chat");
                request.headers.set("Host", "x");
                request.headers.set("Upgrade", "websocket");
                request.headers.set("Connection", "keep-alive, Upgrade");
                request.headers.set("Sec-WebSocket-Key", key);
                request.headers.set("Sec-WebSocket-Version", version);
                if (protocols != "") {
                    request.headers.set("Sec-WebSocket-Protocol", protocols);
                }
                return request;
            }

            fun show(result: Result<Message, WsError>): String {
                return match (result) {
                    Ok(m) => match (m.kind) {
                        MessageKind.Text => "text:" + m.text(),
                        MessageKind.Binary => "binary:" + str(m.data.length),
                        MessageKind.Close => "close:" + str(m.code) + ":" + m.text()
                    },
                    Err(error) => describeError(error)
                };
            }

            fun conversation(listener: TcpServer): Result<String, WsError> {
                Pair pair = pairOf(listener)?;
                String key = "dGhlIHNhbXBsZSBub25jZQ==";
                WebSocket server = WebSocket.accept(pair.server, upgradeRequest(key, "13", "mqtt, chat"), ["chat", "mqtt"])?;
                Url url = match (Url.parse("http://127.0.0.1:${listener.port()}/chat")) {
                    Ok(u) => u,
                    Err(error) => Url()
                };
                WebSocket client = WebSocket.clientHandshake(pair.client, url, key, ["mqtt", "chat"])?;
                Request? seen = match (readRequest(pair.server, null)) {
                    Ok(r) => r,
                    Err(error) => null
                };
                String upgrade = "unread";
                if (seen != null) {
                    upgrade = (seen.headers.get("Upgrade") ?? "-") + " " + (seen.headers.get("Sec-WebSocket-Version") ?? "-");
                }
                String text = "${upgrade} ${server.protocol} ${client.protocol}";
                Bool sent = client.send("hello frog")?;
                text = text + " | " + show(server.receive());
                List<UInt8> big = [];
                big.resize(70000, 7);
                sent = server.sendBinary(big)?;
                List<UInt8> medium = [];
                medium.resize(300, 1);
                sent = server.sendBinary(medium)?;
                text = text + " | " + show(client.receive()) + " " + show(client.receive());
                sent = client.ping(toUtf8("are you there"))?;
                sent = client.send("é🐸")?;
                text = text + " | " + show(server.receive());
                sent = server.send("after pong")?;
                text = text + " | " + show(client.receive());
                sent = client.close(1000, "bye")?;
                text = text + " | " + show(server.receive()) + " " + show(client.receive()) + " " + show(server.receive());
                String afterClose = match (client.send("late")) {
                    Ok(done) => "sent?",
                    Err(error) => describeError(error)
                };
                client.dispose();
                server.dispose();
                return Ok(text + " | " + afterClose);
            }

            /// A raw frame from a client (masked with a zero key, so the payload reads as written).
            fun rawFrame(first: Int, payload: List<UInt8>, masked: Bool): List<UInt8> {
                List<UInt8> frame = [];
                UInt8 b0 = first;
                frame.add(b0);
                UInt8 b1 = (if (masked) 128 else 0) + payload.length;
                frame.add(b1);
                if (masked) {
                    UInt8 zero = 0;
                    for (i in 0..4) {
                        frame.add(zero);
                    }
                }
                for (b in payload) {
                    frame.add(b);
                }
                return frame;
            }

            /// The server's answer to raw frames written by a client, and the close code it sent back.
            fun violation(listener: TcpServer, frames: List<UInt8>, maxMessage: Int): Result<String, WsError> {
                Pair pair = pairOf(listener)?;
                var server = WebSocket(pair.server, false);
                server.maxMessage = maxMessage;
                match (pair.client.write(frames)) {
                    Ok(done) => {}
                    Err(error) => {}
                }
                Result<Message, WsError> got = server.receive();
                String text = show(got);
                // A message read without error: close, so that the reader below ends.
                match (server.close(1000, "")) {
                    Ok(done) => {}
                    Err(error) => {}
                }
                // What the server sent back: a close frame and its code.
                var reader = WebSocket(pair.client, true);
                Message? back = match (reader.receive()) {
                    Ok(m) => m,
                    Err(error) => null
                };
                String code = "-";
                if (back != null) {
                    code = str(back.code);
                }
                pair.server.dispose();
                pair.client.dispose();
                return Ok(text + " -> " + code);
            }

            fun violate(listener: TcpServer, frames: List<UInt8>, maxMessage: Int): String {
                return match (violation(listener, frames, maxMessage)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun refusal(listener: TcpServer, request: Request): String {
                return match (pairOf(listener)) {
                    Ok(pair) => match (WebSocket.accept(pair.server, request, null)) {
                        Ok(socket) => "accepted",
                        Err(error) => describeError(error)
                    },
                    Err(error) => describeError(error)
                };
            }

            fun bytes(values: List<Int>): List<UInt8> {
                List<UInt8> out = [];
                for (v in values) {
                    UInt8 b = v;
                    out.add(b);
                }
                return out;
            }

            fun concat(a: List<UInt8>, b: List<UInt8>): List<UInt8> {
                List<UInt8> out = a[0:a.length];
                for (x in b) {
                    out.add(x);
                }
                return out;
            }

            fun kernel(n: Int): Int {
                print(acceptKey("dGhlIHNhbXBsZSBub25jZQ=="));
                print(isValidUtf8(toUtf8("aé🐸")), isValidUtf8(bytes([192, 128])), isValidUtf8(bytes([237, 160, 128])), isValidUtf8(bytes([244, 144, 128, 128])), isValidUtf8(bytes([226, 130])), isValidUtf8(bytes([128])), isValidUtf8(bytes([240, 159, 144, 184])));
                match (TcpServer.listen("127.0.0.1", 0)) {
                    Ok(listener) => {
                        match (conversation(listener)) {
                            Ok(text) => print(text),
                            Err(error) => print(describeError(error))
                        }
                        print(violate(listener, rawFrame(129, toUtf8("hi"), false), 1000));
                        print(violate(listener, rawFrame(129 + 64, toUtf8("hi"), true), 1000));
                        print(violate(listener, rawFrame(131, toUtf8("hi"), true), 1000));
                        print(violate(listener, rawFrame(129, bytes([255, 254]), true), 1000));
                        print(violate(listener, rawFrame(130, toUtf8("0123456789"), true), 5));
                        print(violate(listener, rawFrame(9, toUtf8("ping"), true), 1000));
                        print(violate(listener, rawFrame(128, toUtf8("x"), true), 1000));
                        print(violate(listener, rawFrame(136, bytes([3, 231, 98, 121, 101]), true), 1000), "/", violate(listener, rawFrame(136, bytes([3, 236]), true), 1000), "/", violate(listener, rawFrame(136, bytes([3]), true), 1000), "/", violate(listener, rawFrame(136, toUtf8(""), true), 1000));
                        print(violate(listener, concat(concat(rawFrame(1, toUtf8("frag"), true), rawFrame(137, toUtf8("p"), true)), rawFrame(128, toUtf8("mented"), true)), 1000));
                        print(violate(listener, concat(rawFrame(1, toUtf8("a"), true), rawFrame(129, toUtf8("b"), true)), 1000));
                        print(refusal(listener, upgradeRequest("dGhlIHNhbXBsZSBub25jZQ==", "8", "")), "/", refusal(listener, upgradeRequest("short", "13", "")), "/", refusal(listener, Request.of("GET", "/")));
                    }
                    Err(error) => print("listen failed")
                }
                match (WebSocket.connect("wss://example.com/", 1000, null)) {
                    Ok(socket) => print("connected?"),
                    Err(error) => print(describeError(error))
                }
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------- canon.concurrent
    /// <summary>
    /// Futures and async functions run on the VM only, so this module is checked there, under a test clock (its
    /// timeouts and delays in one order, without waiting), and typed IL must refuse it for being async and nothing else.
    /// </summary>
    [ForeignFact(ForeignRequirement.Cargo)]
    public void CombinatorsWaitForAllTheFirstWithinATimeAndABoundedNumber()
    {
        canon.Harness();
        AsyncLibraryTestKit.AssertVmAndIlPrint("""
            import canon.concurrent.{withTimeout, all, settleAll, settled, first, Winner, mapLimited, retry, ConcurrentError, describeError, describeDuration};

            class Tally {
                var running: Int = 0;
                var peak: Int = 0;
                var calls: Int = 0;
            }

            async fun after(ms: Int, value: Int): Int {
                Any raw = Float(ms) / 1000.0;
                Duration d = raw;
                await sleep(d);
                return value;
            }

            async fun failing(ms: Int, why: String): Int {
                await after(ms, 0);
                throw Error("Frog", why);
            }

            fun show(r: Result<List<Int>, ConcurrentError>): String {
                return match (r) {
                    Ok(values) => str(values),
                    Err(error) => describeError(error)
                };
            }

            fun showOne(r: Result<Int, ConcurrentError>): String {
                return match (r) {
                    Ok(value) => "ok " + str(value),
                    Err(error) => describeError(error)
                };
            }

            async fun scenario(): Int {
                print(describeDuration(250ms), describeDuration(2s));
                print(showOne(await withTimeout(after(5, 42), 500ms)), "|", showOne(await withTimeout(after(400, 1), 20ms)), "|", showOne(await withTimeout(failing(5, "croak"), 500ms)));
                print(show(await all([after(30, 1), after(5, 2), after(15, 3)])), "|", show(await all([after(5, 1), failing(10, "no fly")])));
                List<Result<Int, ConcurrentError>> outcomes = await settleAll([after(5, 1), failing(5, "pond dry"), after(1, 3)]);
                String line = "";
                for (o in outcomes) {
                    line = line + showOne(o) + "; ";
                }
                print(line);
                Result<Winner<Int>, ConcurrentError> won = await first([after(200, 1), after(5, 2), after(100, 3)]);
                String winner = match (won) {
                    Ok(w) => "index ${w.index} value ${w.value}",
                    Err(error) => describeError(error)
                };
                List<Future<Int>> none = [];
                String empty = match (await first(none)) {
                    Ok(w) => "?",
                    Err(error) => describeError(error)
                };
                print(winner, "|", empty);
                var tally = Tally();
                Result<List<Int>, ConcurrentError> mapped = await mapLimited([1, 2, 3, 4, 5, 6, 7], 3, fun(x: Int): Future<Int> {
                    return tracked(tally, x);
                });
                print(show(mapped), "peak", tally.peak);
                var tries = Tally();
                Result<Int, String> third = await retry(5, 2ms, fun(n: Int): Future<Result<Int, String>> {
                    return attemptN(tries, n, 3);
                });
                Result<Int, String> never = await retry(3, 1ms, fun(n: Int): Future<Result<Int, String>> {
                    return attemptN(tries, n, 99);
                });
                String a = match (third) { Ok(v) => "ok ${v}", Err(e) => e };
                String b = match (never) { Ok(v) => "ok ${v}", Err(e) => e };
                print(a, "|", b, "| calls", tries.calls);
                return 0;
            }

            async fun tracked(tally: Tally, x: Int): Int {
                tally.running = tally.running + 1;
                if (tally.running > tally.peak) {
                    tally.peak = tally.running;
                }
                await after(3, 0);
                tally.running = tally.running - 1;
                return x * 10;
            }

            async fun attemptN(tally: Tally, n: Int, succeedAt: Int): Result<Int, String> {
                tally.calls = tally.calls + 1;
                if (n >= succeedAt) {
                    return Ok(n);
                }
                return Err("try ${n} failed");
            }

            fun kernel(n: Int): Int {
                scenario().then(fun(r: Result<Int, Error>) {
                    match (r) {
                        Ok(v) => print("done", v),
                        Err(e) => print("error", e.message)
                    }
                });
                return 0;
            }

            kernel(1);
            """, """
            250ms 2s
            ok 42 | timed out after 20ms | failed: croak
            [1, 2, 3] | failed: no fly
            ok 1; failed: pond dry; ok 3; 
            index 1 value 2 | nothing to wait for
            [10, 20, 30, 40, 50, 60, 70] peak 3
            ok 3 | try 3 failed | calls 6
            done 0

            """, canon.EntryPath);
    }

    // ----------------------------------------------------------------------------------------------- canon.crypto
    [ForeignFact(ForeignRequirement.Cargo)]
    public void HashesMacsKeyDerivationAeadAndCurvesMatchPublishedVectors()
    {
        Assert.Equal("""
            a9993e364706816aba3e25717850c26c9cd0d89d ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad
            cb00753f45a35e8bb5a03d699ac65007272c32ab0eded1631a8b605a43ff5bed8086072ba1e7cc2358baeca134c825a7
            ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f
            e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855 48 20
            ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad / invalid: the digest was already taken
            f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8 de7c9b85b8b78aa6bc8a7a36f70a90701c9db4d9
            true false false true false false
            3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865
            invalid: HKDF takes SHA-256, SHA-384 or SHA-512 | invalid: an HKDF output of 1 to 255 hash lengths
            c5e478d59288c841aa530db6845c4c8d962893a001ce4e11a4963873aa98134a ea6c014dc72d6f8ccd1ed92ace1d41f0d8de8957
            invalid: PBKDF2 takes 1 to 2^32 - 1 iterations
            58e2fccefa7e3061367f1d57a4e7455a 0388dace60b6a392f328c2b971b2fe78ab6e47d42cec13bdf53a67b21257bddf
            30 ribbit, ribbit
            does not authenticate: the message does not authenticate | does not authenticate: the message does not authenticate | does not authenticate: the message does not authenticate
            invalid: a key of the wrong length for the algorithm | invalid: a nonce of 12 bytes | 16 32
            d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a
            e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b
            92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00
            true false false
            invalid: an Ed25519 seed is 32 bytes
            32 true 32 | invalid: this key was already used for an agreement
            24 
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.crypto.{sha1, sha256, sha384, sha512, sha1Hex, hex, digest, digestLength, HashAlgorithm, Hash, hmac,
                hmacVerify, equalConstantTime, hkdf, pbkdf2, seal, open, Cipher, keyLength, newKey, ed25519PublicKey, signEd25519,
                verifyEd25519, KeyExchange, CryptoError, describeError};
            import canon.text.{hexDecode};

            fun unhex(text: String): List<UInt8> {
                return match (hexDecode(text)) {
                    Ok(bytes) => bytes,
                    Err(error) => toUtf8("?")
                };
            }

            fun show(result: Result<List<UInt8>, CryptoError>): String {
                return match (result) {
                    Ok(bytes) => hex(bytes),
                    Err(error) => describeError(error)
                };
            }

            fun steps(): Result<String, CryptoError> {
                using var hash = Hash.create(HashAlgorithm.Sha256)? {
                    Bool a = hash.updateText("ab")?;
                    Bool b = hash.update(toUtf8("c"))?;
                    String first = hex(hash.finish()?);
                    String again = match (hash.finish()) {
                        Ok(bytes) => "twice?",
                        Err(error) => describeError(error)
                    };
                    return Ok(first + " / " + again);
                }
            }

            fun agreement(): Result<String, CryptoError> {
                using var alice = KeyExchange.create()? {
                    using var bob = KeyExchange.create()? {
                        List<UInt8> a = alice.agree(bob.publicKey())?;
                        List<UInt8> b = bob.agree(alice.publicKey())?;
                        String reuse = match (alice.agree(bob.publicKey())) {
                            Ok(bytes) => "reused?",
                            Err(error) => describeError(error)
                        };
                        return Ok("${a.length} ${equalConstantTime(a, b)} ${alice.publicKey().length} | ${reuse}");
                    }
                }
            }

            fun sealed(key32: List<UInt8>, nonce: List<UInt8>, header: List<UInt8>): Result<String, CryptoError> {
                List<UInt8> box = seal(Cipher.ChaCha20Poly1305, key32, nonce, toUtf8("ribbit, ribbit"), header)?;
                List<UInt8> tampered = box[0:box.length];
                UInt8 flipped = if (tampered[3] == 0) 1 else 0;
                tampered[3] = flipped;
                List<UInt8> opened = open(Cipher.ChaCha20Poly1305, key32, nonce, box, header)?;
                String first = "${box.length} ${fromUtf8(opened)}";
                String second = show(open(Cipher.ChaCha20Poly1305, key32, nonce, tampered, header)) + " | " + show(open(Cipher.ChaCha20Poly1305, key32, nonce, box, toUtf8("other"))) + " | " + show(open(Cipher.Aes256Gcm, key32, nonce, box, header));
                return Ok(first + "\n" + second);
            }

            fun kernel(n: Int): Int {
                List<UInt8> abc = toUtf8("abc");
                print(sha1Hex(abc), hex(sha256(abc)));
                print(hex(sha384(abc)));
                print(hex(sha512(abc)));
                print(hex(digest(HashAlgorithm.Sha256, toUtf8(""))), digestLength(HashAlgorithm.Sha384), sha1(toUtf8("x")).length);
                match (steps()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                List<UInt8> key = toUtf8("key");
                List<UInt8> fox = toUtf8("The quick brown fox jumps over the lazy dog");
                List<UInt8> tag = hmac(HashAlgorithm.Sha256, key, fox);
                print(hex(tag), hex(hmac(HashAlgorithm.Sha1, key, fox)));
                List<UInt8> altered = tag[0:tag.length];
                UInt8 cleared = 0;
                altered[0] = cleared;
                print(hmacVerify(HashAlgorithm.Sha256, key, fox, tag), hmacVerify(HashAlgorithm.Sha256, key, fox, altered), hmacVerify(HashAlgorithm.Sha256, toUtf8("kez"), fox, tag), equalConstantTime(abc, toUtf8("abc")), equalConstantTime(abc, toUtf8("abd")), equalConstantTime(abc, toUtf8("ab")));
                // RFC 5869, test case 1.
                print(show(hkdf(HashAlgorithm.Sha256, unhex("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"), unhex("000102030405060708090a0b0c"), unhex("f0f1f2f3f4f5f6f7f8f9"), 42)));
                print(show(hkdf(HashAlgorithm.Sha1, abc, abc, abc, 10)), "|", show(hkdf(HashAlgorithm.Sha256, abc, abc, abc, 9000)));
                print(show(pbkdf2(HashAlgorithm.Sha256, toUtf8("password"), toUtf8("salt"), 4096, 32)), show(pbkdf2(HashAlgorithm.Sha1, toUtf8("password"), toUtf8("salt"), 2, 20)));
                print(show(pbkdf2(HashAlgorithm.Sha256, abc, abc, 0, 16)));
                // NIST GCM test cases 1 and 2: a zero key and nonce.
                List<UInt8> zero16 = unhex("00000000000000000000000000000000");
                List<UInt8> zero12 = unhex("000000000000000000000000");
                List<UInt8> none = toUtf8("");
                print(show(seal(Cipher.Aes128Gcm, zero16, zero12, none, none)), show(seal(Cipher.Aes128Gcm, zero16, zero12, zero16, none)));
                List<UInt8> key32 = unhex("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f");
                List<UInt8> nonce = unhex("070000004041424344454647");
                List<UInt8> header = toUtf8("header");
                match (sealed(key32, nonce, header)) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                print(show(seal(Cipher.Aes256Gcm, zero16, zero12, none, none)), "|", show(seal(Cipher.Aes128Gcm, zero16, unhex("00"), none, none)), "|", keyLength(Cipher.Aes128Gcm), keyLength(Cipher.ChaCha20Poly1305));
                // RFC 8032, test 1 (an empty message) and test 2.
                List<UInt8> seed = unhex("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
                print(show(ed25519PublicKey(seed)));
                print(show(signEd25519(seed, none)));
                List<UInt8> seed2 = unhex("4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb");
                List<UInt8> public2 = unhex("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c");
                match (signEd25519(seed2, unhex("72"))) {
                    Ok(signature) => {
                        print(hex(signature));
                        print(verifyEd25519(public2, unhex("72"), signature), verifyEd25519(public2, unhex("73"), signature), verifyEd25519(public2, unhex("72"), toUtf8("short")));
                    }
                    Err(error) => print(describeError(error))
                }
                print(show(ed25519PublicKey(abc)));
                match (agreement()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (newKey(24)) {
                    Ok(bytes) => print(bytes.length, show(newKey(0))),
                    Err(error) => print(describeError(error))
                }
                return 0;
            }
            """));
    }

    // --------------------------------------------------------------------------------------------- canon.compress
    [ForeignFact(ForeignRequirement.Cargo)]
    public void DeflateZlibGzipAndZstdRoundTripAndReadOtherEncoders()
    {
        Assert.Equal("""
            3421780262 152961502 0 300286872 3421780262
            hello, hello, hello!
            frog! | 
            1560 1565:true 84:true 75:true 75:true 2:true 3:true
            3005:true 70025:true
            114:true
            120 156 true
            31 139 8 255 true
            1561
            hello
            corrupt data: member 1: the CRC-32 does not match the data
            corrupt data: the stream ends inside a stored block | corrupt data: a block of the reserved type 3 | too large: more than 3 bytes | corrupt data: shorter than a zlib header and checksum
            too large: more than 99999 bytes
            true true too large: the data is larger than 10 bytes | true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.compress.{crc32, adler32, Crc32, inflate, deflate, zlibCompress, zlibDecompress, gzip, gunzip,
                zstdCompress, zstdDecompress, CompressError, describeError};
            import canon.text.{hexDecode, hexEncode};

            fun unhex(text: String): List<UInt8> {
                return match (hexDecode(text)) {
                    Ok(bytes) => bytes,
                    Err(error) => toUtf8("?")
                };
            }

            fun textOf(result: Result<List<UInt8>, CompressError>): Result<String, CompressError> {
                List<UInt8> bytes = result?;
                return Ok(fromUtf8(bytes));
            }

            fun show(result: Result<List<UInt8>, CompressError>): String {
                return match (textOf(result)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun sample(): List<UInt8> {
                String text = "";
                for (i in 0..40) {
                    text = text + "the frog jumps over the pond, ${i % 7} times; ";
                }
                return toUtf8(text);
            }

            fun noise(count: Int): List<UInt8> {
                List<UInt8> out = [];
                Int state = 12345;
                for (i in 0..count) {
                    state = (state * 1103515245 + 12345) % 2147483648;
                    UInt8 b = (state / 65536) % 256;
                    out.add(b);
                }
                return out;
            }

            fun same(a: List<UInt8>, b: List<UInt8>): Bool {
                if (a.length != b.length) {
                    return false;
                }
                for (i in 0..a.length) {
                    if (a[i] != b[i]) {
                        return false;
                    }
                }
                return true;
            }

            fun checked(packed: List<UInt8>, data: List<UInt8>): Result<String, CompressError> {
                List<UInt8> back = inflate(packed, data.length)?;
                return Ok("${packed.length}:${same(back, data)}");
            }

            fun roundTrip(data: List<UInt8>, level: Int): String {
                List<UInt8> packed = deflate(data, level);
                return match (checked(packed, data)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun zstdCheck(text: List<UInt8>): Result<List<UInt8>, CompressError> {
                List<UInt8> z = zstdCompress(text, 3)?;
                String line = "${z.length < text.length} ${show(zstdDecompress(z, 100000)) == fromUtf8(text)} ${show(zstdDecompress(z, 10))} | ${show(zstdDecompress(toUtf8("not zstd"), 100)).length > 0}";
                return Ok(toUtf8(line));
            }

            fun kernel(n: Int): Int {
                List<UInt8> nine = toUtf8("123456789");
                print(crc32(nine), adler32(nine), crc32(toUtf8("")), adler32(toUtf8("Wikipedia")), Crc32().update(toUtf8("1234")).update(toUtf8("56789")).value());
                // zlib's own output for "hello, hello, hello!" at level 6, raw DEFLATE inside.
                print(show(zlibDecompress(unhex("789ccb48cdc9c9d751c840a214014b1e06f6"), 100)));
                // Stored, fixed and dynamic blocks written by Python's zlib.
                print(show(inflate(unhex("010500faff66726f6721"), 100)), "|", show(inflate(unhex("0300"), 100)));
                List<UInt8> text = sample();
                print(text.length, roundTrip(text, 0), roundTrip(text, 1), roundTrip(text, 6), roundTrip(text, 9), roundTrip(toUtf8(""), 6), roundTrip(toUtf8("a"), 6));
                List<UInt8> random = noise(3000);
                print(roundTrip(random, 6), roundTrip(noise(70000), 1));
                List<UInt8> zeros = [];
                zeros.resize(100000, 0);
                print(roundTrip(zeros, 6));
                List<UInt8> packed = zlibCompress(text, 6);
                print(packed[0], packed[1], show(zlibDecompress(packed, 100000)) == fromUtf8(text));
                List<UInt8> gz = gzip(text, 6);
                print(gz[0], gz[1], gz[2], gz[9], show(gunzip(gz, 100000)) == fromUtf8(text));
                List<UInt8> twice = gz[0:gz.length];
                for (b in gzip(toUtf8("!"), 1)) {
                    twice.add(b);
                }
                print(show(gunzip(twice, 100000)).length);
                // Python's gzip with a file name, and a member whose CRC-32 was changed.
                print(show(gunzip(unhex("1f8b08080000000000ff612e74787400cb48cdc9c9070086a6103605000000"), 100)));
                print(show(gunzip(unhex("1f8b08000000000000ffcb48cdc9c9070086a6103705000000"), 100)));
                print(show(inflate(unhex("010500faff66726f"), 100)), "|", show(inflate(unhex("07"), 100)), "|", show(inflate(unhex("010500faff66726f6721"), 3)), "|", show(zlibDecompress(unhex("78bb0000"), 10)));
                print(show(zlibDecompress(zlibCompress(zeros, 6), 99999)));
                print(show(zstdCheck(text)));
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void ZipArchivesReadPythonsAndWriteWhatItReads()
    {
        Assert.Equal("""
            [a/frog.txt m8 12/140 2024-05-17T13:45:30 dir=false] [b.bin m0 10/10 2001-02-03T04:05:06 dir=false] [dir/ m0 0/0 1980-01-01T00:00:00 dir=true] comment=pond
            140 ribbit ribbit  00010203040506070809 invalid: no entry 7 | invalid: no entry named 'nope'
            [notes/frog.txt m8 21/400 2026-12-10T06:30:14 dir=false] [tiny m0 1/1 2026-12-10T06:30:14 dir=false] [empty/ m0 0/0 2026-12-10T06:30:14 dir=true] comment=
            true true | invalid: 'tiny' is already in the archive | invalid: '../escape' is not a safe relative path
            504b0304140000080800c7338a5dd795bdb815000000900100000e0000006e6f7465732f66726f672e7478744b2bca4f5730b05600d38650da084a8f8ad35d1c00504b0304140000080000c7338a5d8316dc8c01000000010000000400000074696e7978504b0304140000080000c7338a5d00000000000000000000000006000000656d7074792f504b01021400140000080800c7338a5dd795bdb815000000900100000e00000000000000000000000000000000006e6f7465732f66726f672e747874504b01021400140000080000c7338a5d8316dc8c010000000100000004000000000000000000000000004100000074696e79504b01021400140000080000c7338a5d000000000000000000000000060000000000000000001000000064000000656d7074792f504b05060000000003000300a2000000880000000000
            corrupt data: the CRC-32 of 'b.bin' does not match its data
            corrupt data: no end of central directory record: not a zip archive
            true false false false false false true false
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.compress.{CompressError, describeError};
            import canon.compress.zip.{ZipArchive, ZipEntry, ZipWriter, safePath};
            import canon.text.{hexDecode, hexEncode};

            fun unhex(text: String): List<UInt8> {
                return match (hexDecode(text)) {
                    Ok(bytes) => bytes,
                    Err(error) => toUtf8("?")
                };
            }

            /// Python's zipfile: a DEFLATE entry, a stored one, a folder, and the comment "pond".
            fun pythonZip(): List<UInt8> {
                return unhex("504b0304140000000800af6db1587a2048b60c0000008c0000000a000000612f66726f672e7478742bca4c4aca2c51281a0c1400504b0304140000000000a320432a46d76c450a0000000a00000005000000622e62696e00010203040506070809504b030414000000000000002100000000000000000000000000040000006469722f504b01021400140000000800af6db1587a2048b60c0000008c0000000a0000000000000000000000800100000000612f66726f672e747874504b01021400140000000000a320432a46d76c450a0000000a000000050000000000000000000000800134000000622e62696e504b01021400140000000000000021000000000000000000000000000400000000000000000000008001610000006469722f504b050600000000030003009d000000830000000400706f6e64");
            }

            fun textOf(result: Result<List<UInt8>, CompressError>): Result<String, CompressError> {
                List<UInt8> bytes = result?;
                return Ok(fromUtf8(bytes));
            }

            fun show(result: Result<List<UInt8>, CompressError>): String {
                return match (textOf(result)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun listing(archive: ZipArchive): String {
                String line = "";
                for (entry in archive.entries) {
                    line = line + "[" + entry.name + " m${entry.method} ${entry.compressedSize}/${entry.size} ${entry.modified()} dir=${entry.isDirectory()}] ";
                }
                return line + "comment=" + archive.comment;
            }

            fun python(): Result<String, CompressError> {
                ZipArchive archive = ZipArchive.read(pythonZip())?;
                String text = listing(archive);
                List<UInt8> frog = archive.extractNamed("a/frog.txt")?;
                List<UInt8> bin = archive.extract(1)?;
                String frogText = fromUtf8(frog);
                return Ok(text + "\n" + "${frogText.length} ${frogText.substring(0, 14)} ${hexEncode(bin)} " + show(archive.extract(7)) + " | " + show(archive.extractNamed("nope")));
            }

            fun written(): Result<String, CompressError> {
                var writer = ZipWriter();
                writer.setTime(2026, 12, 10, 6, 30, 15);
                String big = "";
                for (i in 0..50) {
                    big = big + "frog ${i % 3}; ";
                }
                Bool a = writer.add("notes/frog.txt", toUtf8(big))?;
                Bool b = writer.add("tiny", toUtf8("x"))?;
                Bool c = writer.addDirectory("empty")?;
                String refused = match (writer.add("tiny", toUtf8("y"))) {
                    Ok(done) => "added?",
                    Err(error) => describeError(error)
                };
                String unsafe = match (writer.add("../escape", toUtf8("y"))) {
                    Ok(done) => "added?",
                    Err(error) => describeError(error)
                };
                List<UInt8> bytes = writer.finish();
                ZipArchive archive = ZipArchive.read(bytes)?;
                List<UInt8> back = archive.extract(0)?;
                return Ok(listing(archive) + "\n" + "${back.length == big.length} ${fromUtf8(back) == big} | " + refused + " | " + unsafe + "\n" + hexEncode(bytes));
            }

            fun corrupt(): String {
                List<UInt8> bytes = pythonZip();
                // A byte of the stored entry's data changed: its CRC-32 no longer matches.
                UInt8 changed = 99;
                bytes[90] = changed;
                return match (ZipArchive.read(bytes)) {
                    Ok(archive) => show(archive.extract(1)),
                    Err(error) => describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                match (python()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (written()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                print(corrupt());
                match (ZipArchive.read(toUtf8("not a zip at all, just text that goes on for a while"))) {
                    Ok(archive) => print("read?"),
                    Err(error) => print(describeError(error))
                }
                print(safePath("a/b.txt"), safePath("a/../b"), safePath("../b"), safePath("/etc/x"), safePath("c:/x"), safePath("a\\b"), safePath("..."), safePath(""));
                return 0;
            }
            """));
    }

    // --------------------------------------------------------------------------------------------------- canon.db
    [ForeignFact(ForeignRequirement.Cargo)]
    public void SqliteBindsParametersRollsBackAndRefusesWritesWhenReadOnly()
    {
        Assert.Equal("""
            inserted 1+1 id 1->2
            {id=1, name='Pipa', jumps=12, weight=0.25, photo=X'0001FEFF'} {id=2, name='Kassina ''the bold''', jumps=NULL, weight=-1.5, photo=NULL} 
            transaction true | constraint failed: UNIQUE constraint failed: frog.name | autocommit true
            n=4 total=21 last=Rana ghost=0
            missing=true after injection n=5
            SELECT name, jumps * 2 AS twice FROM frog WHERE jumps >= 5 ORDER BY jumps DESC -> {name='Pipa', twice=24} {name='Hyla', twice=14} | {name='Pipa', twice=24} 
            updated 3 deleted 2
            constraint failed: NOT NULL constraint failed: frog.name | SQL error: near "SELEKT": syntax error | SQL error: no such table: pond | SQL error: 2 values for 1 parameters in: SELECT ? | SQL error: more than one statement (use executeScript): SELECT 1; SELECT 2
            7 42 2.75 7 true [] abc 3 false 0
            {body='kept between connections'} | read-only: attempt to write a readonly database
            cannot open the database: unable to open database file
            'it''s' X'6162' NULL 1.5 true
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.db.{Database, Statement, Row, DbValue, DbError, describeError, sqliteVersion};

            fun lines(rows: List<Row>): String {
                String out = "";
                for (row in rows) {
                    out = out + "{" + row.toString() + "} ";
                }
                return out;
            }

            fun failing(result: Result<Int, DbError>): String {
                return match (result) {
                    Ok(count) => "ok ${count}",
                    Err(error) => describeError(error)
                };
            }

            fun addFrogs(db: Database): Result<Bool, DbError> {
                Int a = db.execute("INSERT INTO frog (name, jumps) VALUES (?, ?)", [DbValue.text("Hyla"), DbValue.integer(7)])?;
                Int b = db.execute("INSERT INTO frog (name, jumps) VALUES (?, ?)", [DbValue.text("Rana"), DbValue.integer(2)])?;
                return Ok(true);
            }

            fun addThenFail(db: Database): Result<Bool, DbError> {
                Int a = db.execute("INSERT INTO frog (name, jumps) VALUES (?, ?)", [DbValue.text("Ghost"), DbValue.integer(1)])?;
                // The name is UNIQUE: this fails, and the transaction takes Ghost back with it.
                Int b = db.execute("INSERT INTO frog (name, jumps) VALUES (?, ?)", [DbValue.text("Pipa"), DbValue.integer(1)])?;
                return Ok(true);
            }

            fun memory(): Result<String, DbError> {
                using var db = Database.memory()? {
                    Bool made = db.executeScript("CREATE TABLE frog (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, jumps INTEGER, weight REAL, photo BLOB); CREATE INDEX frog_jumps ON frog (jumps);")?;
                    List<UInt8> photo = [0, 1, 254, 255];
                    Int one = db.execute("INSERT INTO frog (name, jumps, weight, photo) VALUES (?, ?, ?, ?)", [DbValue.text("Pipa"), DbValue.integer(12), DbValue.real(0.25), DbValue.blob(photo)])?;
                    Int firstId = db.lastInsertId();
                    Int two = db.execute("INSERT INTO frog (name, jumps, weight) VALUES (?, ?, ?)", [DbValue.text("Kassina 'the bold'"), DbValue.none(), DbValue.real(-1.5)])?;
                    String text = "inserted ${one}+${two} id ${firstId}->${db.lastInsertId()}\n";
                    List<Row> all = db.query("SELECT id, name, jumps, weight, photo FROM frog ORDER BY id")?;
                    text = text + lines(all) + "\n";
                    Bool committed = db.transaction(addFrogs)?;
                    String rolled = match (db.transaction(addThenFail)) {
                        Ok(done) => "committed?",
                        Err(error) => describeError(error)
                    };
                    text = text + "transaction ${committed} | ${rolled} | autocommit ${db.isAutocommit()}\n";
                    List<Row> ghosts = db.query("SELECT 1 FROM frog WHERE name = 'Ghost'")?;
                    Row? counted = db.queryOne("SELECT count(*) AS n, sum(jumps) AS total, max(name) AS last FROM frog")?;
                    if (counted != null) {
                        text = text + "n=${counted.integer("n")} total=${counted.integer("total")} last=${counted.text("last")} ghost=${ghosts.length}\n";
                    }
                    Row? none = db.queryOne("SELECT * FROM frog WHERE id = ?", [DbValue.integer(99)])?;
                    text = text + "missing=${none == null} ";
                    // A name that tries to end the statement stays a value.
                    Int evil = db.execute("INSERT INTO frog (name) VALUES (?)", [DbValue.text("x'); DROP TABLE frog; --")])?;
                    Row? still = db.queryOne("SELECT count(*) AS n FROM frog")?;
                    if (still != null) {
                        text = text + "after injection n=${still.integer("n")}\n";
                    }
                    using var statement = db.prepare("SELECT name, jumps * 2 AS twice FROM frog WHERE jumps >= :least ORDER BY jumps DESC")? {
                        Bool bound = statement.bindNamed(":least", DbValue.integer(5))?;
                        List<Row> first = statement.rows()?;
                        text = text + statement.expandedSql() + " -> " + lines(first);
                        statement.reset();
                        Bool again = statement.bindNamed(":least", DbValue.integer(10))?;
                        List<Row> second = statement.rows()?;
                        text = text + "| " + lines(second) + "\n";
                    }
                    Int updated = db.execute("UPDATE frog SET jumps = jumps + 1 WHERE jumps IS NOT NULL")?;
                    Int deleted = db.execute("DELETE FROM frog WHERE jumps IS NULL")?;
                    text = text + "updated ${updated} deleted ${deleted}\n";
                    text = text + failing(db.execute("INSERT INTO frog (jumps) VALUES (1)")) + " | " + failing(db.execute("SELEKT 1")) + " | " + failing(db.execute("SELECT * FROM pond")) + " | " + failing(db.execute("SELECT ?", [DbValue.integer(1), DbValue.integer(2)])) + " | " + failing(db.execute("SELECT 1; SELECT 2"));
                    Row? typed = db.queryOne("SELECT 7 AS i, '42' AS s, 2.75 AS r, NULL AS z, x'616263' AS b")?;
                    if (typed != null) {
                        text = text + "\n" + "${typed.integer("i")} ${typed.integer("s")} ${typed.real("r")} ${typed.real("i")} ${typed.isNull("z")} [${typed.text("z")}] ${typed.text("b")} ${typed.blob("b").length} ${typed.has("q")} ${typed.integer("q")}";
                    }
                    return Ok(text);
                }
            }

            /// Two connections to one named database in memory: what the first writes, the second reads, read-only.
            fun shared(path: String): Result<String, DbError> {
                using var db = Database.open(path)? {
                    Bool made = db.executeScript("CREATE TABLE IF NOT EXISTS note (body TEXT)")?;
                    Int added = db.execute("INSERT INTO note VALUES (?)", [DbValue.text("kept between connections")])?;
                    using var reader = Database.openReadOnly(path)? {
                        List<Row> rows = reader.query("SELECT body FROM note")?;
                        String refused = failing(reader.execute("INSERT INTO note VALUES ('no')"));
                        return Ok(lines(rows) + "| " + refused);
                    }
                }
            }

            fun kernel(n: Int): Int {
                match (memory()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (shared("file:canon-db-kernel?mode=memory&cache=shared")) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (Database.openReadOnly("no/such/folder/x.db")) {
                    Ok(db) => print("opened?"),
                    Err(error) => print(describeError(error))
                }
                print(DbValue.text("it's").toSql(), DbValue.blob(toUtf8("ab")).toSql(), DbValue.none().toSql(), DbValue.real(1.5).toSql(), sqliteVersion().startsWith("3."));
                return 0;
            }
            """));
    }

    // ---------------------------------------------------------------------- TLS (canon.net, canon.http, canon.ws)
    [ForeignFact(ForeignRequirement.Cargo)]
    public void TlsHandshakesOnLoopbackRefuseBadCertificatesAndCarryHttps()
    {
        Assert.Equal("""
            handshake true client=TLSv1_3 http/1.1 server=TLSv1_3 http/1.1 | ping over TLS | pong | 30000 bytes same=true | rest 0 | TLS with localhost: TLS: TLS is already running on this connection
            the TLS connection to example.com: TLS: invalid peer certificate: certificate not valid for name "example.com"; certificate is only valid for DnsName("localhost") or IpAddress(127.0.0.1)
            the TLS connection to localhost: TLS: invalid peer certificate: UnknownIssuer
            the TLS connection to localhost: TLS: invalid peer certificate: UnknownIssuer
            TLS with localhost: TLS: no certificate in the roots given
            TLS for a connection accepted listening on 127.0.0.1:0: TLS: the certificate and the key do not go together: keys may not be consistent: KeyMismatch
            TLS with not a host!: TLS: 'not a host!' is not a server name
            [] TLS: TLS is not started on this connection
            served 1: 200 hello pipa over https (TLSv1_3 http/1.1)
            the TLS connection to localhost: timed out
            not supported: the scheme 'ftp' (http and https only)
            WebSocket handshake: the scheme 'http' (ws and wss only)
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.net.{TcpServer, TcpStream, NetError, describeError};
            import canon.http.{Request, Response, Client, HttpError, readResponse, writeRequest};
            include canon.http as http;
            import canon.http.server.{Server};
            import canon.ws.{WebSocket, WsError};
            include canon.ws as ws;

            // A test CA (100 years), a leaf for localhost and 127.0.0.1 signed by it, and an unrelated CA, made with openssl.
            fun caPem(): String {
                return "-----BEGIN CERTIFICATE-----\nMIIBpzCCAU2gAwIBAgIUS/ZyjyEIFBGE/ZuZiF2I1cYlOsUwCgYIKoZIzj0EAwIw\nIDEeMBwGA1UEAwwVRnJvZ2xldCBDYW5vbiB0ZXN0IENBMCAXDTI2MTIxMDA1NDQ0\nNFoYDzIxMjYxMTE2MDU0NDQ0WjAgMR4wHAYDVQQDDBVGcm9nbGV0IENhbm9uIHRl\nc3QgQ0EwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAS3WYN2ECnXWrMJOTt19iak\nBN4LxS0UAUEIjPqorKnp2uFlmaBpHsjNHS5gaLIowyDMBET18Iv0uH3kYY7YQprm\no2MwYTAdBgNVHQ4EFgQUYmWXouVfx95GLTWwORiZpieD0L8wHwYDVR0jBBgwFoAU\nYmWXouVfx95GLTWwORiZpieD0L8wDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8E\nBAMCAQYwCgYIKoZIzj0EAwIDSAAwRQIgBSEjkvY9REv0lj5bmOaUAHDtDY/UM7kl\nKBZWVelB3K0CIQDtlpmXHZyJ1CAlYNZGWA81uW0bl5c/Fa+8ECQy+UNV0Q==\n-----END CERTIFICATE-----\n";
            }

            fun leafPem(): String {
                return "-----BEGIN CERTIFICATE-----\nMIIByTCCAW6gAwIBAgIUPsI1KNYFpfK3lhv9JbfmI6iBBE8wCgYIKoZIzj0EAwIw\nIDEeMBwGA1UEAwwVRnJvZ2xldCBDYW5vbiB0ZXN0IENBMCAXDTI2MTIxMDA1NDQ0\nNFoYDzIxMjYxMTE2MDU0NDQ0WjAUMRIwEAYDVQQDDAlsb2NhbGhvc3QwWTATBgcq\nhkjOPQIBBggqhkjOPQMBBwNCAASmLJmq6OX8eOEYVmbeEGf9XDf/mpXJp+co7Mik\n4jeTDA4gvxBfSa3Nf9kfimk3PHHh8VZkVTBmZ8EJgXnawjJZo4GPMIGMMAkGA1Ud\nEwQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMBoGA1Ud\nEQQTMBGCCWxvY2FsaG9zdIcEfwAAATAdBgNVHQ4EFgQU/zeuSHlrknVIo08aamnT\nc6j4IaAwHwYDVR0jBBgwFoAUYmWXouVfx95GLTWwORiZpieD0L8wCgYIKoZIzj0E\nAwIDSQAwRgIhAOJTPer15Ixuo4h8bBSOHceGiMH34HctqF7gcufrmMRpAiEAmgP8\nuo06ag80CY/s9OTd5P1lQU5fl6EbeAvTlh9ks0o=\n-----END CERTIFICATE-----\n";
            }

            fun leafKey(): String {
                return "-----BEGIN PRIVATE KEY-----\nMIGHAgEAMBMGByqGSM49AgEGCCqGSM49AwEHBG0wawIBAQQgRDtD8KS/jNEg6vgi\nEBpsOWsM5q84ZzzBC+ppzn1DSv6hRANCAASmLJmq6OX8eOEYVmbeEGf9XDf/mpXJ\np+co7Mik4jeTDA4gvxBfSa3Nf9kfimk3PHHh8VZkVTBmZ8EJgXnawjJZ\n-----END PRIVATE KEY-----\n";
            }

            fun otherPem(): String {
                return "-----BEGIN CERTIFICATE-----\nMIIBfDCCASOgAwIBAgIUYzZTmrC+xGcWFgP16GAQNfP+kUswCgYIKoZIzj0EAwIw\nEzERMA8GA1UEAwwIT3RoZXIgQ0EwIBcNMjYxMjEwMDU0NjMxWhgPMjEyNjExMTYw\nNTQ2MzFaMBMxETAPBgNVBAMMCE90aGVyIENBMFkwEwYHKoZIzj0CAQYIKoZIzj0D\nAQcDQgAED/Nj4Bv0AQ/gg7fpjpqL6OPzERv4BMq7NyYPyXtt6D+BSlYjLEDzjY8+\nhdyB2RB+HDHjwIgLZpiv2zmeq0HBc6NTMFEwHQYDVR0OBBYEFOv3iEVkOUjMw57G\nyWlBdCChV5PUMB8GA1UdIwQYMBaAFOv3iEVkOUjMw57GyWlBdCChV5PUMA8GA1Ud\nEwEB/wQFMAMBAf8wCgYIKoZIzj0EAwIDRwAwRAIgOmvCqtE23h6rKXWMTu2LKf2J\n1jvcYpkVR2ukGx4IlVgCIGNIqo/vsnDd/4ytJvjh+obi/JolX3T132qSxj54e6tc\n-----END CERTIFICATE-----\n";
            }

            fun otherKey(): String {
                return "-----BEGIN PRIVATE KEY-----\nMIGHAgEAMBMGByqGSM49AgEGCCqGSM49AwEHBG0wawIBAQQg4pkgUtsBjzxUeNhL\nnth6bx8Rbfnr6mWm9yZofQWG1kehRANCAAQP82PgG/QBD+CDt+mOmovo4/MRG/gE\nyrs3Jg/Je23oP4FKViMsQPONjz6F3IHZEH4cMePAiAtmmK/bOZ6rQcFz\n-----END PRIVATE KEY-----\n";
            }

            /// A TCP pair: the server's end first.
            class Pair {
                var server: TcpStream;
                var client: TcpStream;

                init(server: TcpStream, client: TcpStream) {
                    this.server = server;
                    this.client = client;
                }

                fun close() {
                    this.server.dispose();
                    this.client.dispose();
                }
            }

            fun pairOf(listener: TcpServer): Result<Pair, NetError> {
                TcpStream client = TcpStream.connect("127.0.0.1", listener.port(), 2000)?;
                TcpStream server = listener.accept(2000)?;
                return Ok(Pair(server, client));
            }

            fun strings(a: String, b: String): List<String> {
                List<String> out = [];
                out.add(a);
                if (b != "") {
                    out.add(b);
                }
                return out;
            }

            /// Both handshakes, one step each in turn, as one thread holding both ends must.
            fun handshakes(pair: Pair, name: String, roots: String, chain: String, key: String): Result<Bool, NetError> {
                Bool client = pair.client.startTls(name, roots, strings("h2", "http/1.1"), false)?;
                Bool server = pair.server.acceptTls(chain, key, strings("http/1.1", ""), false)?;
                Int rounds = 0;
                while ((!client || !server) && rounds < 10000) {
                    if (!client) {
                        client = pair.client.handshake(false)?;
                    }
                    if (!server) {
                        server = pair.server.handshake(false)?;
                    }
                    rounds = rounds + 1;
                }
                return Ok(client && server);
            }

            fun talk(listener: TcpServer): Result<String, NetError> {
                Pair pair = pairOf(listener)?;
                Bool done = handshakes(pair, "localhost", caPem(), leafPem(), leafKey())?;
                String text = "handshake ${done} client=${pair.client.tlsSession()} server=${pair.server.tlsSession()}";
                pair.client.writeText("ping over TLS\n")?;
                String? heard = pair.server.readLine()?;
                pair.server.writeText("pong\n")?;
                String? answer = pair.client.readLine()?;
                List<UInt8> big = [];
                for (i in 0..30000) {
                    UInt8 b = i % 251;
                    big.add(b);
                }
                pair.client.write(big)?;
                List<UInt8> back = pair.server.readExact(30000)?;
                Bool same = true;
                for (i in 0..30000) {
                    if (back[i] != big[i]) {
                        same = false;
                    }
                }
                pair.client.shutdownWrite()?;
                List<UInt8> rest = pair.server.readAll()?;
                String again = match (pair.client.startTls("localhost", caPem(), null, false)) {
                    Ok(b) => "started twice?",
                    Err(error) => describeError(error)
                };
                pair.close();
                return Ok(text + " | " + (heard ?? "-") + " | " + (answer ?? "-") + " | 30000 bytes same=${same} | rest ${rest.length} | " + again);
            }

            /// The client's error when a handshake fails.
            fun refused(listener: TcpServer, name: String, roots: String, chain: String, key: String): String {
                return match (pairOf(listener)) {
                    Ok(pair) => outcome(pair, name, roots, chain, key),
                    Err(error) => describeError(error)
                };
            }

            fun outcome(pair: Pair, name: String, roots: String, chain: String, key: String): String {
                String text = match (handshakes(pair, name, roots, chain, key)) {
                    Ok(done) => "handshake ${done}?",
                    Err(error) => describeError(error)
                };
                pair.close();
                return text;
            }

            fun answer(request: Request, response: Response): Void {
                response.setText("hello ${request.params.get("name") ?? "?"} over https");
            }

            fun netToHttp(result: Result<Bool, NetError>): Result<Bool, HttpError> {
                return match (result) {
                    Ok(done) => Ok(done),
                    Err(error) => Err(HttpError.Network(describeError(error)))
                };
            }

            fun handshakesForHttp(pair: Pair): Result<Bool, HttpError> {
                return netToHttp(handshakes(pair, "127.0.0.1", caPem(), leafPem(), leafKey()));
            }

            fun netVoid(result: Result<Void, NetError>): Result<Bool, HttpError> {
                return match (result) {
                    Ok(nothing) => Ok(true),
                    Err(error) => Err(HttpError.Network(describeError(error)))
                };
            }

            /// canon.http's server on a connection whose TLS handshake ran step by step, a request written by hand.
            fun https(pair: Pair): Result<String, HttpError> {
                Bool done = handshakesForHttp(pair)?;
                var server = Server();
                server.useTls(leafPem(), leafKey());
                server.get("/frogs/{name}", answer);
                Request request = Request.of("GET", "/frogs/pipa");
                request.headers.set("Host", "127.0.0.1");
                request.headers.set("Connection", "close");
                Bool written = writeRequest(pair.client, request)?;
                Bool ended = netVoid(pair.client.shutdownWrite())?;
                Int served = server.serveConnection(pair.server)?;
                Response response = readResponse(pair.client, "GET", null)?;
                return Ok("served ${served}: ${response.status} ${response.text()} (${pair.client.tlsSession()})");
            }

            fun kernel(n: Int): Int {
                match (TcpServer.listen("127.0.0.1", 0)) {
                    Ok(listener) => {
                        match (talk(listener)) {
                            Ok(text) => print(text),
                            Err(error) => print(describeError(error))
                        }
                        print(refused(listener, "example.com", caPem(), leafPem(), leafKey()));
                        print(refused(listener, "localhost", otherPem(), leafPem(), leafKey()));
                        print(refused(listener, "localhost", "", leafPem(), leafKey()));
                        print(refused(listener, "localhost", "not a certificate", leafPem(), leafKey()));
                        print(refused(listener, "localhost", caPem(), leafPem(), otherKey()));
                        print(refused(listener, "not a host!", caPem(), leafPem(), leafKey()));
                        match (pairOf(listener)) {
                            Ok(pair) => {
                                String plain = match (pair.client.handshake(false)) {
                                    Ok(b) => "handshake without TLS?",
                                    Err(error) => describeError(error)
                                };
                                print("[" + pair.client.tlsSession() + "] " + plain.substring(plain.indexOf("TLS:"), plain.length - plain.indexOf("TLS:")));
                                pair.close();
                            }
                            Err(error) => print(describeError(error))
                        }
                        match (pairOf(listener)) {
                            Ok(pair) => {
                                match (https(pair)) {
                                    Ok(text) => print(text),
                                    Err(error) => print(http.describeError(error))
                                }
                                pair.close();
                            }
                            Err(error) => print(describeError(error))
                        }
                        // The client goes https (a TLS handshake nobody answers here, so it times out) and refuses other schemes.
                        var client = Client();
                        client.timeoutMs = 300;
                        client.rootsPem = caPem();
                        match (client.get("https://localhost:${listener.port()}/")) {
                            Ok(response) => print("answered?"),
                            Err(error) => print(http.describeError(error))
                        }
                        match (client.get("ftp://localhost/")) {
                            Ok(response) => print("answered?"),
                            Err(error) => print(http.describeError(error))
                        }
                        match (WebSocket.connect("http://localhost/", 300, null, "")) {
                            Ok(socket) => print("opened?"),
                            Err(error) => print(ws.describeError(error))
                        }
                        listener.dispose();
                    }
                    Err(error) => print(describeError(error))
                }
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------------ canon.image
    [ForeignFact(ForeignRequirement.Cargo)]
    public void PngReadsEveryColourTypeDepthAndInterlaceAndWritesWhatFfmpegReads()
    {
        Assert.Equal("""
            rgba8 13x11 #00000000 #e4e678dc #13170114 crc true
            rgb16i 13x11 #0000ffff #e9e973ff #1317feff crc true
            gray1 13x11 #000000ff #000000ff #000000ff crc true
            gray4t 13x11 #000000ff #666666ff #222222ff crc true
            ga16 13x11 #00000000 #ebebebe8 #14141417 crc true
            pal2i 13x11 #ff000080 #0000ffff #ff000080 crc true
            rgb8t 13x11 #000007ff #e4e607ff #13170700 crc true
            rgba round trip true 6 | opaque #090909ff 2 89504e470d0a1a0a0000000d49484452000000030000000208020000001216f14d000000174944415478da63f8cfc000c58c4cccbf7effe1e4e404003bfe0610f976a5910000000049454e44ae426082
            corrupt image: the CRC of the IHDR chunk
            corrupt image: a chunk cut off at byte 57
            corrupt image: no PNG signature
            png jpeg gif webp []
            too large: 13 × 11 pixels, the limit is 100
            invalid: a picture of 0 × 5
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.image.{Image, ImageError, describeError, decodePng, encodePng, detectFormat};
            import canon.compress.{crc32};
            import canon.text.{hexDecode, hexEncode};

            fun unhex(text: String): List<UInt8> {
                return match (hexDecode(text)) {
                    Ok(bytes) => bytes,
                    Err(error) => toUtf8("?")
                };
            }

            fun png_rgba8(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b0806000000a4b207610000000c74455874436f6d6d656e740066726f67d6d11d8b000000814944415478da9dd0af6f836010c6f1879f2def4826206966304b08a6139885048d42a03118c4148233e82698a5ba4156b7761a3dcbf424b9bf63b70eb564cbba4b3ef2f27ddf03643c4085809f00410e441510b740da03d9001467a01c817a029a19e8346ca03c6857d13f97b0d1842e0c610a4bd86225d6c2114adc0857197880af5c5d2906c98bd20000008249444154d758980b6b612f568bb5322f25490252829460fe0121f6c84a43525942b7454e7e59d15ddd52d0f474df0d14edceb4dd8f141f267a3cce949e343c23f560ab6bfcf3104fd8fef6e92fce425dfc700829c9330029414a70be61d41eab2664bf4b38d8e51ced2b8e0f2da7c79eb3d3c0c5cb99cb71e4fa75e2e66de6eefd036fc24646d276cb000000000049454e44ae426082");
            }

            fun png_rgb16i(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b10020000010c477ce30000000c74455874436f6d6d656e740066726f67d6d11d8b0000010d4944415478daa592bf6b136118c71fdb2292410209bc011d020ed9ce8c92a53704db29bd7f20e132094e2f68a61692cd43043b498640b235835a109540070f5231e0a2083144d1438bd4b3492ebf2e4993f4bcef1b8f7472e90d1f3ef7bcef3dcffb3ecf11b98fe31464f012d1416ef1f28a281146cc54c54a227c906b66ffad102575c74984937a6bbd2027f566d65493fabb3714f16373260a5615f161c49fd4ed2272b564b02daf10a5f451093c32c08f6e9824c371227ec9986e25c29261173351c9e8760ab264b4d6ab8a641c3f3655c9f8f9dd3de3a312b612f5acff5314c269bd726d7959f44bce2b9dd26b3a05349c369607d36550ab80fb35b0de107709689231df43f2a902ce94a57b11b7e8c5ce84130000010e494441544de3ac0c4ec6e06013b4f2e09f63f0d7ad555f3c256f7f085e0959f600ec5f07bb71b073029e04d7bc4c4413191c6e8296f096c78066aa838d58de54bf7e4e974df5ed1dad62aacf46fb35537df2a0de30d52c737732ee38018df1b34f113fe3f3bd589ef1d97622ccf8742b5d66fcf44626caf878a455181fbd2fc88cdbc5fd1ae3c37b5585f1c146bdc178ff9aa932deedb823b8ad201dd17c27e872b67311171dc36dbcbecd9465f73038af873d0bec884e62945e3f7fef2eba0a1e19ab4477c7b99c2f1eb2a631df61c83abd0a9ffc808f5fc3ed87f0e137f8e005bc7f19de6bc2ade7f0ce0abc5d5fc3af49e259cc627a5f4ce410b44b82622e4311b7f3e7fca5f0dd7391a77f01d152657ce2d4a87c0000000049454e44ae426082");
            }

            fun png_gray1(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b01000000008cc93acc0000000c74455874436f6d6d656e740066726f67d6d11d8b000000154944415478da63080d605cf58f69f50ae6066d96d5bf1956ad236447990000001549444154600cfdcd141ac1cc708925f41f43680000d0590c1fb58a7f360000000049454e44ae426082");
            }

            fun png_gray4t(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b04000000004429b5bc0000000c74455874436f6d6d656e740066726f67d6d11d8b0000000274524e53000506f939b7000000234944415478da636054764def5c7d8051480904449804c1408059590a040459a07c86b08a597bee7db3b1ac00000024494441547d10604c0729139207ab6304aaf305aa12921267017381ea569f7d0f3432010093860f475223e7c60000000049454e44ae426082");
            }

            fun png_ga16(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b10040000005e2b13a90000000c74455874436f6d6d656e740066726f67d6d11d8b000000634944415478dabd90310e8250104447a53276df447b13e8ec09b51da1dff677f60b67003d02c1c613fc6dbcc0bf0378830de11062f000d038c94ba679c50c30c63820b2406280cc0336078a10a85aa029011703be07ba1a185260051c2e5f69ff634e5f7fa5a56c48645f25000000644944415480f36d4bbbd3f6fd63460f80e305cbc3641c53649912c39479269b33152153d5323525938b997ccfd4d54c43ca341e717ffceb88eb6b1cf91c074ecce8c1642f8e8a712a9155498c4ae6556cae52842a55abd2942a2e56f1bd4a57ab0ca9ca07e29c7e96e3e196860000000049454e44ae426082");
            }

            fun png_pal2i(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b0203000001aedbdf640000000c74455874436f6d6d656e740066726f67d6d11d8b0000000c504c5445ff000000ff000000ff090807a2d262c00000000274524e5380004d105573000000244944415478da6360606460006386158c2b9818183a3a183b188034c3dd0b8ce53f99d2129839cfb2d40b4fe30000002449444154a47d66282f60f0f3f373607cc2c07087292b2bab8179afb7b71e4b1603c32700ec061183c94b1c4a0000000049454e44ae426082");
            }

            fun png_rgb8t(): List<UInt8> {
                return unhex("89504e470d0a1a0a0000000d494844520000000d0000000b08020000002bd090360000000c74455874436f6d6d656e740066726f67d6d11d8b0000000674524e53001300170007ceebca95000000404944415478daad8f310d835000055f5b924b9a6e0c3860ec8e87ef81b5334f034b15e0010f78c003793a4a15c0c0e5c65b4e12b56845278ae8c520463189592c62159bb8e94897f90000004149444154a9d93b1d7a57a3333ef4ae9e2f1d5afdf35398dab4a633c5f46630a399cc6c16b39acdfbc7f7e28fcfc51fa10e6de842097d18c218a6308725ac610b3f5c6f2bb2e92982bc0000000049454e44ae426082");
            }

            fun summary(name: String, bytes: List<UInt8>, expected: Int): Result<String, ImageError> {
                Image image = decodePng(bytes)?;
                Int sum = crc32(image.pixels);
                return Ok("${name} ${image.width}x${image.height} ${image.hexAt(0, 0)} ${image.hexAt(12, 10)} ${image.hexAt(1, 1)} crc ${sum == expected}");
            }

            fun check(name: String, bytes: List<UInt8>, expected: Int): String {
                return match (summary(name, bytes, expected)) {
                    Ok(text) => text,
                    Err(error) => name + " " + describeError(error)
                };
            }

            fun failing(bytes: List<UInt8>): String {
                return match (decodePng(bytes)) {
                    Ok(image) => "read?",
                    Err(error) => describeError(error)
                };
            }

            fun roundTrip(): Result<String, ImageError> {
                Image source = decodePng(png_rgba8())?;
                List<UInt8> written = encodePng(source, 6);
                Image back = decodePng(written)?;
                var small = Image(3, 2);
                small.setPixel(0, 0, 255, 0, 0);
                small.setPixel(1, 0, 0, 255, 0);
                small.setPixel(2, 0, 0, 0, 255);
                small.setPixel(0, 1, 1, 2, 3);
                small.setPixel(1, 1, 250, 251, 252);
                small.setPixel(2, 1, 9, 9, 9);
                List<UInt8> opaque = encodePng(small, 9);
                Image again = decodePng(opaque)?;
                return Ok("rgba round trip ${crc32(back.pixels) == crc32(source.pixels)} ${written[25]} | opaque ${again.hexAt(2, 1)} ${opaque[25]} ${hexEncode(opaque)}");
            }

            fun kernel(n: Int): Int {
                print(check("rgba8", png_rgba8(), 1861707141));
                print(check("rgb16i", png_rgb16i(), 752987832));
                print(check("gray1", png_gray1(), 2647690975));
                print(check("gray4t", png_gray4t(), 1012015484));
                print(check("ga16", png_ga16(), 3746028690));
                print(check("pal2i", png_pal2i(), 3043681513));
                print(check("rgb8t", png_rgb8t(), 4128718276));
                match (roundTrip()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                List<UInt8> broken = png_rgba8();
                UInt8 changed = 0;
                broken[23] = changed;
                print(failing(broken));
                print(failing(png_rgba8()[0:60]));
                print(failing(toUtf8("GIF89a and the rest")));
                print(detectFormat(png_gray1()), detectFormat(unhex("ffd8ffe0")), detectFormat(toUtf8("GIF89a")), detectFormat(toUtf8("RIFF....WEBPVP8 ")), "[" + detectFormat(toUtf8("text")) + "]");
                match (decodePng(png_rgba8(), 100)) {
                    Ok(image) => print("read?"),
                    Err(error) => print(describeError(error))
                }
                match (Image.create(0, 5)) {
                    Ok(image) => print("made?"),
                    Err(error) => print(describeError(error))
                }
                return 0;
            }
            """));
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void BaselineJpegDecodesWithinTwoLevelsOfFfmpeg()
    {
        Assert.Equal("""
            4:2:0 16x16 max 2 mean 62
            4:4:4 16x16 max 2 mean 1
            not supported: progressive JPEG
            corrupt image: no JPEG start of image
            corrupt image: a segment of 102 bytes at 88
            too large: 16 × 16 pixels, the limit is 100
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.image.{Image, ImageError, describeError};
            import canon.image.jpeg.{decodeJpeg};
            import canon.text.{hexDecode};

            fun unhex(text: String): List<UInt8> {
                return match (hexDecode(text)) {
                    Ok(bytes) => bytes,
                    Err(error) => toUtf8("?")
                };
            }

            // 16 x 16 pictures that ffmpeg encoded (4:2:0, 4:4:4) and what ffmpeg decodes them to, RGB.
            fun jpeg420(): List<UInt8> {
                return unhex("ffd8fffe000f4c61766336332e312e31303200ffdb0043000804040404040505050505050606060606060606060606060607070708080807070706060707080808080909090808080809090a0a0a0c0c0b0b0e0e0e111114ffc400660001010000000000000000000000000000060701010100000000000000000000000000000102100001030501010000000000000000000012131161060500922215311100000405040301000000000000000000151213141106002341051607a291b26162ffc00011080010001003012200021100031100ffda000c03010002110311003f009fda694f60784128508f46619fb89ad34a7b03c20942847a330ce25b4d29ec0f08230a11e8cc33f713da694f60784128508f46619fb97acce0246b83831f58ef063e0281e1f9764cc68e369f488dd4d3864cdcdeea75afffd9");
            }

            fun jpeg444(): List<UInt8> {
                return unhex("ffd8fffe000f4c61766336332e312e31303200ffdb0043000804040404040505050505050606060606060606060606060607070708080807070706060707080808080909090808080809090a0a0a0c0c0b0b0e0e0e111114ffc40068000101000000000000000000000000000007060101010101000000000000000000000000060503071000010305010100000000000000000000121311610605009222153111000102040603010000000000000000001112131514052262410406009492851721ffc00011080010001003011200021200031200ffda000c03010002110311003f003fb4d29ec0f08250a11e8cc33f712ed34a7b03c208c2847a330cfdc47acac7da4dd0283fb0989ee9b6dcb6352f21fa575958fb49ba0507f61333dd36db96c6a5e43f71db75e8722e75c18027c893c13b6ebd0e45ce3833404f912793569a53d81e104a1423d19867132d34a7b03c20942847a330cfdcabacac7da4dd0283fb0989ee9b6dcb6352f21fa535958fb49ba0507f61313dd36db96c6a5e43f7bb6dbaf439173ae0c013e449e09db75e8722e71c19a027c893cfffd9");
            }

            fun rgb420(): List<UInt8> {
                return unhex("0002f90205fc1f00fb2102fd4403004605006402006705007d01fb8206ff9d00f6a304fcbf0100c60800e00000e50500080bff0b0eff2708ff2d0eff4908004f0e026c0a00700e00870bff8a0effa809ffad0effc80a00cd0f00eb0b00ee0e020422e80826ec2020e42828ec3a1d094225115e1e026222068323eb8424eca521e2a925e6be1e06c2220ade2007df21080c2af01331f72d2df12d2df1472a16472a166525096c2c108a2af29030f8b12deeaf2becca2a12c82810e4260dea2c130040040042061a3f0324490d3f3ee94948f36348ed6449ee7f3f038242069a3e00a64a09c03ce5cc48f1e544ede847f005480c0a4d11274c10294e124c4bf64e4df86a4ff46f54f987470b8e4e12a64a09ac500fcc48f1d24ef7eb4af3f251fa0060000365041f60042364084362ed4665f05f64eb6469f0815d038662089f6002a36406c161eac666efe261eee867f40769080c6e0d27680c2f70144968f3506ffa686df46c71f88a660c8d690fa96a0cad6e10ca6af3cd6df6ed6cf9f06ffc0380ee0784f22183ef2385f1418102428203627d026782078085ec8388efa283eea485f0c48203c68405df8200e285030c89f7108dfb298bf72f91fd4686074c8c0d6b860b708b10898ef58c91f8aa8bf6b091fcc98708cf8d0ee78a08eb8e0c05a0ea09a4ee209feb28a7f33b9c0043a4065f9e0363a20781a3ec85a7f0a09feca8a7f4bd9e01c5a609dda005e1a4090da8f214aff92cabf72cabf749aa0c49aa0c66a50a6dac1189abf490b2fbadacf9adacf9caab0ecaab0ee4a70cebae1300c10700c20819bf0722c81041c0df4bcae965c6ed66c7ee7ec00480c2069abf09a4c913c2c0e3cccaede7c6ece8c7ed05c90f09cd1325cb1327cd154fceed51d0ef6ccdf470d1f886c80c8bcd11a7cc16a9ce18cfcdf0d1cff2eecdf3f3d2f803e00006e3001ee20022e60042e1fa46e5fe5ee1fc61e4ff82e00087e500a2e200a5e500c4dffac7e2fddfe2fce3e6ff0ce9000fec0226ea002ef20647e6ff4feeff67eaff6aedff8be90090ee03aaea00b2f207cae5ffd1ecffe8ebffecefff");
            }

            fun rgb444(): List<UInt8> {
                return unhex("0201ff0c01fb1d02ff2c00f84004045001006102006b02008100ff8d02fd9b00feae01fbbd0102d20200df0000eb02000011ff120dff210ffb320fff3e0f004f10015e1100700f007f11ff900dffa20ffdb20effbf1000cf0f02df1200f00e000021fe111ffa1b1ffa3122fb3d1e005321005d20016f1f008022ff8f1df99d21fdaf1ffabf2002d11e00df2204ee1d000030fb1131ff2033fb302cf33c34064d2c005d2e006f2f007d30fc8f30ffa034fcaf2af3bd3408cc2b00de2f00ef2f00033f000f3e00203e022e4608443bf65044fc6344ff6e41fe833f008f3e009f3c01af470ac23af6d145fee242ffef42ff004f000d50012651022f50014151fc4a50fc6252fd7052ff7f4f008f5104a44e01b15104bf4ffbcc52ffdf4ffcf051ff0060000d62001f62012c63004260ff4f5ffa6161ff6e63ff8060008d62009e6202ac6300c05effcf60fce05fffee62ff007000146d01246e00337305416cf94f6fff6071fd736dff7f7000916b00a47000b07004c26dfccc6dffe172fff36dff0080ff0b81fc1d83ff2d80f84082044f7e006180016d83008182ff8c82fc9d83ffad7ff9c18405d28100e38200ed83000091ff108dff2090fc3191ff3b8f004b90015c92006f91007e93ff918effa090fbb190ffbb9100cc9202dd9300ef900001a0fc139efb1d9ffd31a2fe3c9e0052a0005ba1006d9f0082a1fe949ffb9ca0fbb1a3fbbd9f00d3a100dca202eea10000b0fa11b0ff20b2fd31abf43db3054eac005dae0070ae017fb0fc92b1ffa1b3fbb2acf4beb407cead00ddaf00f1b00000c2020dbf001ebf012bc60841bcf750c4ff61c4ff6dc1fd80c2008dbf009fbf02adc809c2bdf7d0c5fde2c5ffeec2ff00d1000bd10223d1002cd00041d2ff4cd0ff62d1fe70d1fe7ed1008cd202a5d203aed101c1d2fdccd0fde3d2fef2d2ff02e1000de0001ee1002ce20043e0ff51e1fc61e0ff6de0ff81e0008fe200a0e202ade200c3e0ffd0e0fae2e1ffefe2ff00f10012ec0021ee0030f2053fedf84ef1ff5cf3fe6fedff7ff10094ee01a2f000b1f406bfedfacdf1ffddf3fef1f0ff");
            }

            /// How far a decoded picture is from ffmpeg's: the largest difference of a sample, and the mean, in hundredths.
            fun distance(name: String, jpeg: List<UInt8>, expected: List<UInt8>): Result<String, ImageError> {
                Image image = decodeJpeg(jpeg)?;
                Int largest = 0;
                Int total = 0;
                for (i in 0..(image.width * image.height)) {
                    for (c in 0..3) {
                        Int a = image.pixels[i * 4 + c];
                        Int b = expected[i * 3 + c];
                        Int d = if (a > b) a - b else b - a;
                        total = total + d;
                        largest = if (d > largest) d else largest;
                    }
                }
                return Ok("${name} ${image.width}x${image.height} max ${largest} mean ${total * 100 / (image.width * image.height * 3)}");
            }

            fun show(name: String, jpeg: List<UInt8>, expected: List<UInt8>): String {
                return match (distance(name, jpeg, expected)) {
                    Ok(text) => text,
                    Err(error) => name + " " + describeError(error)
                };
            }

            fun failing(bytes: List<UInt8>): String {
                return match (decodeJpeg(bytes)) {
                    Ok(image) => "read?",
                    Err(error) => describeError(error)
                };
            }

            fun kernel(n: Int): Int {
                print(show("4:2:0", jpeg420(), rgb420()));
                print(show("4:4:4", jpeg444(), rgb444()));
                List<UInt8> progressive = jpeg444();
                for (i in 0..(progressive.length - 1)) {
                    if (progressive[i] == 255 && progressive[i + 1] == 192) {
                        UInt8 sof2 = 194;
                        progressive[i + 1] = sof2;
                    }
                }
                print(failing(progressive));
                print(failing(toUtf8("not a jpeg")));
                print(failing(jpeg420()[0:150]));
                match (decodeJpeg(jpeg420(), 100)) {
                    Ok(image) => print("read?"),
                    Err(error) => print(describeError(error))
                }
                return 0;
            }
            """));
    }

    // ------------------------------------------------------------------------------------------------- canon.i18n
    [ForeignFact(ForeignRequirement.Cargo)]
    public void PluralsNumbersListsDatesAndMessagesAgreeWithIcu()
    {
        Assert.Equal("""
            fr plural: 0=one 1=one 2=other 3=other 5=other 11=other 12=other 14=other 21=other 22=other 25=other 100=other 101=other 102=other 103=other 111=other 1000000=many 2000000=many 1000001=other
            fr decimals: 1.5=one 0.0=one 1.0=one 2.10=other 0.5=one 21.0=other 1000000.0=other
            fr ordinals: 1=one 2=other 3=other 4=other 11=other 12=other 13=other 21=other 22=other 23=other 101=other 111=other 112=other
            fr numbers: -1 234 567 | 0 | 1 234,568 | -0,5 | 2,001 | 1 000 000 | 7,00 | 26 % | 150 %
            fr lists: a | a et b | a, b, c et d | a ou b | a, b ou c
            fr date: jeudi 10 décembre 2026 | 10 décembre 2026 | 10 déc. 2026 | 10/12/2026
            fr date: jeudi 5 mars 2026 | 5 mars 2026 | 5 mars 2026 | 05/03/2026
            fr times: 06:05:09 | 06:05 | 18:07:03 | 00:30 | 12:00
            en plural: 0=other 1=one 2=other 3=other 5=other 11=other 12=other 14=other 21=other 22=other 25=other 100=other 101=other 102=other 103=other 111=other 1000000=other 2000000=other 1000001=other
            en decimals: 1.5=other 0.0=other 1.0=other 2.10=other 0.5=other 21.0=other 1000000.0=other
            en ordinals: 1=one 2=two 3=few 4=other 11=other 12=other 13=other 21=one 22=two 23=few 101=one 111=other 112=other
            en numbers: -1,234,567 | 0 | 1,234.568 | -0.5 | 2.001 | 1,000,000 | 7.00 | 26% | 150%
            en lists: a | a and b | a, b, c, and d | a or b | a, b, or c
            en date: Thursday, December 10, 2026 | December 10, 2026 | Dec 10, 2026 | 12/10/26
            en date: Thursday, March 5, 2026 | March 5, 2026 | Mar 5, 2026 | 3/5/26
            en times: 6:05:09 AM | 6:05 AM | 6:07:03 PM | 12:30 AM | 12:00 PM
            ru plural: 0=many 1=one 2=few 3=few 5=many 11=many 12=many 14=many 21=one 22=few 25=many 100=many 101=one 102=few 103=few 111=many 1000000=many 2000000=many 1000001=one
            ru decimals: 1.5=other 0.0=other 1.0=other 2.10=other 0.5=other 21.0=other 1000000.0=other
            ru ordinals: 1=other 2=other 3=other 4=other 11=other 12=other 13=other 21=other 22=other 23=other 101=other 111=other 112=other
            ru numbers: -1 234 567 | 0 | 1 234,568 | -0,5 | 2,001 | 1 000 000 | 7,00 | 26 % | 150 %
            ru lists: a | a и b | a, b, c и d | a или b | a, b или c
            ru date: четверг, 10 декабря 2026 г. | 10 декабря 2026 г. | 10 дек. 2026 г. | 10.12.2026
            ru date: четверг, 5 марта 2026 г. | 5 марта 2026 г. | 5 мар. 2026 г. | 05.03.2026
            ru times: 06:05:09 | 06:05 | 18:07:03 | 00:30 | 12:00
            ar plural: 0=zero 1=one 2=two 3=few 5=few 11=many 12=many 14=many 21=many 22=many 25=many 100=other 101=other 102=other 103=few 111=many 1000000=other 2000000=other 1000001=other
            ar decimals: 1.5=other 0.0=zero 1.0=one 2.10=other 0.5=other 21.0=many 1000000.0=other
            ar ordinals: 1=other 2=other 3=other 4=other 11=other 12=other 13=other 21=other 22=other 23=other 101=other 111=other 112=other
            ar numbers: ‎-1,234,567 | 0 | 1,234.568 | ‎-0.5 | 2.001 | 1,000,000 | 7.00 | 26‎%‎ | 150‎%‎
            ar lists: a | a وb | a وb وc وd | a أو b | a أو b أو c
            ar date: الخميس، 10 ديسمبر 2026 | 10 ديسمبر 2026 | 10‏/12‏/2026 | 10‏/12‏/2026
            ar date: الخميس، 5 مارس 2026 | 5 مارس 2026 | 05‏/03‏/2026 | 5‏/3‏/2026
            ar times: 6:05:09 ص | 6:05 ص | 6:07:03 م | 12:30 ص | 12:00 م
            en-GB plural: 0=other 1=one 2=other 3=other 5=other 11=other 12=other 14=other 21=other 22=other 25=other 100=other 101=other 102=other 103=other 111=other 1000000=other 2000000=other 1000001=other
            en-GB decimals: 1.5=other 0.0=other 1.0=other 2.10=other 0.5=other 21.0=other 1000000.0=other
            en-GB ordinals: 1=one 2=two 3=few 4=other 11=other 12=other 13=other 21=one 22=two 23=few 101=one 111=other 112=other
            en-GB numbers: -1,234,567 | 0 | 1,234.568 | -0.5 | 2.001 | 1,000,000 | 7.00 | 26% | 150%
            en-GB lists: a | a and b | a, b, c and d | a or b | a, b or c
            en-GB date: Thursday 10 December 2026 | 10 December 2026 | 10 Dec 2026 | 10/12/2026
            en-GB date: Thursday 5 March 2026 | 5 March 2026 | 5 Mar 2026 | 05/03/2026
            en-GB times: 06:05:09 | 06:05 | 18:07:03 | 00:30 | 12:00
            aucune grenouille | 1 grenouille | 1,5 grenouille | 1 500 grenouilles | 1 000 000 grenouilles
            1 лягушка | 3 лягушки | 11 лягушек | 21 лягушка | 2,5 лягушки
            لا ضفادع | ضفدعان | 7 ضفادع | 11 ضفدعًا | 100 ضفدع
            22nd place | 113th
            Pipa and nobody else | Pipa and 2 others | Pipa and one other
            Elle saute, Pipa. L'étang {calme} a # | Iel saute
            no value for 'missing' | bad message pattern: no 'other' branch | bad message pattern: a '}' missing at the end | 'many' is not a number | bad message pattern: the argument type 'date' (plural, selectordinal and select are known) | bad message pattern: an unmatched '}' at 2
            no locale data for 'de-DE' (fr, en, ru and ar are known)
            декабря декабрь 0,3 10 декабря 2026 г. 06:05
            1 Sept 2026 | 9:05 pm 11:30 am | 9:05 PM | 10 Dec 2026, 06:05
            ok 0
            """.ReplaceLineEndings("\n"), Run("""
            import canon.i18n.{Locale, I18nError, PluralCategory, DateStyle, describeError, categoryName};
            import canon.math.decimal.{Decimal};
            import canon.time.{Date, TimeOfDay};

            fun decimal(text: String): Decimal {
                return match (Decimal.parse(text)) {
                    Ok(value) => value,
                    Err(error) => Decimal.of(0)
                };
            }

            fun texts(joined: String): List<String> {
                List<String> out = [];
                String part = "";
                for (b in toUtf8(joined)) {
                    if (b == 44) {
                        out.add(part);
                        part = "";
                    } else {
                        List<UInt8> one = [];
                        one.add(b);
                        part = part + fromUtf8(one);
                    }
                }
                out.add(part);
                return out;
            }

            fun lines(locale: Locale): String {
                String l = locale.tag;
                List<Int> ints = [0, 1, 2, 3, 5, 11, 12, 14, 21, 22, 25, 100, 101, 102, 103, 111, 1000000, 2000000, 1000001];
                String out = l + " plural:";
                for (n in ints) {
                    out = out + " ${n}=" + categoryName(locale.plural(n));
                }
                out = out + "\n" + l + " decimals:";
                for (t in texts("1.5,0.0,1.0,2.10,0.5,21.0,1000000.0")) {
                    out = out + " " + t + "=" + categoryName(locale.pluralOf(decimal(t)));
                }
                out = out + "\n" + l + " ordinals:";
                List<Int> ordinals = [1, 2, 3, 4, 11, 12, 13, 21, 22, 23, 101, 111, 112];
                for (n in ordinals) {
                    out = out + " ${n}=" + categoryName(locale.ordinal(n));
                }
                out = out + "\n" + l + " numbers: " + locale.formatInt(-1234567) + " | " + locale.formatInt(0) + " | " + locale.formatDecimal(decimal("1234.5678")) + " | " + locale.formatDecimal(decimal("-0.5")) + " | " + locale.formatDecimal(decimal("2.0005")) + " | " + locale.formatDecimal(decimal("1000000")) + " | " + locale.formatDecimal(decimal("7"), 2, 3) + " | " + locale.formatPercent(decimal("0.256")) + " | " + locale.formatPercent(decimal("1.5"));
                out = out + "\n" + l + " lists: " + locale.formatList(texts("a")) + " | " + locale.formatList(texts("a,b")) + " | " + locale.formatList(texts("a,b,c,d")) + " | " + locale.formatList(texts("a,b"), true) + " | " + locale.formatList(texts("a,b,c"), true);
                for (date in [Date(2026, 12, 10), Date(2026, 3, 5)]) {
                    out = out + "\n" + l + " date: " + locale.formatDate(date, DateStyle.Full) + " | " + locale.formatDate(date, DateStyle.Long) + " | " + locale.formatDate(date, DateStyle.Medium) + " | " + locale.formatDate(date, DateStyle.Short);
                }
                out = out + "\n" + l + " times: " + locale.formatTime(TimeOfDay(6, 5, 9, 0), DateStyle.Medium) + " | " + locale.formatTime(TimeOfDay(6, 5, 9, 0), DateStyle.Short) + " | " + locale.formatTime(TimeOfDay(18, 7, 3, 0), DateStyle.Medium) + " | " + locale.formatTime(TimeOfDay(0, 30, 0, 0), DateStyle.Short) + " | " + locale.formatTime(TimeOfDay(12, 0, 0, 0), DateStyle.Short);
                return out;
            }

            fun message(locale: Locale, pattern: String, name: String, value: String): String {
                Map<String, String> values = {};
                values[name] = value;
                values["who"] = "Pipa";
                return match (locale.format(pattern, values)) {
                    Ok(text) => text,
                    Err(error) => describeError(error)
                };
            }

            fun messages(): Result<String, I18nError> {
                Locale fr = Locale.of("fr-FR")?;
                Locale ru = Locale.of("ru")?;
                Locale en = Locale.of("EN_us")?;
                Locale ar = Locale.of("ar-EG")?;
                String frogs = "{count, plural, =0 {aucune grenouille} one {# grenouille} other {# grenouilles}}";
                String ruFrogs = "{count, plural, one {# лягушка} few {# лягушки} many {# лягушек} other {# лягушки}}";
                String arFrogs = "{count, plural, zero {لا ضفادع} one {ضفدع واحد} two {ضفدعان} few {# ضفادع} many {# ضفدعًا} other {# ضفدع}}";
                String out = message(fr, frogs, "count", "0") + " | " + message(fr, frogs, "count", "1") + " | " + message(fr, frogs, "count", "1.5") + " | " + message(fr, frogs, "count", "1500") + " | " + message(fr, frogs, "count", "1000000");
                out = out + "\n" + message(ru, ruFrogs, "count", "1") + " | " + message(ru, ruFrogs, "count", "3") + " | " + message(ru, ruFrogs, "count", "11") + " | " + message(ru, ruFrogs, "count", "21") + " | " + message(ru, ruFrogs, "count", "2.5");
                out = out + "\n" + message(ar, arFrogs, "count", "0") + " | " + message(ar, arFrogs, "count", "2") + " | " + message(ar, arFrogs, "count", "7") + " | " + message(ar, arFrogs, "count", "11") + " | " + message(ar, arFrogs, "count", "100");
                out = out + "\n" + message(en, "{n, selectordinal, one {#st} two {#nd} few {#rd} other {#th}} place", "n", "22") + " | " + message(en, "{n, selectordinal, one {#st} two {#nd} few {#rd} other {#th}}", "n", "113");
                out = out + "\n" + message(en, "{who} and {n, plural, offset:1 =0 {nobody} =1 {nobody else} one {one other} other {# others}}", "n", "1") + " | " + message(en, "{who} and {n, plural, offset:1 =0 {nobody} =1 {nobody else} one {one other} other {# others}}", "n", "3") + " | " + message(en, "{who} and {n, plural, offset:1 =0 {nobody} =1 {nobody else} one {one other} other {# others}}", "n", "2");
                out = out + "\n" + message(fr, "{g, select, female {Elle} male {Il} other {Iel}} saute, {who}. L''étang '{'calme'}' a #", "g", "female") + " | " + message(fr, "{g, select, female {Elle} other {Iel}} saute", "g", "frog");
                out = out + "\n" + message(en, "{missing} here", "n", "1") + " | " + message(en, "{n, plural, one {x}}", "n", "1") + " | " + message(en, "{n, plural, other {x}", "n", "1") + " | " + message(en, "{n, plural, other {#}}", "n", "many") + " | " + message(en, "{n, date}", "n", "1") + " | " + message(en, "a } b", "n", "1");
                return Ok(out);
            }

            fun british(): Result<String, I18nError> {
                Locale gb = Locale.of("en_gb")?;
                Locale us = Locale.of("en-US")?;
                Date epoch = Date(1970, 1, 1);
                return Ok(gb.formatDate(Date(2026, 9, 1), DateStyle.Medium) + " | " + gb.render("h:mm a", epoch, TimeOfDay(21, 5, 0, 0)) + " " + gb.render("h:mm a", epoch, TimeOfDay(11, 30, 0, 0)) + " | " + us.formatTime(TimeOfDay(21, 5, 0, 0), DateStyle.Short) + " | " + gb.formatDateTime(Date(2026, 12, 10), TimeOfDay(6, 5, 9, 0), DateStyle.Medium, DateStyle.Short));
            }

            fun kernel(n: Int): Int {
                for (tag in texts("fr,en,ru,ar,en-GB")) {
                    match (Locale.of(tag)) {
                        Ok(locale) => print(lines(locale)),
                        Err(error) => print(describeError(error))
                    }
                }
                match (messages()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                match (Locale.of("de-DE")) {
                    Ok(locale) => print("found?"),
                    Err(error) => print(describeError(error))
                }
                match (Locale.of("ru")) {
                    Ok(ru) => print(ru.monthName(12), ru.monthTitle(12), ru.formatFloat(0.1 + 0.2), ru.formatDateTime(Date(2026, 12, 10), TimeOfDay(6, 5, 9, 0), DateStyle.Long, DateStyle.Short)),
                    Err(error) => print(describeError(error))
                }
                // en-GB: "Sept", lower-case day periods where a pattern asks for one, its own 24-hour clock beside
                // en-US's 12-hour one (a U+202F before the period).
                match (british()) {
                    Ok(text) => print(text),
                    Err(error) => print(describeError(error))
                }
                return 0;
            }
            """));
    }

    /// <summary>
    /// frogsys built once for every test over Canon (<see cref="CanonCollection"/>), and the packages staged as the
    /// modules a program imports.
    /// </summary>
    public sealed class Canon : IDisposable
    {
        /// <summary>What a machine needs to build frogsys and run Canon's programs natively, said by every failure to.</summary>
        public const string Requirements =
            "A test machine needs: cargo and rustc (rustup's stable toolchain; on Windows with a MinGW C compiler, also " +
            "`rustup target add x86_64-pc-windows-gnu`); a C compiler on the PATH (clang, gcc or cc; with clang on Windows, " +
            "the Visual C++ build tools, found by vswhere) for the native runs and for the C and assembly of ring, SQLite " +
            "and zstd; and frogsys's crates in cargo's cache, since it builds offline: run `cargo fetch` once, online, in " +
            "Packages/canon/sys/frogsys (ring, rustls, webpki-roots, libsqlite3-sys, zstd and what Cargo.lock lists under them).";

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

        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        private delegate int EnvSet(
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string name,
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string? value);

        /// <summary>
        /// Sets (null: removes) a variable of this process's environment as frogsys sees it, through frogsys itself
        /// (<c>fsys_env_set</c>): on Linux and macOS .NET keeps its own copy of the environment, which native code does
        /// not read, and on Windows .NET cannot set a variable to the empty string.
        /// </summary>
        public void SetEnvironment(string name, string? value)
        {
            nint library = System.Runtime.InteropServices.NativeLibrary.Load(_frogsys.Value.Cdylib);
            EnvSet set = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<EnvSet>(
                System.Runtime.InteropServices.NativeLibrary.GetExport(library, "fsys_env_set"));
            Assert.Equal(0, set(name, value));
        }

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
            // DEFLATE, PNG and JPEG are written in Froglet: compressing and decoding tens of kilobytes (canon.compress,
            // canon.image) costs hundreds of millions of VM instructions, far past the default budget of one call.
            return new ForeignLibraryHarness(options => options.Map("frogsys", cdylib), link)
            {
                VirtualMachineBudget = 1_000_000_000
            };
        }

        private (string, string, string[]) BuildFrogsys()
        {
            string crate = Path.Combine(RepositoryRoot(), "Packages", "canon", "sys", "frogsys");
            // FROGLET_CANON_TARGET_DIR keeps cargo's output between runs (scripts/run-canon-tests.ps1 runs Canon's tests
            // in batches, one test process each): frogsys is then built once, not once per batch.
            string target = Environment.GetEnvironmentVariable("FROGLET_CANON_TARGET_DIR") is { Length: > 0 } shared
                ? shared
                : Path.Combine(_directory, "target");
            string? triple = ForeignToolchains.RustTarget;
            List<string> cargo = ["rustc", "--offline", "--release", "--lib", "--target-dir", target];
            if (triple is not null)
                cargo.AddRange(["--target", triple]);
            cargo.AddRange(["--", "--print", "native-static-libs"]);
            if (ForeignToolchains.MissingReason(ForeignRequirement.Cargo) is { } missing)
                Assert.Fail($"frogsys cannot be built here. {missing} {Requirements}");
            (int exitCode, string output, string error) = BoundedProcess.Run(ForeignToolchains.Cargo!, cargo, crate,
                TimeSpan.FromMinutes(5));
            Assert.True(exitCode == 0, $"frogsys did not build (cargo {string.Join(' ', cargo)} in {crate}). " +
                (error.Contains("offline", StringComparison.Ordinal) || error.Contains("failed to download", StringComparison.Ordinal)
                    ? "Cargo is missing crates it may not download offline: run `cargo fetch` in that folder once, online. "
                    : "") + Requirements + $"{Environment.NewLine}{output}{Environment.NewLine}{error}");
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
