using Froglet.Compilation.Il;

namespace Froglet.LanguageServer.Mcp.Explain;

/// <summary>
/// The explanations <c>frog_explain</c> gives when no catalogue is plugged in, derived from the compiler: the
/// codes it really emits (<see cref="CompilerCodeIndex"/>), the specification's paragraphs that cite them,
/// the IL support matrix, and hand-written examples for the codes agents meet most.
/// </summary>
/// <remarks>
/// Every example is proven by the test suite: the failing program reports its code, the fixed one compiles
/// and runs cleanly. This list is deliberately short; the A17 catalogue (lf/A17-ai-diagnostics) and the
/// one-CLI catalogue (lf/frog-one-cli) document more codes in the same shape and should replace it through
/// <see cref="IFrogletExplanationSource"/> once merged.
/// </remarks>
public sealed class CompilerExplanationSource : IFrogletExplanationSource
{
    /// <summary>A hand-written explanation with a failing and a fixed example.</summary>
    public sealed record Entry(string Code, string Cause, string Help, string Failing, string Fixed);

    public static CompilerExplanationSource Instance { get; } = new();

    /// <summary>The hand-written entries, in code order.</summary>
    public static IReadOnlyList<Entry> Entries { get; } =
    [
        new("FLET1103",
            "The parser expected a particular token (here a closing parenthesis) and found something else: a call, " +
            "a list or a block was left open, or a separator is missing.",
            "Look at the end of the reported line and the line before it: close what was opened there.",
            "print(\"hello\"\n",
            "print(\"hello\")\n"),
        new("FLET1201",
            "A variable is declared twice in the same scope.",
            "Assign the existing variable instead of declaring it again, or give the second one another name.",
            "var x = 1\nvar x = 2\nprint(x)\n",
            "var x = 1\nx = 2\nprint(x)\n"),
        new("FLET1202",
            "A name is used that is not declared anywhere visible: a typo, a variable declared later or in another " +
            "scope, or a symbol of a module that is not imported.",
            "Declare the name before using it, fix its spelling, or import the module that exports it.",
            "print(count)\n",
            "var count = 3\nprint(count)\n"),
        new("FLET1205",
            "A function is called with the wrong number of arguments.",
            "Pass exactly the parameters the function declares (optional ones may be left out).",
            "fun add(a: Int, b: Int): Int {\n    return a + b\n}\nprint(add(1))\n",
            "fun add(a: Int, b: Int): Int {\n    return a + b\n}\nprint(add(1, 2))\n"),
        new("FLET1206",
            "A constant is assigned after its declaration. A 'const' (or a 'val') is bound once.",
            "Declare it with 'var' if it must change, or compute the final value in its declaration.",
            "const limit = 3\nlimit = 4\nprint(limit)\n",
            "var limit = 3\nlimit = 4\nprint(limit)\n"),
        new("FLET1213",
            "A method is called on a value whose type has no such method (a standard library type, here String).",
            "Check the type's members: hover the value with frog_hover, or read the standard library interface.",
            "String name = \"frog\"\nprint(name.shout())\n",
            "String name = \"frog\"\nprint(name.toUpper())\n"),
        new("FLET1215",
            "A value of one type is assigned to a variable declared with another type.",
            "Convert the value, or change the variable's declared type. A variable that may be empty needs an " +
            "optional type (Int?).",
            "Int total = \"three\"\nprint(total)\n",
            "Int total = 3\nprint(total)\n"),
        new("FLET1216",
            "An argument's type does not match the type of the parameter it is passed to.",
            "Pass a value of the declared type, or convert it (str(n) turns a number into a String).",
            "fun greet(name: String): String {\n    return \"Hello, \" + name\n}\nprint(greet(42))\n",
            "fun greet(name: String): String {\n    return \"Hello, \" + name\n}\nprint(greet(\"Ada\"))\n"),
        new("FLET1254",
            "A match over an enum does not cover every variant, so some values would match no arm.",
            "Add an arm for each missing variant (the message lists them), or a final '_ =>' arm.",
            "enum Shape { Circle(Float), Square(Float) }\nfun area(shape: Shape): Float {\n    return match (shape) {\n" +
            "        Circle(r) => 3.14 * r * r\n    }\n}\nprint(area(Shape.Circle(1.0)))\n",
            "enum Shape { Circle(Float), Square(Float) }\nfun area(shape: Shape): Float {\n    return match (shape) {\n" +
            "        Circle(r) => 3.14 * r * r,\n        Square(side) => side * side\n    }\n}\nprint(area(Shape.Circle(1.0)))\n"),
        new("FLET1290",
            "A named argument names no parameter of the function. The message suggests the closest name.",
            "Use the parameter names the function declares, or pass the argument by position.",
            "fun add(a: Int, b: Int): Int {\n    return a + b\n}\nprint(add(a: 1, c: 2))\n",
            "fun add(a: Int, b: Int): Int {\n    return a + b\n}\nprint(add(a: 1, b: 2))\n"),
        new("FLET1403",
            "A field is read or written that the class does not declare.",
            "Declare the field in the class, or use one of the fields it has.",
            "class Point {\n    var x: Int = 0\n}\nvar p = Point()\nprint(p.y)\n",
            "class Point {\n    var x: Int = 0\n    var y: Int = 0\n}\nvar p = Point()\nprint(p.y)\n"),
        new("FLET2501",
            "At run time, a list was indexed outside its bounds (or with a value that is not an Int).",
            "Check the index against the list's length before reading, or iterate with 'for (item in list)'.",
            "List<Int> items = [1, 2, 3]\nprint(items[5])\n",
            "List<Int> items = [1, 2, 3]\nif (items.length > 2) {\n    print(items[2])\n}\n"),
        new("FLET4000",
            "At run time, the program threw a value and nothing caught it; the message is the thrown value.",
            "Catch it with try { … } catch (error) { … }, or remove the condition that throws.",
            "fun check(n: Int): Int {\n    if (n < 0) {\n        throw \"negative\"\n    }\n    return n\n}\nprint(check(-1))\n",
            "fun check(n: Int): Int {\n    if (n < 0) {\n        throw \"negative\"\n    }\n    return n\n}\n" +
            "try {\n    print(check(-1))\n} catch (error) {\n    print(\"refused:\", error)\n}\n"),
        new("FLET5001",
            "The program executed more instructions than its budget allows: usually a loop that never ends.",
            "Make the loop's condition become false. If the work is real, raise the budget (maxInstructions, or " +
            "frog run --max-instructions).",
            "var i = 0\nwhile (i < 10) {\n    print(i)\n}\n",
            "var i = 0\nwhile (i < 10) {\n    print(i)\n    i = i + 1\n}\n"),
    ];

