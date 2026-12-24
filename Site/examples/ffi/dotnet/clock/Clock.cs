public class Clock
{
    readonly List<Action<int>> kept = [];
    int now;

    /// <summary>Calls the function at each tick, for as long as the clock lives.</summary>
    public void OnTick(Action<int> action) => kept.Add(action);

    /// <summary>Waits a little before each tick.</summary>
    public async Task Run(int ticks)
    {
        for (int k = 0; k < ticks; k++)
        {
            await Task.Delay(10);
            now++;
            foreach (var action in kept) action(now);
        }
    }
}
