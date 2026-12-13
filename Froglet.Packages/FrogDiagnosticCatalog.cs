using Froglet.ProjectSystem;
using Froglet.Compilation.Il;

namespace Froglet.Packages;

/// <summary>When a diagnostic is reported.</summary>
public enum FrogDiagnosticStage
{
    /// <summary>While compiling: <c>frog check</c> reports it, nothing runs.</summary>
    Compile,

    /// <summary>While the program runs: it stops with this error.</summary>
    Runtime
}

/// <summary>
/// What <c>frog explain</c> says about one code. The shape follows the A17 diagnostics catalogue
/// (<c>FletDiagnosticExplanation</c>: reason, help, bad and good examples, on branch lf/A17-ai-diagnostics), so
/// frog can read that catalogue instead once it is merged.
/// </summary>
/// <param name="Code">The code, such as FLET1202.</param>
/// <param name="Reason">What the code means: the situations the compiler or the runtime reports with it.</param>
/// <param name="Help">How to fix it.</param>
/// <param name="Bad">A complete program that reports this code; null when the catalogue has no example yet.</param>
/// <param name="Good">The same program, fixed; null with <paramref name="Bad"/>.</param>
public sealed record FrogDiagnosticExplanation(string Code, string Reason, string Help, string? Bad, string? Good)
{
    /// <summary>The family of codes this one belongs to, such as "Names and types".</summary>
    public required string Family { get; init; }

    public FrogDiagnosticStage Stage { get; init; } = FrogDiagnosticStage.Compile;

    /// <summary>True when the catalogue has a hand-written explanation with a failing and a fixed example.</summary>
    public bool HasExamples => Bad is not null && Good is not null;
}

/// <summary>
/// The explanations behind <c>frog explain</c>. Common codes have a hand-written entry whose failing example
/// really reports the code and whose fixed example really compiles and runs (<c>FrogDiagnosticCatalogTests</c>
/// proves both). Every other code the compiler emits is explained by its family; IL-tier codes by the IL
/// support matrix. An example spanning several files separates them with <c>// file: name.flet</c> lines,
/// the last file being the one to run.
/// </summary>
public static class FrogDiagnosticCatalog
{
    public const string FileMarker = "// file: ";

    /// <summary>Every code frog knows about, sorted.</summary>
    public static IReadOnlyList<string> KnownCodes { get; } = FrogDiagnosticCodes.All
        .Concat(FletIlSupportMatrix.Entries.Select(entry => entry.Id))
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>The hand-written entries, in code order.</summary>
    public static IReadOnlyList<FrogDiagnosticExplanation> Documented { get; } = Entries().OrderBy(entry => entry.Code, StringComparer.Ordinal).ToArray();

    private static readonly Dictionary<string, FrogDiagnosticExplanation> ByCode =
        Documented.ToDictionary(entry => entry.Code, StringComparer.Ordinal);

    private static readonly HashSet<string> Known = new(KnownCodes, StringComparer.Ordinal);

    /// <summary>
    /// <c>flet1202</c>, <c>FLET1202</c> and <c>1202</c> all mean FLET1202; <c>il1401</c> means FLETIL1401. Null
    /// when <paramref name="text"/> cannot be a code.
    /// </summary>
    public static string? Normalize(string text)
    {
        string code = text.Trim().ToUpperInvariant();
        if (code.Length > 0 && code.All(char.IsAsciiDigit))
            code = "FLET" + code;
        else if (code.StartsWith("IL", StringComparison.Ordinal) || code.StartsWith('C'))
            code = "FLET" + code;
        return code.StartsWith("FLET", StringComparison.Ordinal) && code.Length >= 8 && code.All(char.IsAsciiLetterOrDigit)
            ? code
            : null;
    }

    public static bool IsKnown(string code) => Known.Contains(code) || ModCodes.Contains(code);

    /// <summary>The codes of mods (Froglet.Packages/Mods, Docs/MODS.md), which the Froglet sources do not emit.</summary>
    private static readonly HashSet<string> ModCodes = new(StringComparer.Ordinal)
    {
        "FLET6020", "FLET6021", "FLET6022", "FLET6023", "FLET6024", "FLET6025", "FLET6026", "FLET6027", "FLET6028",
        "FLET6029", "FLET6030", "FLET6031"
    };

    /// <summary>The explanation of <paramref name="code"/>, or null when Froglet never emits it.</summary>
    public static FrogDiagnosticExplanation? Find(string code)
    {
        if (ByCode.TryGetValue(code, out FrogDiagnosticExplanation? entry))
            return entry;
        if (FletIlSupportMatrix.Entries.FirstOrDefault(candidate => candidate.Id == code) is { } il)
        {
            return new FrogDiagnosticExplanation(code, il.Description,
                il.SupportLevel == FletIlSupportLevel.Rejected
                    ? "Correct what the message points at; the IL tier refuses this program as written."
                    : "Run the program on the VM (frog run --vm): it supports this construct, the IL tier does not yet.",
                null, null) { Family = Families.Il };
        }
        if (!Known.Contains(code) && !ModCodes.Contains(code))
            return null;
        (string family, string reason, string help, FrogDiagnosticStage stage) = FamilyOf(code);
        return new FrogDiagnosticExplanation(code, reason, help, null, null) { Family = family, Stage = stage };
    }

    /// <summary>The codes that look most like <paramref name="code"/>, for a typo.</summary>
    public static IReadOnlyList<string> Near(string code) => KnownCodes
        .Where(candidate => candidate.Length == code.Length &&
            candidate.Zip(code).Count(pair => pair.First != pair.Second) == 1)
        .Take(4)
        .ToArray();

    private static class Families
    {
        public const string Lexing = "Characters, numbers and strings";
        public const string Syntax = "Syntax";
        public const string Types = "Names and types";
        public const string Modules = "Modules, imports and exports";
        public const string Declarations = "Functions, classes and members";
        public const string Project = "The project manifest";
        public const string Features = "Language features";
        public const string Packages = "Packages and language extensions";
        public const string Externs = "Extern functions and strict mode";
        public const string Tooling = "Project analysis";
        public const string Calls = "Calls at run time";
        public const string Objects = "Objects at run time";
        public const string Casts = "Casts and type patterns";
        public const string Collections = "Collections at run time";
        public const string Analyzers = "Analyzers and @allow";
        public const string Library = "Standard library";
        public const string Native = "Native libraries";
        public const string Http = "The http module";
        public const string Errors = "Errors raised by the program";
        public const string Budgets = "Budgets and real-time rules";
        public const string Internal = "Internal consistency";
        public const string Il = "The IL tier (frog run --il)";
        public const string C = "The C backend (frog run --native)";
        public const string Workers = "Workers and move";
        public const string Markup = "Markup and state (.fletx)";
        public const string Platforms = "Platforms";
        public const string Capabilities = "Capabilities and application settings";
        public const string Mods = "Bytecode files and mods";
    }

