namespace Froglet.Bytecode.Serialization;

/// <summary>
/// What a precompiled package's bytecode gives the programs linked against it (FROGLET_SPEC.md §15.5.4): its name,
/// its public modules, and the function id of every function those modules declare, under the module that declares
/// it, and the names of the classes, interfaces, structs, enums and records they declare, which a program never
/// declares twice and by which they are found. It is the optional
/// section <c>0x82</c> of the package's <c>.fletbc</c> file, which a reader of the format skips when it does not know
/// it: the file stays a format 1 file.
/// </summary>
/// <example>
/// <code>
/// FletPackageExports? exports = FletBytecodeFile.ReadPackageExports(File.ReadAllBytes("dreamnet.fletbc"));
/// int createNetwork = exports!.Functions.Single(f => f is { Module: "dreamnet", Name: "createNetwork" }).FunctionId;
/// </code>
/// </example>
public sealed record FletPackageExports(
    string Package,
    IReadOnlyList<string> Modules,
    IReadOnlyList<FletPackageExport> Functions,
    IReadOnlyList<string> Types)
{
    /// <summary>The layout version of the section, read before anything else of it.</summary>
    public const int Layout = 1;
}

/// <summary>A function of a public module: its module's dotted name, its name in the bytecode, its id there.</summary>
public sealed record FletPackageExport(string Module, string Name, int FunctionId);
