using System.Text;

namespace Froglet.Evals.Tests.Harness;

/// <summary>Finds the repository's files the tests read: the shipped suite and the example.</summary>
public static class Repository
{
    private static readonly Lazy<string> RootLazy = new(FindRoot);

    public static string Root => RootLazy.Value;

    public static string CoreSuite => Path.Combine(Root, "Tools", "FrogletEvals", "suites", "froglet-core");

    public static string Example => Path.Combine(Root, "Examples", "evals");

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException($"No Froglet.sln found above '{AppContext.BaseDirectory}'.");
    }
}

/// <summary>A temporary folder, deleted at the end of the test.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frog-evals-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>Writes a file (folders created) and returns its full path.</summary>
    public string Write(string relativePath, string content)
    {
        string full = Full(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(false));
        return full;
    }

    public string Full(string relativePath) =>
        System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Small suites written on disk for one test.</summary>
public static class Suites
{
    /// <summary>The function every test task asks for, its driver, and a reference answer.</summary>
    public const string SumSolution = """
        fun sumList(values: List<Int>): Int {
            var total = 0
            for (value in values) {
                total = total + value
            }
            return total
        }
        """;

    public const string SumDriver = """
        print(sumList([]))
        print(sumList([1, 2, 3]))
        print(sumList([-4, 4, 10]))
        """;

    /// <summary>A suite of one task (<c>basics-sum</c>) and two conditions, <c>once</c> and <c>check</c>.</summary>
    public static string WriteSumSuite(TempFolder folder, string name = "mini")
    {
        folder.Write($"{name}/suite.json", """
            { "name": "mini", "language": "Froglet", "fences": ["froglet", "flet"], "extension": ".flet", "grader": "froglet" }
            """);
        folder.Write($"{name}/conditions/once.json", """{ "description": "one answer", "maxRounds": 1, "feedback": "none" }""");
        folder.Write($"{name}/conditions/check.json", """{ "description": "three answers", "maxRounds": 3, "feedback": "diagnostics" }""");
        folder.Write($"{name}/tasks/basics-sum/prompt.md", "Write a function `sumList` that takes a list of integers and returns their sum.");
        folder.Write($"{name}/tasks/basics-sum/solution.flet", SumSolution);
        folder.Write($"{name}/tasks/basics-sum/driver.flet", SumDriver);
        return folder.Full(name);
    }

    /// <summary>A task built in memory, for the grader alone.</summary>
    public static EvalTask SumTask(string? driver = SumDriver, long budget = 1_000_000) =>
        new("basics-sum", "basics", "Sum a list.", SumSolution, driver, budget, Path.GetTempPath());

    public static string Fenced(string code) => $"```froglet\n{code}\n```";
}