    private static (string Family, string Reason, string Help, FrogDiagnosticStage Stage) FamilyOf(string code)
    {
        const FrogDiagnosticStage compile = FrogDiagnosticStage.Compile;
        const FrogDiagnosticStage runtime = FrogDiagnosticStage.Runtime;
        // frog build --lib (Docs/froglet/c-abi.md): the library's own codes, which are not the backend's "not yet".
        if (code is "FLETC1515" or "FLETC1516")
        {
            return (Families.C, "frog build --lib cannot make a C library of this module: an exported signature has a " +
                "type with no C mapping yet (FLETC1515), or the module exports nothing, or two names would be one C " +
                "symbol (FLETC1516).",
                "The message names the function and the parameter. Scalars, String, records, enums, classes, lists and " +
                "maps cross the C ABI; Docs/froglet/c-abi.md lists the rest.", compile);
        }
        if (code == "FLETC1518")
        {
            return (Families.C, "frog build --lib left an export out of the C library and built the rest: a member of an " +
                "exported class with a type that has no C mapping yet, an exported struct, or an exported variable.",
                "The warning names it and why. Change its signature, or call it through a function that crosses; the " +
                "header lists what was left out.", compile);
        }
        if (code == "FLETC1517")
        {
            return (Families.C, "A program calling a Froglet C library broke its contract: a NULL pointer, a handle of " +
                "another type or already released, text that is not UTF-8, or a second runtime while one is alive.",
                "<lib>_error_message() names the parameter at fault; Docs/froglet/c-abi.md states the rules.", runtime);
        }
        if (code is "FLETC1530")
        {
            return (Families.C, "The C backend does not run std.workers yet: its runtime keeps one cell pool and one set " +
                "of counters per thread, but no worker threads, channels or moves.",
                "Run the program on the VM (frog run --vm); a worker's function may run on typed IL.", compile);
        }
        if (IsWorkerCode(code, out FrogDiagnosticStage workerStage))
        {
            return (Families.Workers, "A value crossing between workers, or a 'move', breaks a rule of shared-nothing " +
                "parallelism: only immutable values are copied to a worker, a mutable List, Map or object crosses only " +
                "as 'move x' from a local the function holds the one reference to, and a worker reaches none of its " +
                "parent's mutable statics.",
                "The message says what crosses and why it cannot; FROGLET_SPEC.md §10.6 states the rules.", workerStage);
        }
        if (code.StartsWith("FLETC", StringComparison.Ordinal))
        {
            return (Families.C, "The C backend cannot compile this program yet: it covers numbers, booleans, records, " +
                "enums and lists, starting from one function without parameters.",
                "Run the program on the VM (frog run --vm), which supports every Froglet program.", compile);
        }
        // Markup and state in a .fletx file (Docs/froglet/fletx.md): FLET1910 to FLET1939.
        if (code.Length == 8 && code.StartsWith("FLET19", StringComparison.Ordinal) &&
            int.TryParse(code.AsSpan(4), out int markup) && markup is >= 1910 and <= 1939)
        {
            return (Families.Markup, "The markup or the state of a .fletx component is not what Froglet takes: a tag left " +
                "open, an element or an attribute HTML does not have, an element a component may not hold (script, style, " +
                "iframe), an event given a string, a javascript: address, a value markup cannot show, or a state hidden, " +
                "assigned inside an expression, or left without its first value.",
                "The message says which and how to write it; Docs/froglet/fletx.md has every rule with an example.", compile);
        }
        string group = code.Length >= 6 ? code[4..6] : "";
        return group switch
        {
            "10" => (Families.Lexing, "The text of the file could not be split into words and symbols: an unexpected " +
                "character, a malformed number, or a string, interpolation or comment left open.",
                "Look at the exact character the message points at.", compile),
            "11" => (Families.Syntax, "The words are valid but not in an order Froglet understands: something is missing " +
                "or extra, such as a parenthesis, a brace, an expression or a separator.",
                "Look just before the position reported: the mistake is often at the end of the previous line.", compile),
            "12" => (Families.Types, "A name or a type does not fit: it is unknown, declared twice, used where it is not " +
                "allowed, or holds a value of the wrong type.",
                "The message names both sides; change the value, the declaration or the call so they agree.", compile),
            "13" => (Families.Modules, "An import, include or export cannot be resolved: a missing file, a symbol that is " +
                "not exported, a conflict between names, or a cycle between modules.",
                "Check the module path (game.math is game/math.flet next to the entry file) and that the symbol is exported.",
                compile),
            "14" => (Families.Declarations, "A function, class, struct or interface is declared in a way Froglet refuses: " +
                "a missing body, a misplaced constructor, a private or unknown member.",
                "Follow the declaration rules the message states.", compile),
            "15" => (Families.Project, $"A line of {FletProjectManifest.DefaultFileName} is not understood, or the package metadata (name, " +
                "version, dependency, native, capabilities, upstream) is invalid.",
                "Fix the manifest line the message points at; frog help init shows a valid manifest.", compile),
            "16" => (Families.Features, "A 'feature' authorization or a 'use' activation in the source does not match " +
                "what the host installed.", "Authorize the feature in the manifest, or remove the 'use' line.", compile),
            "17" => (Families.Packages, "A package cannot be resolved or is not installed (frog.lock and .frog/packages do " +
                "not match the manifest), its code reaches more than the capabilities it declares and frog.lock grants it " +
                "(net, fs, process, env, ffi), or a language extension is invalid.",
                "Run frog install; import only packages listed as 'dependency' in the manifest. A package lists what its " +
                $"code reaches in its own {FletProjectManifest.DefaultFileName} ('capabilities net'), and frog install asks before granting more.",
                compile),
            "18" => (Families.Externs, "An extern (C) function declaration, or a strict-mode rule, is not respected.",
                "Follow the message: an extern needs a library name and no body, and strict mode needs explicit types.",
                compile),
            "19" => (Families.Tooling, "The project or its syntax could not be analysed by the tooling.",
                $"Check that {FletProjectManifest.DefaultFileName} can be read.", compile),
            "20" => (Families.Calls, "A call failed while the program ran: the value called is not a function, or the " +
                "number of arguments is wrong.", "Check what is called and with how many arguments.", runtime),
            "24" => (Families.Objects, "An object could not be created or used while the program ran.",
                "Check the class the message names: an interface or abstract class cannot be instantiated.", runtime),
            "25" => (Families.Collections, "A collection was read outside its bounds or with a missing key.",
                "Check the index against length, or read a Map with get(key, fallback).", runtime),
            "26" => (Families.Objects, "A value method (equals, hash) called itself.",
                "Make the method compare fields directly rather than calling itself.", runtime),
            "27" => (Families.Analyzers, "An analyzer or an @allow annotation is misused.",
                "Allow only diagnostics that come from analyzers, with the exact code.", compile),
            "30" => (Families.Library, "A standard library function received an argument it cannot take.",
                "The message says which argument and what it accepts.", runtime),
            "31" => (Families.Native, "A native library could not be loaded or called.",
                $"List the library with a 'native' line in {FletProjectManifest.DefaultFileName} and check it exists for this platform.", runtime),
            "32" => (Families.Http, "An http server could not listen, or a request or response was used after its " +
                "handler returned.", "Pick a free port (frog run --port 0), and answer each request inside its handler.",
                runtime),
            "33" => (Families.Library, "A page call (std.dom) or a JSON text (std.json) was refused: a member of null, a " +
                "node the page no longer has, a Json kept past the call that parsed it, text that is not JSON, a call the " +
                "page's checks refuse (an on… attribute, a script URL, a script element) or one past a bound.",
                "The message says which; Docs/froglet/dom.md lists the checks and the bounds, json.md the reader's.", runtime),
            "40" => (Families.Errors, "The program raised an error and nothing caught it: a throw, an Error value, or a " +
                "call made before the module finished initializing.",
                "Catch it with try { … } catch (error) { … }, or fix what made it throw.", runtime),
            "41" => (Families.Platforms, "Code that differs from one platform to another is written or checked wrongly " +
                "(FROGLET_SPEC.md §15.4): an unknown platform name, an implementation missing for a targeted platform, " +
                "two variants or arms for one platform, a signature that differs, or a declaration used where it is not " +
                "available.",
                "The message names the platforms: add the missing variant (@platform(linux)), file (name.linux.flet) " +
                $"or arm, or remove the platform from the 'platforms' line of {FletProjectManifest.DefaultFileName}.", compile),
            "42" => (Families.Capabilities, $"A 'capability', 'app' or platform settings line of {FletProjectManifest.DefaultFileName}, a " +
                "fragment of platforms/<platform>/, or a std.permissions call is wrong (FROGLET_SPEC.md §15.4.8-9): an " +
                "unknown name or key, a missing reason, a module used without its capability line.",
                "Fix the line the message points at: capability camera \"<why your app uses it>\", app id com.example.app, " +
                "ios status-bar light.", compile),
            "50" => (Families.Budgets, "A budget or a real-time rule was broken: too many instructions, or an operation " +
                "that is not allowed in a real-time callback.",
                "Raise or drop --max-instructions, or move the operation out of the real-time callback.", runtime),
            "60" => (Families.Mods, "A bytecode file (.fletbc) or a mod (.fletmod) was refused: malformed or of another " +
                "format version (FLET6001-6004), bytecode the load-time verifier rejects (FLET6010 tables, FLET6011 code, " +
                "FLET6012 a module mods may not call), a 'mods' setting of the game's manifest (FLET6020), or a mod's " +
                "archive, native file, digest, signature, manifest, game version or rights (FLET6021-6027); FLET6028 is " +
                "a game function called outside the game, FLET6029 a runner the game asks for that cannot take the " +
                "mod, FLET6030 a native mod past its time limit, FLET6031 a native mod's process the system would " +
                "not confine.",
                "The message names the entry, the instruction or the right. Docs/MODS.md describes what a game accepts and " +
                "how frog build --mod builds a mod it will accept.", compile),
            "90" => (Families.Internal, "The virtual machine met bytecode it does not expect. This is a defect in Froglet, " +
                "not in your program.", "Please report it with the program that triggers it.", runtime),
            _ => ("Other", "A Froglet diagnostic.", "The message describes the case.", compile)
        };
    }

