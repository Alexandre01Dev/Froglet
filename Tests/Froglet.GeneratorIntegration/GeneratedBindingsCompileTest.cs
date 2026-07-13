using Froglet.GeneratorIntegration.Generated;
using Froglet.Runtime;

namespace Froglet.GeneratorIntegration;

public static class GeneratedBindingsCompileTest
{
    public static FletValue ReadInventoryValues(InventoryFlet inventory) => inventory.Values;

    public static void VerifyGeneratedApi(IFletRuntimeExports runtime)
    {
        PlayerFlet player = runtime.GetPlayer();
        long health = player.Health;
        player.Health = health;
        FletInvocationResult<long> damage = player.Damage(1);
        FletExecutionResult move = player.Move(1.0, 2.0);
        string title = runtime.GetGameTitle();

        _ = damage;
        _ = move;
        _ = title;
    }
}
