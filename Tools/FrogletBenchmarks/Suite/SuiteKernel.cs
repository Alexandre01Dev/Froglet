namespace FrogletBenchmarks.Suite;

/// <summary>
/// How a hand-written C counterpart was written. It decides how its ratio may be quoted, so every
/// counterpart states one and the report prints it beside the figure.
/// </summary>
internal enum CStyle
{
    /// <summary>
    /// The representation the Froglet program implies, kept in C: records as reference-counted heap cells,
    /// strings as fresh heap copies, captured variables in heap cells. It answers "what does this
    /// representation cost", not "what would a C programmer write".
    /// </summary>
    RuntimeShaped,

    /// <summary>What a C programmer writes for this program when left alone.</summary>
    Idiomatic,

    /// <summary>
    /// The same program after a C programmer noticed something it does not need — records that never
    /// escape, a slice nobody keeps, a string that is rebuilt identically — and removed it. The honest floor.
    /// </summary>
    Optimised
}

/// <summary>One hand-written C counterpart of a kernel.</summary>
/// <param name="Label">The row label in the report, for example "C by hand, heap strings".</param>
/// <param name="Style">How it was written.</param>
/// <param name="Source">The C translation unit; it defines <c>hand_written_kernel</c>.</param>
/// <param name="Description">One sentence on what it does differently from the other counterparts.</param>
internal sealed record HandWrittenC(string Label, CStyle Style, string Source, string Description);

/// <summary>
/// One kernel of the suite: a Froglet program and its counterparts, which must compute the same checksum.
/// </summary>
/// <param name="Name">The name passed to <c>--kernel</c>.</param>
/// <param name="Aspect">The part of the language it exercises, which groups the report.</param>
/// <param name="Description">What the kernel does, in one or two sentences.</param>
/// <param name="FrogletSource">
/// The Froglet program. It reads the module global <c>iterationCount</c>, defines
/// <c>fun kernel(iterations: Int): Int</c> (or <c>: Float</c>) and stores its result in the global
/// <c>checksum</c>.
/// </param>
/// <param name="FrogletLocation">Where the source lives in the repository, for the report's link.</param>
/// <param name="CSharp">The C# counterpart; it returns the checksum (a Float kernel's bit pattern).</param>
/// <param name="CSharpDescription">What the C# counterpart is, and why it is the faithful one.</param>
/// <param name="HandWritten">The hand-written C counterparts, in the order the report lists them.</param>
/// <param name="SuiteIterations">The iteration count a suite run uses before <c>--scale</c>.</param>
/// <param name="ResultKind">Whether the kernel returns an <c>Int</c> or a <c>Float</c>.</param>
internal sealed record SuiteKernel(
    string Name,
    string Aspect,
    string Description,
    string FrogletSource,
    string FrogletLocation,
    Func<int, long> CSharp,
    string CSharpDescription,
    IReadOnlyList<HandWrittenC> HandWritten,
    int SuiteIterations,
    KernelResultKind ResultKind = KernelResultKind.Int)
{
    /// <summary>
    /// The reference C counterpart that "vs C" is computed against: the optimised one when there is one,
    /// since that is the floor, then the idiomatic one, then the runtime-shaped one.
    /// </summary>
    internal HandWrittenC? ReferenceC =>
        HandWritten.FirstOrDefault(c => c.Style == CStyle.Optimised)
        ?? HandWritten.FirstOrDefault(c => c.Style == CStyle.Idiomatic)
        ?? HandWritten.FirstOrDefault();

    /// <summary>
    /// The Rust counterpart (<c>name.rs</c>), a module defining <c>pub fn kernel(iterations: i64) -&gt; i64</c>, or
    /// null. It is built twice, with overflow checks on and off.
    /// </summary>
    internal string? Rust { get; init; }

    /// <summary>
    /// The C++ standard-library counterpart (<c>name.cpp</c>), defining <c>int64_t bench_kernel(int64_t)</c>, or
    /// null. Only the collection and object kernels have one: what it measures is the standard library's containers.
    /// </summary>
    internal string? Cpp { get; init; }

    /// <summary>A checksum as the report prints it: the integer, or the Float its bits stand for.</summary>
    internal string FormatChecksum(long checksum) => ResultKind == KernelResultKind.Float
        ? $"{BitConverter.Int64BitsToDouble(checksum).ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
          $"(bits 0x{checksum:X16})"
        : checksum.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
