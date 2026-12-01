namespace Froglet.Hosting;

/// <summary>
/// The platform a program is built for (<see cref="FletHostBuilder.ForTarget"/>, FROGLET_SPEC.md §15.3). One source
/// tree builds for every target: <c>std.platform</c> tells the program which one it is, and a module may have a
/// per-target file (<c>keys.web.flet</c> beside <c>keys.flet</c>) that replaces it for that target only.
/// </summary>
public enum FletBuildTarget
{
    /// <summary>
    /// The virtual machine, typed IL and the C backend (<c>frog run</c>, <c>frog build --lib</c>): the program runs
    /// natively, as LilyFrame's FrogLight runs a page's logic.
    /// </summary>
    Native,

    /// <summary>The JavaScript backend (<c>frog build --target web</c>): the program runs in a browser.</summary>
    Web
}

/// <summary>Names and file conventions of <see cref="FletBuildTarget"/>.</summary>
public static class FletBuildTargets
{
    /// <summary>The target's name as programs and file names spell it: <c>native</c> or <c>web</c>.</summary>
    public static string Name(this FletBuildTarget target) => target switch
    {
        FletBuildTarget.Web => "web",
        _ => "native"
    };

    /// <summary>The target named <paramref name="name"/> (<c>native</c>, <c>web</c>), or null.</summary>
    public static FletBuildTarget? Parse(string? name) => name switch
    {
        "native" => FletBuildTarget.Native,
        "web" => FletBuildTarget.Web,
        _ => null
    };

    /// <summary>
    /// The file a source module is read from for <paramref name="target"/>: <c>dir/name.&lt;target&gt;.flet</c>
    /// (<c>name.web.flet</c>, <c>name.native.flet</c>) when that file exists, else <paramref name="path"/> itself
    /// (<c>dir/name.flet</c>). A per-target file replaces the whole module for that target, so it declares everything
    /// the module exports there.
    /// </summary>
    public static string ResolveSourceFile(string path, FletBuildTarget target)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!path.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
            return path;
        string variant = path[..^".flet".Length] + "." + target.Name() + ".flet";
        return File.Exists(variant) ? variant : path;
    }
}
