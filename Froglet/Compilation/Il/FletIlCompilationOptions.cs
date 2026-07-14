namespace Froglet.Compilation.Il;

/// <summary>Configures dynamic IL generation for a Froglet function or module initializer.</summary>
public sealed class FletIlCompilationOptions
{
    /// <summary>Gets the uninstrumented default options.</summary>
    public static FletIlCompilationOptions Default { get; } = new();

    /// <summary>Gets the instruction-budget instrumentation strategy.</summary>
    public FletIlBudgetMode BudgetMode { get; init; } = FletIlBudgetMode.Off;

    /// <summary>Gets the maximum budgeted instruction count when instrumentation is enabled.</summary>
    public long? InstructionBudget { get; init; }

    internal void Validate()
    {
        if (BudgetMode == FletIlBudgetMode.Off)
        {
            if (InstructionBudget is not null)
                throw new ArgumentException("An IL instruction budget requires Safe or Exact budget mode.");
            return;
        }
        if (InstructionBudget is null or <= 0)
            throw new ArgumentException("Safe and Exact IL budget modes require a positive instruction budget.");
    }
}
