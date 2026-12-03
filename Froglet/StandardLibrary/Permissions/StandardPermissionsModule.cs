using Froglet.Hosting;

namespace Froglet.StandardLibrary.Permissions;

/// <summary>
/// <c>std.permissions</c> (FROGLET_SPEC.md §15.4.8): asks the system, at run time, for a device capability the
/// manifest requests with a <c>capability</c> line. <c>status(name)</c> answers <c>"granted"</c>, <c>"limited"</c>,
/// <c>"denied"</c>, <c>"prompt"</c> or <c>"unavailable"</c>; <c>request(name, done)</c> asks the system when it must,
/// then calls <c>done</c> once with the new status. The name is a string literal naming a requested device capability
/// (FLET4205), so what a program may ask is written in its manifest.
/// </summary>
/// <remarks>
/// This is the contract and its desktop answer: where a capability needs no permission — the virtual machine, a
/// Windows executable, a Linux package outside Flatpak — the status is <c>"granted"</c>, and <c>request</c> answers at
/// once. The mobile hosts and the web build replace it with the system's own prompt (lot P7 of
/// docs/PLATFORMS-DESIGN.md). <c>request</c> takes a function rather than returning a Future because native C has no
/// <c>async</c> (§10.1).
/// </remarks>
/// <example>
/// With <c>capability location "Shows the weather where you are."</c> in <c>froglet.fletproj</c>:
/// <code>
/// include std.permissions as permissions;
///
/// var status = permissions.status("location")   // "granted" on a desktop; "prompt" on a phone not yet asked
/// </code>
/// </example>
public sealed class StandardPermissionsModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.permissions";

    /// <summary>The Froglet source of the module.</summary>
    public const string Text = """
        /// What the system says of a device capability the manifest requests: "granted", "limited" (a part only: some
        /// photos, an approximate position), "denied", "prompt" (the system has not asked yet) or "unavailable" (the
        /// device or the system has none). Natively on a desktop, where no permission is asked, "granted".
        export fun status(name: String): String { return "granted"; }

        /// Asks the system for a device capability when it must, then calls done once with the new status.
        export fun request(name: String, done: fun(String): Void): Void { done(status(name)); }

        """;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "std.permissions:1");

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