    private static readonly Dictionary<string, Entry> ByCode = Entries.ToDictionary(entry => entry.Code, StringComparer.Ordinal);

    public IReadOnlyList<string> KnownCodes => CompilerCodeIndex.All;

    public FrogletExplanation? Explain(string code)
    {
        IReadOnlyList<SpecificationExcerpt> specification = SpecificationIndex.Excerpts(code);

        if (ByCode.TryGetValue(code, out Entry? entry))
            return new FrogletExplanation(code, entry.Cause, entry.Help, entry.Failing, entry.Fixed, specification, "catalogue");

        if (FletIlSupportMatrix.Entries.FirstOrDefault(candidate => candidate.Id == code) is { } il)
        {
            return new FrogletExplanation(code, il.Description,
                il.SupportLevel == FletIlSupportLevel.Rejected
                    ? "Correct what the message points at: the IL tier refuses this program as written."
                    : "Run the program on the VM, which supports this construct; the IL tier does not yet.",
                null, null, specification, "IL support matrix");
        }

        if (!CompilerCodeIndex.All.Contains(code, StringComparer.Ordinal))
            return null;

        return specification.Count > 0
            ? new FrogletExplanation(code, specification[0].Text,
                "Run frog_check on the failing file: the diagnostic carries the exact message, often a help line and " +
                "sometimes a fix.", null, null, specification, "specification")
            : new FrogletExplanation(code,
                "A diagnostic the Froglet compiler or runtime reports; no explanation is written for it yet.",
                "Run frog_check on the failing file: the diagnostic carries the exact message, often a help line and " +
                "sometimes a fix.", null, null, specification, "compiler");
    }
}
