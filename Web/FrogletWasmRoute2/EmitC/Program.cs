using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.StandardLibrary;

// Usage: EmitC <kernel.flet> <iterationCount> <outputDirectory>
// Writes kernel.c, froglet-rt.h, froglet-rt.c and entry.txt (the C name of `kernel`), exactly what the
// benchmark suite hands to the host C compiler — here they go to a wasm32 compiler instead.
if (args.Length != 3)
{
    Console.Error.WriteLine("usage: EmitC <kernel.flet> <iterationCount> <outputDirectory>");
    return 64;
}

string source = $"Int iterationCount = {long.Parse(args[1])};\n" + await File.ReadAllTextAsync(args[0]);
FletHost host = new FletHostBuilder()
    .AddStandardLoweringHandlers()
    .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
    .Build();
FletCompilationResult compilation = FletCompilation.Create(source, "<kernel>").Compile(host);
if (!compilation.IsSuccess)
{
    foreach (Diagnostic diagnostic in compilation.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return 1;
}

FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host).CompileFunction("kernel");
if (!emitted.IsSuccess)
{
    Console.Error.WriteLine($"the C backend declined the kernel: {emitted.FailureReason}");
    return 2;
}

Directory.CreateDirectory(args[2]);
await File.WriteAllTextAsync(Path.Combine(args[2], "kernel.c"), emitted.Source);
await File.WriteAllTextAsync(Path.Combine(args[2], "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
await File.WriteAllTextAsync(Path.Combine(args[2], "froglet-rt.c"), FletCCompiler.RuntimeSource);
await File.WriteAllTextAsync(Path.Combine(args[2], "entry.txt"), emitted.EntryPointName);
return 0;