    // std.workers (FROGLET_SPEC.md §10.6): FLET1980–FLET1992 at compile time, FLET2040–FLET2046 at run time.
    private static bool IsWorkerCode(string code, out FrogDiagnosticStage stage)
    {
        stage = FrogDiagnosticStage.Compile;
        if (code.Length != 8 || !code.StartsWith("FLET", StringComparison.Ordinal) ||
            !int.TryParse(code.AsSpan(4), out int number))
        {
            return false;
        }
        if (number is >= 2040 and <= 2046)
        {
            stage = FrogDiagnosticStage.Runtime;
            return true;
        }
        return number is >= 1980 and <= 1992;
    }

    private static FrogDiagnosticExplanation Compile(string code, string family, string reason, string help, string bad,
        string good) => new(code, reason, help, bad, good) { Family = family };

    private static FrogDiagnosticExplanation Runtime(string code, string family, string reason, string help, string bad,
        string good) => new(code, reason, help, bad, good) { Family = family, Stage = FrogDiagnosticStage.Runtime };

    private static IEnumerable<FrogDiagnosticExplanation> Entries()
    {
        yield return Compile("FLET1001", Families.Lexing,
            "The file contains a character Froglet does not use, such as a backtick or a typographic quote.",
            "Replace it: strings use straight double quotes.",
            "var name = `frog`;\n",
            "var name = \"frog\";\nprint(name);\n");
        yield return Compile("FLET1004", Families.Lexing,
            "A string was opened with \" but never closed on the same line.",
            "Add the closing quote.",
            "print(\"Hello);\n",
            "print(\"Hello\");\n");
        yield return Compile("FLET1005", Families.Lexing,
            "A /* comment was opened but never closed, so the rest of the file is part of it.",
            "Close the comment with */.",
            "/* the score starts at zero\nvar score = 0;\n",
            "/* the score starts at zero */\nvar score = 0;\nprint(score);\n");
        yield return Compile("FLET1101", Families.Syntax,
            "Two statements, members or fields follow each other without a separator, or a list that needs at least " +
            "one name is empty.",
            "Put each statement on its own line, or separate them with ';'.",
            "var a = 1 var b = 2;\n",
            "var a = 1;\nvar b = 2;\nprint(a + b);\n");
        yield return Compile("FLET1102", Families.Syntax,
            "An expression was expected — after '=', inside parentheses, in an interpolation — and something else came.",
            "Write the missing value.",
            "var total = ;\n",
            "var total = 0;\nprint(total);\n");
        yield return Compile("FLET1103", Families.Syntax,
            "A specific symbol was expected and another came: most often a closing parenthesis, bracket or brace " +
            "is missing.",
            "Count the opening and closing symbols around the position reported.",
            "print((1 + 2);\n",
            "print((1 + 2));\n");
        yield return Compile("FLET1104", Families.Syntax,
            "A loop or a statement needs a block in braces after it.",
            "Wrap the body in { and }.",
            "var i = 0;\nwhile (i < 3) i += 1;\n",
            "var i = 0;\nwhile (i < 3) {\n    i += 1;\n}\nprint(i);\n");
        yield return Compile("FLET1110", Families.Syntax,
            "An if used as a value must say what the value is when the condition is false; a child block also only " +
            "accepts expressions, initialized locals, if and for.",
            "Add an else branch.",
            "var score = 12;\nvar label = if (score > 10) \"high\";\n",
            "var score = 12;\nvar label = if (score > 10) \"high\" else \"low\";\nprint(label);\n");
        yield return Compile("FLET1201", Families.Types,
            "A variable, parameter or pattern binding is declared twice in the same scope.",
            "Give the second one another name, or assign the existing variable instead of declaring it again.",
            "var score = 1;\nvar score = 2;\n",
            "var score = 1;\nscore = 2;\nprint(score);\n");
        yield return Compile("FLET1202", Families.Types,
            "A name is used but nothing visible declares it: a typo, a variable declared in another block, or a symbol " +
            "from another module that was not imported.",
            "Correct the spelling, declare the name before using it, or import it.",
            "var score = 3;\nprint(scor);\n",
            "var score = 3;\nprint(score);\n");
        yield return Compile("FLET1204", Families.Types,
            "A function is called but none with that name is visible.",
            "Correct the spelling, define the function, or import it from its module.",
            "prnt(\"hello\");\n",
            "print(\"hello\");\n");
        yield return Compile("FLET1205", Families.Types,
            "A function, constructor or Error is called with a different number of arguments than it declares.",
            "Pass exactly the parameters the declaration lists, or give the missing ones default values.",
            "fun add(a: Int, b: Int): Int {\n    return a + b;\n}\nprint(add(1));\n",
            "fun add(a: Int, b: Int): Int {\n    return a + b;\n}\nprint(add(1, 2));\n");
        yield return Compile("FLET1206", Families.Types,
            "A const can never be assigned again after its declaration.",
            "Declare it with var if it has to change.",
            "const Int lives = 3;\nlives = 2;\n",
            "var lives = 3;\nlives = 2;\nprint(lives);\n");
        yield return Compile("FLET1210", Families.Types,
            "return only means something inside a function; the top level of a file is not one.",
            "Move the code into a function, or drop the return.",
            "return 1;\n",
            "fun one(): Int {\n    return 1;\n}\nprint(one());\n");
        yield return Compile("FLET1214", Families.Types,
            "A type name is not known: a typo, or a class, record or enum that is neither declared nor imported.",
            "Correct the name (types start with a capital letter: Int, String, List) or import the type.",
            "Strin name = \"frog\";\n",
            "String name = \"frog\";\nprint(name);\n");
        yield return Compile("FLET1215", Families.Types,
            "A value of one type is stored in a variable, field or '??' fallback declared with another type.",
            "Store a value of the declared type, convert it, or change the declaration.",
            "Int count = \"three\";\n",
            "Int count = 3;\nprint(count);\n");
        yield return Compile("FLET1216", Families.Types,
            "An argument, or a parameter's default value, does not have the type the parameter declares.",
            "Pass a value of the parameter's type.",
            "fun add(a: Int, b: Int): Int {\n    return a + b;\n}\nprint(add(1, \"two\"));\n",
            "fun add(a: Int, b: Int): Int {\n    return a + b;\n}\nprint(add(1, 2));\n");
        yield return Compile("FLET1217", Families.Types,
            "A function returns a value whose type differs from the return type it declares.",
            "Return a value of the declared type, or change the declared return type.",
            "fun half(n: Int): Int {\n    return \"half\";\n}\nprint(half(8));\n",
            "fun half(n: Int): Int {\n    return n / 2;\n}\nprint(half(8));\n");
        yield return Compile("FLET1219", Families.Types,
            "for (x in …) walks a List, Map, Set, Deque or a range; this value is none of them.",
            "Iterate over a collection, or over a range such as 0..count.",
            "for (x in 42) {\n    print(x);\n}\n",
            "for (x in 0..3) {\n    print(x);\n}\n");
        yield return Compile("FLET1473", Families.Types,
            "A for-in names one variable, or two over a Map, SortedMap or PersistentMap: for (key, value in map). A " +
            "List, Set, Deque, range or 'for await' source yields one item per step, so its loop names one; no source " +
            "takes three names or more; the key and the value need two different names.",
            "Name one variable, for (item in items), or iterate over a map. For a position and an item, count it " +
            "yourself or walk a range of indices.",
            "List<String> names = [\"frog\", \"toad\"];\nfor (i, name in names) {\n    print(i, name);\n}\n",
            "Map<String, Int> ages = {frog: 2, toad: 4};\nfor (name, age in ages) {\n    print(name, age);\n}\n");
        yield return Compile("FLET1474", Families.Types,
            "In a for source, a postfix '?' on a nullable value, for (item in items?), skips the loop when the value " +
            "is null. The value in front of it is never null (its type has no '?', or it is the literal null, or an " +
            "if test or an earlier ? already ruled null out), so there is nothing to skip.",
            "Remove the '?': for (item in items). Declare the variable as T? where it may really be null.",
            "List<Int> items = [1, 2];\nfor (item in items?) {\n    print(item);\n}\n",
            "List<Int>? items = [1, 2];\nfor (item in items?) {\n    print(item);\n}\n");
        yield return Compile("FLET1222", Families.Types,
            "break leaves a loop, so it must be inside one.",
            "Move it into the loop, or use return to leave a function.",
            "break;\n",
            "for (i in 0..10) {\n    if (i == 3) {\n        break;\n    }\n}\nprint(\"done\");\n");
        yield return Compile("FLET1245", Families.Types,
            "A member is read on a value that may be null (its type ends with ?), which would fail at run time.",
            "Read it with ?. and give a fallback with ??, or check the value against null first.",
            "String? name = null;\nprint(name.length);\n",
            "String? name = null;\nprint(name?.length ?? 0);\n");
        yield return Compile("FLET1296", Families.Types,
            "Once a parameter has a default value, every parameter after it needs one too.",
            "Move the required parameters first.",
            "fun move(steps: Int = 1, speed: Int) {\n    print(steps * speed);\n}\n",
            "fun move(speed: Int, steps: Int = 1) {\n    print(steps * speed);\n}\nmove(2);\n");
        yield return Compile("FLET1302", Families.Modules,
            "The file an import or include names cannot be read. A module path maps to a file relative to the entry " +
            "file: import tools.{shown} reads tools.flet next to it.",
            "Check the spelling of the module and that its file exists.",
            "// file: tools.flet\nexport fun shown(): Int {\n    return 1;\n}\n// file: main.flet\nimport tool.{shown};\nprint(shown());\n",
            "// file: tools.flet\nexport fun shown(): Int {\n    return 1;\n}\n// file: main.flet\nimport tools.{shown};\nprint(shown());\n");
        yield return Compile("FLET1306", Families.Modules,
            "A module is imported correctly, but the symbol asked for is not exported by it: declarations are private " +
            "to their file unless marked export.",
            "Add export in front of the declaration, or import a symbol the module does export.",
            "// file: tools.flet\nfun helper(): Int {\n    return 2;\n}\n// file: main.flet\nimport tools.{helper};\nprint(helper());\n",
            "// file: tools.flet\nexport fun helper(): Int {\n    return 2;\n}\n// file: main.flet\nimport tools.{helper};\nprint(helper());\n");
        yield return Described("FLET1311", Families.Modules,
            "An import or include names a declaration another package marks internal: internal fun, class, interface " +
            "and the like are exported to the modules of their own package only, not to the packages that use it.",
            "Use what the package exports (export), or move the code into that package if it is yours.");
        yield return Described("FLET1312", Families.Modules,
            "An import or include names a module of a package whose manifest lists its API modules (api { modules = " +
            "[...] }): its other modules are its implementation, and the packages that use it cannot import them.",
            "Import one of the modules the message lists, or, in the package, add the module to its api block.");
        yield return Compile("FLET1307", Families.Modules,
            "Only the entry file runs code at its top level; an imported module may only declare things (functions, " +
            "classes, records, enums, and variables of its own, which are set before the entry runs).",
            "Move the statements into the entry file, or into a function the entry file calls.",
            "// file: tools.flet\nprint(\"loading tools\");\nexport fun shown(): Int {\n    return 1;\n}\n// file: main.flet\nimport tools.{shown};\nprint(shown());\n",
            "// file: tools.flet\nexport fun shown(): Int {\n    return 1;\n}\n// file: main.flet\nimport tools.{shown};\nprint(\"loading tools\");\nprint(shown());\n");
        yield return Compile("FLET1417", Families.Declarations,
            "A function or method is declared without a body; only extern, abstract and interface members have none.",
            "Give it a body in braces.",
            "fun double(n: Int): Int\nprint(1);\n",
            "fun double(n: Int): Int {\n    return n * 2;\n}\nprint(double(1));\n");
        yield return Compile("FLET1441", Families.Declarations,
            "A call names an overloaded function, method or constructor, but no overload accepts its arguments: " +
            "their count, their names or their types fit none. The message lists every overload.",
            "Pass arguments one of the listed overloads accepts, or add an overload for these.",
            "fun show(value: Int): String {\n    return \"int\";\n}\nfun show(value: String): String {\n" +
            "    return \"string\";\n}\nprint(show(true));\n",
            "fun show(value: Int): String {\n    return \"int\";\n}\nfun show(value: String): String {\n" +
            "    return \"string\";\n}\nprint(show(1));\n");
        yield return Compile("FLET1442", Families.Declarations,
            "Two declarations of one name could both accept the same call, so they cannot be overloads. Overloads " +
            "must differ in a parameter whose types cannot hold the same value: Any overlaps every type, all " +
            "numeric types overlap each other (Int, Float and every exact width), a class overlaps its subclasses " +
            "and interfaces, and a default parameter lets one declaration accept the other's argument count.",
            "Give one of them another name, or make a parameter's type disjoint from the other's (String and Int, " +
            "two unrelated classes, two records).",
            "fun area(size: Int): Int {\n    return size * size;\n}\nfun area(size: Float): Int {\n    return 0;\n}\n" +
            "print(area(2));\n",
            "fun area(size: Int): Int {\n    return size * size;\n}\nfun areaOf(size: Float): Int {\n    return 0;\n}\n" +
            "print(area(2));\n");
        yield return Compile("FLET1443", Families.Declarations,
            "An overloaded name is used as a value without a call, and nothing says which overload it means.",
            "Give the reference a function type that names one overload's parameter types: a typed variable, or a " +
            "parameter of function type.",
            "fun show(value: Int): String {\n    return \"int\";\n}\nfun show(value: String): String {\n" +
            "    return \"string\";\n}\nvar f = show\nprint(f(1));\n",
            "fun show(value: Int): String {\n    return \"int\";\n}\nfun show(value: String): String {\n" +
            "    return \"string\";\n}\nvar f: fun(Int): String = show\nprint(f(1));\n");
        yield return Compile("FLET1444", Families.Declarations,
            "toString, equals, hashCode and dispose are value hooks the runtime calls by name, so a class cannot " +
            "declare a second one with other parameters.",
            "Keep the hook's own signature and give the other method another name.",
            "class Price {\n    var cents: Int = 0\n    fun toString(): String { return \"price\"; }\n" +
            "    fun toString(currency: String): String { return currency; }\n}\nprint(Price());\n",
            "class Price {\n    var cents: Int = 0\n    fun toString(): String { return \"price\"; }\n" +
            "    fun format(currency: String): String { return currency; }\n}\nprint(Price());\n");
        yield return Compile("FLET1445", Families.Declarations,
            "A generic function cannot be overloaded yet: inferring its type arguments and choosing an overload " +
            "would have to be solved together.",
            "Give the generic function or the other declaration another name.",
            "fun first<T>(items: List<T>): T {\n    return items[0];\n}\nfun first(text: String): String {\n" +
            "    return text;\n}\nprint(first([1, 2]));\n",
            "fun first<T>(items: List<T>): T {\n    return items[0];\n}\nfun firstLetter(text: String): String {\n" +
            "    return text;\n}\nprint(first([1, 2]));\n");
        yield return Compile("FLET1446", Families.Declarations,
            "super(...) or super.name(...) runs a base-class constructor, so it is only allowed as the first " +
            "statement of a constructor, in a class that extends another class, and naming a constructor that base " +
            "class has.",
            "Move the call to the first line of the init, or call an ordinary method instead.",
            "class Base {\n    var a: Int = 0\n    init(a: Int) { this.a = a; }\n}\nclass Derived extends Base {\n" +
            "    var b: Int = 0\n    init(a: Int) {\n        this.b = 1\n        super(a)\n    }\n}\n" +
            "print(Derived(2).a);\n",
            "class Base {\n    var a: Int = 0\n    init(a: Int) { this.a = a; }\n}\nclass Derived extends Base {\n" +
            "    var b: Int = 0\n    init(a: Int) {\n        super(a)\n        this.b = 1\n    }\n}\n" +
            "print(Derived(2).a);\n");
        yield return Compile("FLET1113", Families.Casts,
            "A type in parentheses before a value, '(Enemy) thing' or '(Int) x', is a C-style cast, which Froglet " +
            "does not have: a checked cast is written after the value, and a number is converted by a function.",
            "Write 'thing as Enemy' (checked), 'thing as? Enemy' (null when it is not one), test first with " +
            "'if (thing is Enemy enemy)', or convert a number with Int(x) or Float(x).",
            "class Enemy { var hp: Int = 1; }\nAny thing = Enemy();\nvar e = (Enemy) thing;\n",
            "class Enemy { var hp: Int = 1; }\nAny thing = Enemy();\nvar e = thing as Enemy;\nprint(e.hp);\n");
        yield return Compile("FLET1470", Families.Casts,
            "A cast ('as' or 'as?') or a type pattern in a match can never succeed: no value of the static type can " +
            "be of the target type. Two classes unrelated by inheritance, a String cast to a number or a record, " +
            "null cast to a type without '?', and a newtype read through a cast are all refused.",
            "Cast from a type the value may really have (Any, a base class, an interface), cast to 'T?' or use " +
            "'as?' for a value that may be null, and read a newtype with '.value'.",
            "class Player { }\nclass Enemy { }\nPlayer p = Player();\nvar e = p as Enemy;\n",
            "class Player { }\nclass Enemy extends Player { var damage: Int = 7; }\nPlayer p = Enemy();\n" +
            "var e = p as Enemy;\nprint(e.damage);\n");
        yield return Compile("FLET1471", Families.Casts,
            "A warning: the cast cannot fail, because the value's static type already is the target. That is an " +
            "upcast to a base class or an interface, or a cast to the type the value has. The program still runs.",
            "Remove the cast, or declare the variable with the type you want: Base b = enemy;",
            "class Base { }\nclass Enemy extends Base { }\nEnemy e = Enemy();\nvar b = e as Base;\n",
            "class Base { }\nclass Enemy extends Base { }\nEnemy e = Enemy();\nBase b = e;\nprint(b is Enemy);\n");
        yield return Compile("FLET1472", Families.Casts,
            "'as' was used between two different numeric types. A cast never converts a number: 3.7 as Int would " +
            "have to choose between truncating and rounding, and 3 as Float between keeping an Int and making a Float.",
            "Convert with Int(x), which truncates toward zero, or with Float(x). From a value of type Any or Number, " +
            "'as Int' is a real test and is allowed.",
            "Float price = 3.7;\nvar whole = price as Int;\n",
            "Float price = 3.7;\nvar whole = Int(price);\nprint(whole);\n");
        yield return Runtime("FLET2012", Families.Casts,
            "A checked cast 'value as T' met a value that is not a T at run time. The message names the value's " +
            "type and T. It never gives a wrong value instead: a cast either succeeds or stops here.",
            "Test first with 'if (value is T t)' or a match arm 'T t =>', or use 'value as? T', which gives null " +
            "when the value is not a T.",
            "class Enemy { var damage: Int = 7; }\nclass Player { }\nAny thing = Player();\nvar enemy = thing as Enemy;\n",
            "class Enemy { var damage: Int = 7; }\nclass Player { }\nAny thing = Player();\n" +
            "var damage = (thing as? Enemy)?.damage ?? 0;\nprint(damage);\n");
        yield return Runtime("FLET2501", Families.Collections,
            "A List, Deque or slice was read with an index outside 0 .. length - 1.",
            "Check the index against length before reading.",
            "List<Int> scores = [10, 20];\nprint(scores[5]);\n",
            "List<Int> scores = [10, 20];\nif (5 < scores.length) {\n    print(scores[5]);\n} else {\n    print(\"no score 5\");\n}\n");
        yield return Runtime("FLET2502", Families.Collections,
            "A Map was read with [key] for a key it does not contain.",
            "Read it with get(key, fallback), or check contains first.",
            "Map ages = { ada: 36 };\nprint(ages[\"bob\"]);\n",
            "Map ages = { ada: 36 };\nprint(ages.get(\"bob\", 0));\n");
        yield return Runtime("FLET4000", Families.Errors,
            "The program threw a value and nothing caught it, so it stopped. A failing test reports this code too: a " +
            "test fails by throwing.",
            "Catch the error where it can be handled, or fix what made it throw.",
            "throw \"out of lives\";\n",
            "try {\n    throw \"out of lives\";\n} catch (error) {\n    print(\"caught:\", error.message);\n}\n");
        yield return Runtime("FLET5001", Families.Budgets,
            "The program ran more instructions than its budget allows. frog run has no budget unless " +
            "--max-instructions sets one; frog test gives each test a large one, and game hosts set their own.",
            "Make the loop end, or raise the budget.",
            "while (true) {\n}\n",
            "var i = 0;\nwhile (i < 10) {\n    i += 1;\n}\nprint(i);\n");
        // Only code compiled to IL reports it (a game in the Studio, a module run in IL): the virtual machine keeps its
        // calls on the heap and stops a runaway recursion with FLET5001. No example, then: the examples run on the VM.
        yield return Described("FLET5002", Families.Budgets,
            "The program nested its calls until the thread's stack was nearly spent: a function that calls itself " +
            "without end, or calls nested too deep. Code compiled to IL stops there, before the stack overflows and " +
            "ends the program running it (the Studio, a game).",
            "Give the recursion a case that ends it, or turn it into a loop.");
        foreach (FrogDiagnosticExplanation entry in PackageEntries())
            yield return entry;
        foreach (FrogDiagnosticExplanation entry in WorkerFunctionEntries())
            yield return entry;
        foreach (FrogDiagnosticExplanation entry in WorkerEntries())
            yield return entry;
    }

