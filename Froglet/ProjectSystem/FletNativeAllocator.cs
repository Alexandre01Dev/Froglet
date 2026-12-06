namespace Froglet.ProjectSystem;

/// <summary>
/// The allocator of a project's native (C) builds, from <c>allocator = auto|malloc|mimalloc</c> in <c>project.pad</c>
/// (Docs/MANIFEST.md §3, Docs/froglet/memory.md). <c>frog build --lib</c> and <c>frog run --native</c> read it;
/// <c>--malloc</c> and <c>FROGLET_MIMALLOC</c> override it (<see cref="Froglet.Compilation.C.FletCMimalloc.Choose"/>).
/// </summary>
public enum FletNativeAllocator
{
    /// <summary>
    /// The default: mimalloc for a native executable built for Windows, where it is faster; the C library's malloc for
    /// a library (<c>--lib</c>, which a host loads and budgets) and on every other system, where it is smaller at rest.
    /// </summary>
    Auto,

    /// <summary>The C library's malloc.</summary>
    Malloc,

    /// <summary>mimalloc (ThirdParty/mimalloc), one heap per world.</summary>
    Mimalloc
}
