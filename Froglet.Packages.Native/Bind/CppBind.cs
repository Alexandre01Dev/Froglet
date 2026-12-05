namespace Froglet.Packages.Native.Bind;

/// <summary>Placeholder while the C++ reader is written.</summary>
public sealed class CppModel;

public sealed class CppHeaderReader(ClangTool clang, FrogBindSettings settings, string packageDirectory)
{
    public Task<CppModel> ReadAsync(FrogBindRules rules, CancellationToken cancellationToken) =>
        throw new FrogBindException($"C++ is not supported yet ({clang.CPath}, {settings.Library}, {packageDirectory}, {rules.File}, {cancellationToken.IsCancellationRequested}).");
}

public sealed class CppBindPlanner(FrogBindSettings settings, FrogBindRules rules, CppModel model)
{
    public BindPlan Plan() => throw new FrogBindException($"C++ ({settings.Library}, {rules.File}, {model}).");
}

public sealed class RustBindPlanner(FrogBindSettings settings, FrogBindRules rules)
{
    public BindPlan Plan() => throw new FrogBindException($"Rust ({settings.Library}, {rules.File}).");
}

public static class RustBindWriter
{
    public static IEnumerable<BindFile> Files(FrogBindSettings settings, BindPlan plan) => [];
}
