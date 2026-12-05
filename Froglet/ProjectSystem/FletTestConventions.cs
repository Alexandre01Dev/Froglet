using Froglet.Bytecode;

namespace Froglet.ProjectSystem;

/// <summary>
/// What a test is, as <c>frog test</c> and the MCP server's test tool both read a project: files named
/// <c>*_test.flet</c>; in each, every top-level function named <c>test</c>, <c>testSomething</c> or
/// <c>test_something</c> that takes no parameter.
/// </summary>
public static class FletTestConventions
{
    public const string FileSuffix = "_test.flet";

    public static bool IsTestFile(string path)
    {
        string name = Path.GetFileName(path);
        return name.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase) && name.Length > FileSuffix.Length;
    }

    /// <summary>
    /// <c>test</c>, <c>testGreet</c>, <c>test_greet</c>, <c>test2</c> are test names; <c>testament</c> is not.
    /// </summary>
    public static bool IsTestFunctionName(string name)
    {
        if (!name.StartsWith("test", StringComparison.Ordinal))
            return false;
        if (name.Length == 4)
            return true;
        char next = name[4];
        return char.IsAsciiLetterUpper(next) || char.IsAsciiDigit(next) || next == '_';
    }

    /// <summary>
    /// The test functions declared by the entry file of <paramref name="module"/> itself, in declaration
    /// order — functions imported from other modules are linked into the same module and are not tests. A test
    /// name on a function that takes parameters is listed in <paramref name="skipped"/>.
    /// </summary>
    public static IReadOnlyList<FletFunction> TestFunctions(BytecodeModule module, out IReadOnlyList<string> skipped)
    {
        List<FletFunction> tests = [];
        List<string> refused = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FletFunction function in module.Functions.OrderBy(function => function.EntryPoint))
        {
            if (!IsTestFunctionName(function.Name) || !seen.Add(function.Name))
                continue;
            if (function.EntryPoint < 0 || function.EntryPoint >= module.Instructions.Count ||
                module.Instructions[function.EntryPoint].SourceIndex != 0)
            {
                continue;
            }
            if (function.ParameterCount != 0)
            {
                refused.Add(function.Name);
                continue;
            }
            tests.Add(function);
        }
        skipped = refused;
        return tests;
    }
}
