namespace Froglet.Compilation.Il;

/// <summary>Controls optional instruction-budget instrumentation in generated IL.</summary>
public enum FletIlBudgetMode
{
    /// <summary>Emits no budget storage, entry wrapper, or runtime checks.</summary>
    Off,

    /// <summary>Checks function entries and taken loop back edges with low overhead.</summary>
    Safe,

    /// <summary>Counts every reachable Froglet bytecode instruction in basic-block batches.</summary>
    Exact
}
