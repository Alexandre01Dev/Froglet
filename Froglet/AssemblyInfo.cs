using System.Runtime.CompilerServices;

// The collection tests check runtime invariants (tombstone bounds, zero-byte operations) on the internal
// collection types directly, which no public API exposes.
[assembly: InternalsVisibleTo("Froglet.Tests")]

// The structure benchmark measures the same internal types against the layouts they replaced.
[assembly: InternalsVisibleTo("FrogletBenchmarks")]

// The optional Fory XLang codec builds records, enums and lists of the running program, through the same
// internal value types the backends use; it is a separate assembly so that the language core does not carry it.
[assembly: InternalsVisibleTo("Froglet.Fory")]

// The JavaScript backend (Froglet.Js) lowers a module with the same typed lowering as the C backend
// (TypedBytecodeLowerer, FletCLibraryExports), so both builds of one source accept the same programs.
[assembly: InternalsVisibleTo("Froglet.Js")]

// frog.gpu (Froglet.Gpu) lit et écrit les listes passées à une fonction @gpu, et construit celle de GpuArray.toList,
// par les mêmes types internes que les backends (FletList, IFletObjectRuntime).
[assembly: InternalsVisibleTo("Froglet.Gpu")]
