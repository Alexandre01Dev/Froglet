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
/// like any call to a function returning a constant. <c>name()</c> is what a page's root says in
/// <c>data-platform</c>: <c>"web"</c> in a browser, natively the operating system the build is for (<c>"windows"</c>,
/// <c>"macos"</c>, <c>"linux"</c>, later <c>"android"</c> and <c>"ios"</c>; the machine that builds it today, since
/// native builds are for their own machine). <c>form()</c> is what the root says in <c>data-form-factor</c>:
/// <c>"mobile"</c>, <c>"tablet"</c> or <c>"desktop"</c>. A native build runs on a desktop today (FrogLight); a web build
/// asks the browser when the program starts (a coarse pointer without hover is a phone, or a tablet when the screen's
/// shorter side is at least 600 CSS pixels), through the JavaScript backend's <c>webplatform.form</c> native, which only a web
/// build's host registers.
/// </para>
/// <para>Its text depends only on the target and, natively, the operating system, so those are its inputs.</para>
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

    /// <summary>
    /// The operating system a native build is for, as <c>data-platform</c> names it: <c>windows</c>, <c>macos</c>,
    /// <c>linux</c>, <c>android</c>, <c>ios</c>, else <c>unknown</c>.
    /// </summary>
    public static string NativeSystem() =>
        OperatingSystem.IsWindows() ? "windows" :
        OperatingSystem.IsAndroid() ? "android" :
        OperatingSystem.IsIOS() ? "ios" :
        OperatingSystem.IsMacOS() ? "macos" :
        OperatingSystem.IsLinux() ? "linux" : "unknown";

    /// <summary>The platform's name for <paramref name="target"/>: <c>web</c>, or the native operating system.</summary>
    public static string PlatformName(FletBuildTarget target) => target == FletBuildTarget.Web ? "web" : NativeSystem();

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

            /// The platform, as the page's root says it in data-platform: "web" in a browser; natively the operating
            /// system ("windows", "macos", "linux", later "android" and "ios").
            export fun name(): String { return "{{PlatformName(target)}}"; }

            /// The device's form, as the page's root says it in data-form-factor: "mobile", "tablet" or "desktop".
            /// Native builds run on desktops; a web build asks the browser once, when the program starts (a coarse
            /// pointer that cannot hover is a phone, or a tablet when the screen's shorter side is at least 600 CSS
            /// pixels).
            export fun form(): String { {{form}} }

            /// Whether the device is a phone.
            export fun isMobile(): Bool { return form() == "mobile"; }

            /// Whether the device is a tablet.
            export fun isTablet(): Bool { return form() == "tablet"; }

            /// Whether the device is a desktop or a laptop.
            export fun isDesktop(): Bool { return form() == "desktop"; }

            """;
    }

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], "std.platform:" + Target.Name() + ":" + PlatformName(Target));

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}
