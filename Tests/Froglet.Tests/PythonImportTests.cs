using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Interop.Python;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>import python</c> (Docs/froglet/python.md, "Python from Froglet"): where it is allowed, what python/m.fleti
/// declares, the module generated from it. The run against CPython is Examples/FrogletPython (its README).
/// </summary>
public sealed class PythonImportTests
{
    private const string Header = "interop python\n";

    private static FletCompilationResult CompileIn(string? manifest, string source, params (string Path, string Text)[] files)
    {
        string directory = Directory.CreateTempSubdirectory("froglet-python-import").FullName;
        try
        {
            if (manifest is not null)
                File.WriteAllText(Path.Combine(directory, FletProjectManifest.DefaultFileName), manifest);
            foreach ((string path, string text) in files)
            {
                string full = Path.Combine(directory, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
            string sourcePath = Path.Combine(directory, "main.flet");
            File.WriteAllText(sourcePath, source);
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                .AllowNativeLibraries()
                .Build();
            return FletCompilation.Create(source, sourcePath).Compile(host);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Codes(FletCompilationResult result) =>
        string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Code).Distinct());

    [Fact]
    public void A_typed_module_compiles_in_a_project_and_file_that_say_interop_python()
    {
        FletCompilationResult result = CompileIn(
            "include std\ninterop python\n",
            Header + "import python \"math\"\nimport python \"statistics\" as stats\ninclude froglet.python\n" +
            "Float root = math.sqrt(2.0);\nFloat mean = stats.mean([1.0, 2.0]);\nFloat pi = math.pi();\n" +
            "Result<Float, Error> checked = math.checkedSqrt(-1.0);\nPyObject json = pyImport(\"json\");\n",
            ("python/math.fleti",
                "module math;\n\n/// Root.\nnative fun sqrt(x: Float): Float;\n/// @python sqrt\n" +
                "native fun checkedSqrt(x: Float): Result<Float, Error>;\nnative let pi: Float;\n"),
            ("python/statistics.fleti", "module statistics;\nnative fun mean(values: List<Float>): Float;\n"));
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
    }

    [Fact]
    public void A_module_without_fleti_has_the_dynamic_api()
    {
        FletCompilationResult result = CompileIn(
            "include std\ninterop python\n",
            Header + "import python \"os.path\"\ninclude froglet.python\nPyObject joined = path.pyCall(\"join\", []);\nPyObject module = path.pyModule();\n");
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
    }

    [Fact]
    public void Python_is_off_without_the_project_line()
    {
        Assert.Equal("FLET1872", Codes(CompileIn("include std\n", Header + "import python \"math\"\n")));
        Assert.Equal("FLET1872", Codes(CompileIn(null, Header + "import python \"math\"\n")));
    }

    [Fact]
    public void Only_a_file_headed_interop_python_imports_from_python()
    {
        Assert.Equal("FLET1871", Codes(CompileIn("include std\ninterop python\n", "import python \"math\"\n")));
        Assert.Equal("FLET1871", Codes(CompileIn("include std\ninterop python\n", "include froglet.python\n")));
    }

    [Fact]
    public void The_header_comes_first()
    {
        FletCompilationResult result = CompileIn(
            "include std\ninterop python\n",
            "import python \"math\"\ninterop python\n");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1873");
    }

    [Fact]
    public void Unknown_languages_and_module_names_are_refused()
    {
        Assert.Contains("FLET1870", Codes(CompileIn("include std\ninterop python\n", "interop ruby\nimport ruby \"x\"\n")));
        Assert.Equal("FLET1874", Codes(CompileIn("include std\ninterop python\n", Header + "import python \"1x\"\n")));
        Assert.Equal("FLET1501", Codes(CompileIn("include std\ninterop ruby\n", "print(1);\n")));
    }

    [Fact]
    public void A_fleti_line_it_does_not_understand_is_FLET1875()
    {
        FletCompilationResult result = CompileIn(
            "include std\ninterop python\n",
            Header + "import python \"math\"\n",
            ("python/math.fleti", "module math;\nnative fun sqrt(x: Complex): Float;\n"));
        Diagnostics.Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1875", diagnostic.Code);
        Assert.EndsWith("math.fleti", diagnostic.FilePath);
    }

    [Fact]
    public void The_interface_reader_keeps_names_types_and_docs()
    {
        FletPythonInterface declared = FletPythonInterface.Read(SourceText.From(
            "module m;\n\n/// Adds.\n/// @python add_all\nnative fun add(values: List<Int>, label: String?): Result<Int?, Error>;\n" +
            "native let version: String;\nnative fun reset();\nnative fun pyModule(): Int;\n", "m.fleti"), "m");
        Assert.Equal(["add", "version", "reset"], declared.Declarations.Select(declaration => declaration.Name));
        FletPythonDeclaration add = declared.Declarations[0];
        Assert.Equal("add_all", add.PythonName);
        Assert.Equal(["Adds."], add.Documentation);
        Assert.Equal("List<Int>", add.Parameters[0].Type.Froglet);
        Assert.Equal("String?", add.Parameters[1].Type.Froglet);
        Assert.Equal("Result<Int?, Error>", add.Result.Froglet);
        Assert.True(declared.Declarations[1].IsAttribute);
        Assert.Equal("Void", declared.Declarations[2].Result.Name);
        Assert.Contains(declared.Diagnostics, diagnostic => diagnostic.Message.Contains("'pyModule'"));
    }

    [Fact]
    public void Collection_literal_arguments_fit_typed_parameters()
    {
        FletCompilationResult result = CompileIn(
            "include std\ninterop python\n",
            Header + "import python \"os.path\"\ninclude froglet.python\n" +
            "PyObject joined = path.pyCall(\"join\", []);\n" +
            "fun count(xs: List<Int>, m: Map<String, Int>, o: List<Int>?): Int { return xs.length + m.length; }\n" +
            "Int n = count([], {}, []);\n");
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.Equal("FLET1216", Codes(CompileIn(null, "fun f(xs: List<Int>): Int { return xs.length; }\nInt n = f([\"x\"]);\n")));
    }

    [Fact]
    public void The_wrapper_converts_and_disposes()
    {
        FletPythonInterface declared = FletPythonInterface.Read(SourceText.From(
            "native fun gcd(a: Int, b: Int): Int;\nnative fun find(name: String): PyObject?;\n", "m.fleti"), "m");
        string source = FletPythonWrapper.Write("m", declared);
        Assert.Contains("include froglet.python", source);
        Assert.Contains("List<PyObject> arguments = [pyInt(a), pyInt(b)];", source);
        Assert.Contains("pyCallTaking(pyModule(), \"gcd\", arguments)", source);
        Assert.Contains("result.dispose();", source);
        Assert.Contains(".orNull()", source);
    }
}
