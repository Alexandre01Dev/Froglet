using Froglet.Hosting;
using Froglet.Runtime;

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
/// <c>"macos"</c>, <c>"linux"</c>, <c>"android"</c>, <c>"ios"</c>). <c>form()</c> is what the root says in
/// <c>data-form-factor</c>: <c>"mobile"</c>, <c>"tablet"</c> or <c>"desktop"</c>. A web build asks the browser when the
/// program starts (a coarse pointer without hover is a phone, or a tablet when the screen's shorter side is at least 600
/// CSS pixels), through the JavaScript backend's <c>webplatform.form</c> native, which only a web build's host
/// registers. A native build asks <c>nativeplatform.name</c> and <c>nativeplatform.form</c>
/// (<see cref="NativePlatformModule"/>): a library built with <c>frog build --lib</c> and attached to a page reads the
/// page root's <c>data-platform</c> and <c>data-form-factor</c>, which its host sets from the device it runs on (a phone
/// says android and mobile), so that std.platform and the page agree; without a page, and on the virtual machine, the
/// operating system the code was built for and <c>"desktop"</c>.
/// </para>
/// <para>Its text depends only on the target, so that is its input.</para>
/// </remarks>
public sealed class StandardPlatformModule(FletBuildTarget target) : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.platform";

    /// <summary>The native module through which a web build reads the browser's form factor.</summary>
    public const string WebHostModule = "webplatform";

    /// <summary>The native module through which a native build reads the platform and the form (<see cref="NativePlatformModule"/>).</summary>
    public const string NativeHostModule = "nativeplatform";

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
        bool web = target == FletBuildTarget.Web;
        string name = web ? "return \"web\";" : "return host.name();";
        string include = $"include {(web ? WebHostModule : NativeHostModule)} as host;\n\n";
        return include + $$"""
            /// The target this build of the program runs on: "native" (the virtual machine, typed IL, frog build --lib)
            /// or "web" (frog build --target web).
            export fun target(): String { return "{{target.Name()}}"; }

            /// Whether this build runs natively.
            export fun isNative(): Bool { return {{(target == FletBuildTarget.Native ? "true" : "false")}}; }

            /// Whether this build runs in a browser.
            export fun isWeb(): Bool { return {{(target == FletBuildTarget.Web ? "true" : "false")}}; }

            /// The platform, as the page's root says it in data-platform: "web" in a browser; natively the operating
            /// system ("windows", "macos", "linux", "android", "ios"), the page's host's when a page is attached.
            export fun name(): String { {{name}} }

            /// The device's form, as the page's root says it in data-form-factor: "mobile", "tablet" or "desktop".
            /// A web build asks the browser once, when the program starts (a coarse pointer that cannot hover is a
            /// phone, or a tablet when the screen's shorter side is at least 600 CSS pixels); a native build attached
            /// to a page asks its host, and answers "desktop" without one.
            export fun form(): String { return host.form(); }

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
        new([], "std.platform:2:" + Target.Name());

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}

/// <summary>
/// The natives a native build's <c>std.platform</c> asks: <c>nativeplatform.name()</c> and <c>nativeplatform.form()</c>.
/// A host building for <see cref="FletBuildTarget.Native"/> that offers <c>std</c> registers it by itself
/// (<see cref="FletHostBuilder.Build"/>).
/// </summary>
/// <remarks>
/// On the virtual machine there is no page: the operating system it runs on and <c>"desktop"</c>. The C backend has
/// its own implementation (FletCDom.cs, <c>froglet_platform_text</c>): when the library's host has attached a page it
/// reads the root's <c>data-platform</c> and <c>data-form-factor</c>, which LilyFrame's host sets from the device it
/// runs on; otherwise the operating system the C was compiled for and <c>"desktop"</c>.
/// </remarks>
public sealed class NativePlatformModule : IFletModule
{
    /// <inheritdoc />
    public FletModuleInfo Info { get; } =
        new(StandardPlatformModule.NativeHostModule, new Version(1, 0, 0), FletApiVersion.V1);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("name", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromString(StandardPlatformModule.NativeSystem())),
            realTimeSafe: true, mayAllocate: true,
            new FletNativeFunctionInterface(
                "The platform a native build runs on, as a page's data-platform says it.", FletTypeFacts.String, []));
        module.NativeFunction("form", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromString("desktop")),
            realTimeSafe: true, mayAllocate: true,
            new FletNativeFunctionInterface(
                "The device's form for a native build, as a page's data-form-factor says it.", FletTypeFacts.String, []));
    }
}
