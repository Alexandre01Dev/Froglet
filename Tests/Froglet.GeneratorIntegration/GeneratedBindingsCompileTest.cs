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
        NumericBoxFlet numericBox = runtime.GetNumericBox();
        int signed = numericBox.Signed;
        uint unsigned = numericBox.Unsigned;
        FletInvocationResult<double> scaled = numericBox.Scale(2.5f);
        byte channel = runtime.GetChannel();
        CoordinatesFlet coordinates = runtime.GetCoordinates();
        double x = coordinates.X;
        StaticApiFlet staticApi = runtime.GetStaticApi();
        FletInvocationResult<long> instanceValue = staticApi.InstanceValue();
        StaticApiFletType staticApiType = runtime.GetStaticApiType();
        long visible = staticApiType.Visible;
        staticApiType.Visible = visible;
        CoordinatesFlet origin = staticApiType.Origin;
        staticApiType.Origin = origin;
        FletInvocationResult<long> next = staticApiType.Next();

        _ = damage;
        _ = move;
        _ = title;
        _ = signed;
        _ = unsigned;
        _ = scaled;
        _ = channel;
        _ = x;
        _ = instanceValue;
        _ = next;
        _ = origin;
    }
}