    private const string WorkerTotal =
        "fun total(values: List<Float>): Float {\n    var sum = 0.0;\n    for (v in values) { sum = sum + v; }\n" +
        "    return sum;\n}\n";

    private static IEnumerable<FrogDiagnosticExplanation> WorkerEntries()
    {
        yield return Compile("FLET1980", Families.Workers,
            "A mutable value — a List, a Map, a class instance — was given to a worker by copy. Workers share no mutable " +
            "memory, so only immutable values (numbers, strings, records, enums, persistent collections) are copied.",
            "Give the value up with 'move' (the worker then owns it, without a copy), or send an immutable value.",
            WorkerTotal + "fun main() {\n    List<Float> values = [1.0, 2.0];\n" +
            "    print(await Worker.spawn(total, values).join());\n}\nmain().detach();\n",
            WorkerTotal + "fun main() {\n    List<Float> values = [1.0, 2.0];\n" +
            "    print(await Worker.spawn(total, move values).join());\n}\nmain().detach();\n");
        yield return Compile("FLET1983", Families.Workers,
            "Code a worker runs reads or writes a mutable static of the program. A worker has statics of its own and " +
            "sees none of its parent's mutable ones: it would read a copy, or write one nobody else sees.",
            "Pass the value as an argument, and send results back as the worker's result or on a WorkerChannel; a const " +
            "holding an immutable value may be read.",
            "var calls = 0;\nfun work(n: Int): Int {\n    calls = calls + 1;\n    return n * 2;\n}\n" +
            "fun main() { print(await Worker.spawn(work, 21).join()); }\nmain().detach();\n",
            "const FACTOR = 2;\nfun work(n: Int): Int { return n * FACTOR; }\n" +
            "fun main() { print(await Worker.spawn(work, 21).join()); }\nmain().detach();\n");
        yield return Compile("FLET1987", Families.Workers,
            "A value given up with 'move' may still be referenced elsewhere: it was stored, passed, captured or " +
            "assigned to another variable since it was created, or it was not created in this function. A move hands " +
            "over the only reference, without a copy; with a second one, two workers would share it.",
            "Move a value this function created and has not shared, or move a copy: 'var copy = values[:];', then " +
            "'move copy'.",
            WorkerTotal + "fun main() {\n    List<Float> values = [1.0, 2.0];\n    var kept = values;\n" +
            "    print(await Worker.spawn(total, move values).join(), kept.length);\n}\nmain().detach();\n",
            WorkerTotal + "fun main() {\n    List<Float> values = [1.0, 2.0];\n    var kept = values;\n" +
            "    var copy = values[:];\n    print(await Worker.spawn(total, move copy).join(), kept.length);\n}\n" +
            "main().detach();\n");
        yield return Compile("FLET1988", Families.Workers,
            "A variable is used after its value was moved to another worker: after 'move' it holds nothing until it is " +
            "assigned again.",
            "Read what you need before the move, or assign the variable a new value.",
            WorkerTotal + "fun main() {\n    List<Float> values = [1.0, 2.0];\n" +
            "    var worker = Worker.spawn(total, move values);\n    print(values.length, await worker.join());\n}\n" +
            "main().detach();\n",
            WorkerTotal + "fun main() {\n    List<Float> values = [1.0, 2.0];\n    var count = values.length;\n" +
            "    var worker = Worker.spawn(total, move values);\n    print(count, await worker.join());\n}\n" +
            "main().detach();\n");
    }

