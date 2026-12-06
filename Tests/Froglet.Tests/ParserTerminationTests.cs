using Froglet.Compilation;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The parser must finish on every input, whatever it reports. A keyword where a name is expected used to stop
/// a loop from moving — `record R { on: Int }` never returned — so every keyword is tried in every position
/// that takes a name, each under a time limit.
/// </summary>
public sealed class ParserTerminationTests
{
    private static readonly string[] Keywords = ["abstract", "as", "break", "catch", "class", "const", "continue", "defer", "else", "emit", "enum", "event", "exclude", "export", "extends", "false", "finally", "for", "fun", "if", "import", "in", "include", "init", "interface", "is", "null", "on", "override", "private", "readonly", "ref", "return", "static", "struct", "super", "this", "throw", "true", "try", "use", "using", "var", "while"];

    private static readonly string[] Templates =
    [
        "record R { K: Int }",
        "record R { x: Int, K: Int }",
        "enum E { K }",
        "enum E { A(K: Int) }",
        "class C { var K: Int = 0 }",
        "class C { fun K(): Int { return 1; } }",
        "struct S { var K: Int = 0 }",
        "fun f(K: Int): Int { return 1; }",
        "fun K(): Int { return 1; }",
        "record R { x: Int }\nvar r = R(K: 1);",
        "fun f(x: Int): Int { return x; }\nvar a = f(K: 2);",
        "var m = {K: 1};",
        "record R { x: Int }\nvar r = R(x: 1);\nvar y = r.K;",
        "var v = match (1) { K => 1, _ => 2 };",
        "type K = Int",
        "var K = 1;",
        "fun f(): Int { var K = 1; return 1; }",
        "record R { x: Int }\nvar r = R(x: 1);\nvar s = r with { K: 2 };",
    ];

    public static TheoryData<string> Programs()
    {
        TheoryData<string> programs = [];
        foreach (string template in Templates)
        {
            foreach (string keyword in Keywords)
                programs.Add(template.Replace("K", keyword, StringComparison.Ordinal));
        }
        return programs;
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task CompilingAnyProgramFinishes(string source)
    {
        FletHost host = new FletHostBuilder().Build();
        Task compile = Task.Run(() => FletCompilation.Create(source, "termination.flet").Compile(host));
        bool finished = await Task.WhenAny(compile, Task.Delay(TimeSpan.FromSeconds(10))) == compile;
        Assert.True(finished, $"The compiler did not finish on:\n{source}");
        await compile; // a compiler that throws fails the test too
    }
}
