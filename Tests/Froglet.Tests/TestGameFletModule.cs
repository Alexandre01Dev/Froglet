using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Tests;

internal static class TestFletEventNames
{
    public const string GameStart = "game.start";
    public const string GameUpdate = "game.update";
    public const string GameFixedUpdate = "game.fixedUpdate";
}

internal sealed class TestGameFletModule : IFletModule
{
    public FletModuleInfo Info { get; } = new("testGame", new Version(1, 0, 0), FletApiVersion.V1);

    public void Register(FletModuleBuilder module)
    {
        module.NativeEvent(
            TestFletEventNames.GameStart,
            new FletNativeEventInterface("Starts the test game.", []));
        module.NativeEvent(
            TestFletEventNames.GameUpdate,
            new FletNativeEventInterface(
                "Updates the test game.",
                [new FletNativeParameterInfo("dt", FletTypeFacts.Float)],
                isRealTime: true,
                mayAllocate: false));
        module.NativeEvent(
            TestFletEventNames.GameFixedUpdate,
            new FletNativeEventInterface(
                "Runs a fixed test step.",
                [new FletNativeParameterInfo("step", FletTypeFacts.Float)],
                isRealTime: true,
                mayAllocate: false));
    }
}