    // A library function that hands its function parameter to a worker: what `worker fun` is for.
    private const string WorkerApply =
        "fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }\n" +
        "fun onWorker(f: worker fun(Int): Int, x: Int): Int {\n" +
        "    return Worker.spawn(apply, f, x).joinBlocking();\n}\n";

    private static IEnumerable<FrogDiagnosticExplanation> WorkerFunctionEntries()
    {
        yield return Compile("FLET1981", Families.Workers,
            "A function given to Worker.spawn, or to a 'worker fun' parameter, is a function value from a variable or " +
            "a method. A worker runs it on its own runtime, so the compiler checks, where the function is written, " +
            "what it captures and which statics it reaches; a function value could carry anything.",
            "Pass a function declared at module scope or write a lambda in the call; a library forwards its own " +
            "'worker fun' parameter as it is.",
            WorkerApply + "fun main() {\n    var double = fun(n: Int): Int { return n * 2; };\n" +
            "    print(onWorker(double, 21));\n}\nmain();\n",
            WorkerApply + "fun main() {\n    print(onWorker(fun(n: Int): Int { return n * 2; }, 21));\n}\nmain();\n");
        yield return Compile("FLET1992", Families.Workers,
            "'worker' marks the type of a parameter that takes a function another worker may run: 'f: worker " +
            "fun(T): R' or 'tasks: List<worker fun(): R>'. A variable, a field, a result or another type argument " +
            "cannot hold one: the compiler would lose track of where the function was written.",
            "Declare the parameter with it, and pass the function down as an argument; inside, the parameter may be " +
            "Worker.spawn's entry or argument, or a value sent on a WorkerChannel.",
            "record Job { run: worker fun(Int): Int }\nprint(Job(run: fun(n: Int): Int { return n; }).run(1));\n",
            WorkerApply + "print(onWorker(fun(n: Int): Int { return n; }, 1));\n");
        yield return Runtime("FLET2046", Families.Workers,
            "A worker function could not cross to another worker: something it captured turned out, at run time, to " +
            "be mutable — a const typed Any that holds a List, for one. Its captures cross as they are, so they must " +
            "be immutable values.",
            "Capture an immutable value (a PersistentList, a record), or pass the value as an argument.",
            WorkerApply + "fun main() {\n    const table: Any = [10, 20, 30];\n" +
            "    print(onWorker(fun(i: Int): Int { List<Int> values = table; return values[i]; }, 1));\n}\nmain();\n",
            WorkerApply + "fun main() {\n    const table = PersistentList<Int>([10, 20, 30]);\n" +
            "    print(onWorker(fun(i: Int): Int { return table[i]; }, 1));\n}\nmain();\n");
    }

