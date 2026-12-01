using Froglet.Hosting;

namespace Froglet.StandardLibrary.Platform;

/// <summary>
/// <c>std.platform</c> (FROGLET_SPEC.md §15.3): what the build of the program runs on, so that one source builds for
/// every target and asks only where it must. Every host that registers <c>std</c> offers it, generated for the host's
/// <see cref="FletHost.BuildTarget"/>: <c>include std.platform as platform;</c> then <c>platform.isWeb()</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>target()</c> is <c>"native"</c> or <c>"web"</c> and is fixed by the build, so a backend folds the branches on it
/// like any call to a function returning a constant. <c>form()</c> is <c>"desktop"</c> or <c>"mobile"</c>: a native
/// build runs on a desktop today (FrogLight), and a web build asks the browser when the program starts (a coarse
/// pointer without hover is mobile), through the JavaScript backend's <c>webplatform.form</c> native, which only a web
/// build's host registers.
/// </para>
/// <para>Its text depends only on the target, so its inputs are the target's name.</para>
/// </remarks>
public sealed class StandardPlatformModule(FletBuildTarget target) : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.platform";

    /// <summary>The native module through which a web build reads the browser's form factor.</summary>
    public const string WebHostModule = "webplatform";

    /// <summary>The target this module answers for.</summary>
    public FletBuildTarget Target { get; } = target;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module for <paramref name="target"/>.</summary>
    public static string TextFor(FletBuildTarget target)
    {
        string form = target == FletBuildTarget.Web ? "return host.form();" : "return \"desktop\";";
        string include = target == FletBuildTarget.Web ? $"include {WebHostModule} as host;\n\n" : "";
        return include + $$"""
            /// The target this build of the program runs on: "native" (the virtual machine, typed IL, frog build --lib)
            /// or "web" (frog build --target web).
            export fun target(): String { return "{{target.Name()}}"; }

            /// Whether this build runs natively.
            export fun isNative(): Bool { return {{(target == FletBuildTarget.Native ? "true" : "false")}}; }

            /// Whether this build runs in a browser.
            export fun isWeb(): Bool { return {{(target == FletBuildTarget.Web ? "true" : "false")}}; }

            /// The device's form: "desktop" or "mobile". Native builds run on desktops; a web build asks the browser
            /// once, when the program starts (a coarse pointer that cannot hover is mobile).
            export fun form(): String { {{form}} }

            /// Whether the device is a phone or a tablet.
            export fun isMobile(): Bool { return form() == "mobile"; }

            /// Whether the device is a desktop or a laptop.
            export fun isDesktop(): Bool { return form() == "desktop"; }

            """;
    }

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], "std.platform:" + Target.Name());

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}
