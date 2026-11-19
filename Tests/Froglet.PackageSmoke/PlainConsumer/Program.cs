using System.Globalization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

using StringWriter output = new(CultureInfo.InvariantCulture) { NewLine = "\n" };
FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
string path = Path.Combine(AppContext.BaseDirectory, "Froglet", "Interfaces", "std.fleti");
if (!File.ReadAllText(path).Contains("native fun str(value: Any): String;", StringComparison.Ordinal))
{
    throw new InvalidOperationException("Missing packaged standard interface.");
}
FletCompilationResult compilation = FletCompilation.Create("print(str(42));").Compile(host);
if (!compilation.IsSuccess || compilation.Module is null)
{
    throw new InvalidOperationException(string.Join("\n", compilation.Diagnostics));
}
using FletVirtualMachine vm = new(compilation.Module, host);
FletExecutionResult execution = vm.Execute();
if (!execution.IsSuccess || output.ToString() != "42\n")
{
    throw new InvalidOperationException($"Unexpected Froglet result: {execution.Error}; {output}");
}
Console.WriteLine("Runtime-only consumer succeeded: 42");