    /// <summary>An entry without examples, for a code no short program can show (a 256 KB file, for one).</summary>
    private static FrogDiagnosticExplanation Described(string code, string family, string reason, string help) =>
        new(code, reason, help, null, null) { Family = family };

    /// <summary>The rules every language-extension package (froglet-package.json) obeys: FLET1740–FLET1746.</summary>
    private static IEnumerable<FrogDiagnosticExplanation> PackageEntries()
    {
        const string limits = "Docs/froglet/security.md lists every limit.";
        yield return Described("FLET1740", Families.Packages,
            "A language-extension package (froglet-package.json) is larger than 256 KB. Packages are data written by " +
            "someone else, so Froglet refuses to read one that large rather than spend the time and memory.",
            "Split the package into smaller packages, or remove what it does not need (long documentation, unused " +
            "syntaxes). " + limits);
        yield return Compile("FLET1741", Families.Packages,
            "A package nests too deeply: JSON objects and arrays deeper than 32 levels, optional/repeat/choice pattern " +
            "elements deeper than 4, or expression templates deeper than 8.",
            "Flatten the pattern or the template. " + limits,
            TwiceExample(pattern: Nested("optional", 5) + ", " + ValueCapture),
            TwiceExample());
        yield return Compile("FLET1742", Families.Packages,
            "A package has too many of something, or something too long: more than 32 features, 128 syntaxes or 128 " +
            "annotations, 64 pattern elements in one syntax, 16 declarations in one lowering, a repeat of more than " +
            "256, or a string over its length.",
            "Stay within the limit the message names. " + limits,
            TwiceExample(pattern: ValueCapture + ", " + Repeat(1000)),
            TwiceExample(pattern: ValueCapture + ", " + Repeat(3)));
        yield return Compile("FLET1743", Families.Packages,
            "An id or a name in a package uses characters outside its strict alphabet. Package, dependency and syntax " +
            "ids use [a-z0-9._-]; feature names are dotted lower-case names (vendor.feature); keywords, captures, " +
            "annotations and parameters are ASCII identifiers. ASCII only, so no two names can look alike.",
            $"Rename it in the package and in the 'feature' line of {FletProjectManifest.DefaultFileName}.",
            TwiceExample(feature: "Acme.Twice"),
            TwiceExample());
        yield return Compile("FLET1744", Families.Packages,
            "A package starts a syntax with a core Froglet keyword (if, else, for, while, return, fun, class, record, " +
            "enum, import, include, using, var, on, …) or declares an annotation named like one or like @allow. A " +
            "package may add words to the language, never redefine or shadow its own.",
            "Pick another keyword for the syntax.",
            TwiceExample(keyword: "while", use: "print(while 21);\n"),
            TwiceExample());
        yield return Compile("FLET1745", Families.Packages,
            "Two packages claim the same syntax keyword or the same annotation name, and a file turns both on (with " +
            "'use', 'with syntax', the project's syntax list or a required library). Which one a line means would be " +
            "a guess, so it is an error; the message names both. Installing both is fine while each file has one on.",
            "Turn one of them off in this file, deny one in project.pad (syntax.deny = [other.twice]), or ask one " +
            "author to rename the keyword.",
            Files(
                ("first-package.json", TwicePackage("acme.twice", "acme.twice", "twice", ValueCapture, TimesTwo)),
                ("second-package.json", TwicePackage("other.twice", "other.twice", "twice", ValueCapture, TimesTwo)),
                (FletProjectManifest.DefaultFileName,
                    "project {\n    include std\n    extensions = [\"first-package.json\", \"second-package.json\"]\n" +
                    "    features { acme.twice = [], other.twice = [] }\n}\n"),
                ("main.flet", "use acme.twice;\nuse other.twice;\nprint(twice 21);\n")),
            TwiceExample());
        yield return Compile("FLET1746", Families.Packages,
            "Lowering the extensions of a module spent its expansion budget, or generated a name or a string that is " +
            "too long. Each nested use of a syntax that copies what it captures several times multiplies the work; " +
            "the budget stops it long before the compiler, the editor or the playground freezes.",
            "Make the lowering use each capture once, or nest the construct less.",
            TwiceExample(keyword: "four", expression: FourCopies,
                use: "print(four four four four four four four four four 1);\n"),
            TwiceExample(keyword: "four", expression: FourCopies, use: "print(four 1);\n"));
        foreach (FrogDiagnosticExplanation entry in SyntaxPolicyEntries())
            yield return entry;
    }

