namespace Froglet.Packages.Native.Bind;

public sealed class RustBindPlanner(FrogBindSettings settings, FrogBindRules rules)
{
    public BindPlan Plan() => throw new FrogBindException($"Rust ({settings.Library}, {rules.File}) is not supported yet.");
}

public static class RustBindWriter
{
    public static IEnumerable<BindFile> Files(FrogBindSettings settings, BindPlan plan) => [];
}
