using System.Runtime.CompilerServices;

// The collection tests check runtime invariants (tombstone bounds, zero-byte operations) on the internal
// collection types directly, which no public API exposes.
[assembly: InternalsVisibleTo("Froglet.Tests")]