    /// <summary>The library syntax policy of project.pad (syntax, syntax.deny, with syntax): FLET1756-FLET1762.</summary>
    private static IEnumerable<FrogDiagnosticExplanation> SyntaxPolicyEntries()
    {
        const string shared = "shared Int score = 41;\nprint(score + 1);\n";
        yield return Compile("FLET1756", Families.Packages,
            "A 'syntax' or 'syntax.deny' list of project.pad holds something that is not a syntax name, or a name " +
            "twice. Each name is written bare: a library, a package, a feature or a keyword (pool, acme.units).",
            "Write the name without quotes, once: syntax = [acme.shared].",
            SharedExample("syntax = [\"acme.shared\"]", shared),
            SharedExample("syntax = [acme.shared]", shared));
        yield return Compile("FLET1757", Families.Packages,
            "A name in the project's 'syntax' list matches no installed syntax: no library, package, feature, keyword " +
            "or annotation of that name. A misspelt name would otherwise leave the syntax off without a word.",
            "Fix the name (the message lists the installed packages that bring syntax), or install the library.",
            SharedExample("syntax = [acme.shraed]", shared),
            SharedExample("syntax = [acme.shared]", shared));
        yield return Compile("FLET1758", Families.Packages,
            "A warning: a name in 'syntax.deny' matches no installed syntax yet. A project may refuse a syntax before " +
            "any library brings it, so this is no error; check the spelling.",
            "Fix the name if it is misspelt; leave it if you mean to refuse a syntax ahead of time.",
            SharedExample("syntax.deny = [acme.sahred]", "print(42);\n"),
            SharedExample("syntax.deny = [acme.shared]", "print(42);\n"));
        yield return Compile("FLET1759", Families.Packages,
            "A file writes the keyword of a syntax that project.pad's 'syntax.deny' refuses. The deny always wins: over " +
            "a library that requires its syntax, over 'import x with syntax' and over 'use'. The message names the line " +
            "of project.pad that denies it.",
            "Write the construct in plain Froglet, or remove the name from syntax.deny.",
            SharedExample("syntax.deny = [acme.shared]", shared),
            SharedExample("syntax.deny = [acme.shared]", "var score = 41;\nprint(score + 1);\n"));
        yield return Compile("FLET1760", Families.Packages,
            "A file asks for a syntax that project.pad denies, with 'use' or with 'import x with syntax'. The project has " +
            "the last word: the request is refused rather than silently ignored.",
            "Remove the 'use' line (or 'with syntax'), or remove the name from syntax.deny.",
            SharedExample("syntax.deny = [acme.shared]", "use acme.shared;\nprint(42);\n"),
            SharedExample("syntax.deny = [acme.shared]", "print(42);\n"));
        yield return Compile("FLET1761", Families.Packages,
            "An import or include ends in 'with syntax', but the module belongs to no installed library that brings " +
            "syntax: there is nothing to turn on.",
            "Remove 'with syntax', or install the library whose syntax you want.",
            "// file: tools.flet\nexport fun shown(): Int {\n    return 1;\n}\n// file: main.flet\n" +
            "import tools.{shown} with syntax\nprint(shown());\n",
            "// file: tools.flet\nexport fun shown(): Int {\n    return 1;\n}\n// file: main.flet\n" +
            "import tools.{shown}\nprint(shown());\n");
        yield return Compile("FLET1762", Families.Packages,
            "A warning: the same name is in both 'syntax' and 'syntax.deny'. The deny wins, so the syntax stays off.",
            "Keep the name in one list only.",
            SharedExample("syntax = [acme.shared]\n    syntax.deny = [acme.shared]", "print(42);\n"),
            SharedExample("syntax.deny = [acme.shared]", "print(42);\n"));
        yield return Compile("FLET1763", Families.Packages,
            "A language mapping, provider selection or restriction is malformed or ambiguous.",
            "Use one valid setting per name and one source per module.",
            "disable ;\nprint(1);\n", "disable async\nprint(1);\n");
        yield return Compile("FLET1764", Families.Packages,
            "The replacement does not satisfy the public contract of the requested module.",
            "Match the exported signatures or select the original implementation.",
            ProviderExample("String"), ProviderExample("Int"));
        yield return Compile("FLET1765", Families.Packages,
            "The current profile forbids allocation or cannot prove an operation allocation-free.",
            "Use scalar values or move the allocation outside the restricted code.",
            "disable allocation\nfun size(): List<Int> { return [1]; }\n",
            "disable allocation\nfun size(): Int { return 1; }\n");
        yield return Compile("FLET1766", Families.Packages,
            "A restricted function calls itself directly, through a cycle or through an unverified target.",
            "Use a bounded loop or a direct call with an acyclic call graph.",
            "disable recursion\nfun size(): Int { return size(); }\n",
            "disable recursion\nfun size(): Int { return 1; }\n");
    }

