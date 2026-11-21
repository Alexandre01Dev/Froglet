using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Examples/Froglet/actors: a game room actor under a supervisor, then the same room fed by a debounced stream.
/// Both print a transcript that a test clock makes exact; typed IL leaves them on the VM.
/// </summary>
public sealed class ActorExampleTests
{
    private const string SupervisedTranscript = """
        supervisor: Started(lobby)
          room: ana joins at (0, 0)
          room: bo joins at (0, 0)
          room: ana moves to (2, 1)
          room: bo moves to (0, 3)
        look: ana at (2, 1), bo at (0, 3); 2 moves
        -- a glitch crashes the room
        supervisor: Restarted(lobby, Error(RoomGlitch): the physics step diverged)
          room: ignores a move from bo, who is not here
        look: empty, 0 moves
        restarts: 1
        -- the players come back
          room: ana joins at (0, 0)
          room: bo joins at (0, 0)
          room: bo moves to (1, 1)
          room: ana leaves
        look: bo at (1, 1); 1 moves
        supervisor: Stopped(lobby)
        closed

        """;

    private const string DebouncedTranscript = """
          room: ana joins at (0, 0)
        client: ana at (1, 0)
        client: ana at (2, 0)
        client: ana at (3, 0)
        client: ana at (4, 0)
          room: ana moves to (4, 0)
        client: ana at (4, 1)
        client: ana at (4, 2)
        client: ana at (4, 3)
          room: ana moves to (4, 3)
        look: ana at (4, 3); 2 moves
        closed

        """;

    [Fact]
    public void TheSupervisedRoomRestartsAfterItsGlitchAndKeepsServing()
    {
        string path = ExamplePath("supervised_room.flet");
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(File.ReadAllText(path), SupervisedTranscript, path);
    }

    [Fact]
    public void TheSupervisedRoomPrintsTheSameTranscriptOnTheRealClock()
    {
        string path = ExamplePath("supervised_room.flet");
        Assert.Equal(SupervisedTranscript.ReplaceLineEndings("\n"),
            AsyncLibraryTestKit.Run(File.ReadAllText(path), FletClock.System, path));
    }

    [Fact]
    public void TheDebouncedRoomOnlySeesWhereEachDragEnds()
    {
        string path = ExamplePath("debounced_room.flet");
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(File.ReadAllText(path), DebouncedTranscript, path);
    }

    private static string ExamplePath(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "actors", fileName);
        Assert.True(File.Exists(path), $"Example file was not copied to the test output: {path}");
        return path;
    }
}