    private static string ProviderExample(string type) => Files(
        ("costs.flet", "export fun cost(n: Int): Int { return n; }\n"),
        ("alternate.flet", $"export fun cost(n: {type}): Int {{ return 1; }}\n"),
        ("main.flet", "import costs.{cost} from alternate;\nprint(cost(2));\n"));

    /// <summary>A project with one package whose syntax <c>shared Int x = v</c> declares a global, and a syntax setting.</summary>
    private static string SharedExample(string setting, string main) => Files(
        ("froglet-package.json", SharedPackage),
        (FletProjectManifest.DefaultFileName,
            $"project {{\n    include std\n    extensions = [\"froglet-package.json\"]\n    features {{ acme.shared = [] }}\n" +
            $"    {setting}\n}}\n"),
        ("main.flet", main));

    private const string SharedPackage = """
        {
          "schemaVersion": 1, "id": "acme.shared", "version": "1.0.0",
          "features": [ {
            "name": "acme.shared",
            "syntaxes": [ {
              "id": "shared", "category": "topLevelDeclaration",
              "pattern": [
                { "kind": "keyword", "text": "shared" },
                { "kind": "typeReference", "capture": "type" },
                { "kind": "identifier", "capture": "name" },
                { "kind": "punctuation", "text": "=" },
                { "kind": "expression", "capture": "value" }
              ],
              "lowering": { "declarations": [ {
                "kind": "global", "type": { "capture": "type" }, "name": { "capture": "name" },
                "initializer": { "capture": "value" }
              } ] }
            } ]
          } ]
        }

        """;

    private const string ValueCapture = """{ "kind": "expression", "capture": "value" }""";

    private const string TimesTwo =
        """{ "kind": "binary", "operator": "*", "left": { "kind": "capture", "capture": "value" }, "right": { "kind": "intLiteral", "value": 2 } }""";

    private const string Pair =
        """{ "kind": "binary", "operator": "+", "left": { "kind": "capture", "capture": "value" }, "right": { "kind": "capture", "capture": "value" } }""";

    private const string FourCopies = $$"""{ "kind": "binary", "operator": "+", "left": {{Pair}}, "right": {{Pair}} }""";

    private static string Repeat(int maxCount) =>
        $$"""{ "kind": "repeat", "maxCount": {{maxCount}}, "elements": [ { "kind": "punctuation", "text": "!" } ] }""";

    /// <summary><paramref name="levels"/> <paramref name="kind"/> pattern elements, each inside the previous one.</summary>
    private static string Nested(string kind, int levels) => levels == 0
        ? """{ "kind": "punctuation", "text": "!" }"""
        : $$"""{ "kind": "{{kind}}", "elements": [ {{Nested(kind, levels - 1)}} ] }""";

    /// <summary>A project with one package whose syntax lowers <c>twice x</c> (or another keyword) to an expression.</summary>
    private static string TwiceExample(
        string feature = "acme.twice",
        string keyword = "twice",
        string pattern = ValueCapture,
        string expression = TimesTwo,
        string? use = null) => Files(
            ("froglet-package.json", TwicePackage("acme.twice", feature, keyword, pattern, expression)),
            (FletProjectManifest.DefaultFileName,
                $"project {{\n    include std\n    extensions = [\"froglet-package.json\"]\n    features {{ {feature} = [] }}\n}}\n"),
            ("main.flet", $"use {feature};\n" + (use ?? $"print({keyword} 21);\n")));

    private static string TwicePackage(string id, string feature, string keyword, string pattern, string expression) =>
        $$"""
        {
          "schemaVersion": 1, "id": "{{id}}", "version": "1.0.0",
          "features": [ {
            "name": "{{feature}}",
            "syntaxes": [ {
              "id": "{{keyword}}", "category": "expressionHead",
              "pattern": [ { "kind": "keyword", "text": "{{keyword}}" }, {{pattern}} ],
              "lowering": { "declarations": [ { "kind": "expressionStatement", "expression": {{expression}} } ] }
            } ]
          } ]
        }

        """;

    private static string Files(params (string Name, string Text)[] files) =>
        string.Concat(files.Select(file => FileMarker + file.Name + "\n" + file.Text));
}
