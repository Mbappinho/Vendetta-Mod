using System;
using System.IO;
using System.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Xunit;
using Xunit.Abstractions;

namespace Vendetta.Adapter.Gta6.Tests;

/// <summary>The in-game test (test.on) played on the fake plugin, whose peds answer orders as in the game.</summary>
public class InGameTestTests : IDisposable
{
    private readonly string _mod = Path.Combine(Path.GetTempPath(), "vendetta-ingame-" + Guid.NewGuid().ToString("N"));
    private readonly ITestOutputHelper _output;

    public InGameTestTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_mod);
    }

    public void Dispose()
    {
        if (Directory.Exists(_mod))
        {
            Directory.Delete(_mod, recursive: true);
        }
    }

    [Fact]
    public void Takes_the_flag_once()
    {
        var host = new ScriptedHost();
        Assert.False(InGameTest.TakeFlag(_mod, host));

        File.WriteAllText(Path.Combine(_mod, InGameTest.FlagFileName), string.Empty);
        Assert.True(InGameTest.TakeFlag(_mod, host));
        Assert.False(File.Exists(Path.Combine(_mod, InGameTest.FlagFileName)));
        Assert.True(File.Exists(Path.Combine(_mod, InGameTest.DoneFileName)));
        Assert.False(InGameTest.TakeFlag(_mod, host));
    }

    [Fact]
    public void Reads_then_stop_in_the_flag()
    {
        var host = new ScriptedHost();
        File.WriteAllText(Path.Combine(_mod, InGameTest.FlagFileName), "Vendetta: in-game test\nthen: stop\n");
        Assert.True(InGameTest.TakeFlag(_mod, host, out bool stopAfter));
        Assert.True(stopAfter);

        File.WriteAllText(Path.Combine(_mod, InGameTest.FlagFileName), "Vendetta: in-game test\n");
        Assert.True(InGameTest.TakeFlag(_mod, host, out stopAfter));
        Assert.False(stopAfter);
    }

    [Fact]
    public void Plays_birth_return_kill_and_save_with_the_player_invincible()
    {
        var host = new ScriptedHost { ReactToOrders = true };
        var test = new InGameTest(host, TestData.Folder, _mod);
        bool wasInvincible = false;
        for (int i = 0; i < 4000 && !test.Finished; i++)
        {
            Step(host, i);
            test.Tick();
            wasInvincible |= host.PlayerInvincible;
        }

        _output.WriteLine(test.Report());
        Assert.True(test.Finished);
        Assert.Equal(0, test.Failures);
        Assert.Equal(14, test.Steps.Count);
        Assert.True(wasInvincible);
        Assert.False(host.PlayerInvincible);
        Assert.Single(host.Of(CommandKind.SpawnAmbient));
        Assert.Contains(host.Logs, l => l.StartsWith("[test] rival created: ", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(_mod, InGameTest.SaveFolderName, InGameTest.Slot + ".vendetta.json")));
        Assert.Contains("14/14 étapes OK", test.Report());

        // The rival talked in the game's subtitles, in French, "Name: line".
        Assert.NotEmpty(host.Subtitles);
        Assert.All(host.Subtitles, l => Assert.Contains(": ", l));

        // The rival came back as the very ped he was born from, filmed at his birth and at his return,
        // and never fled spuriously after Bring.
        long enemy = host.Of(CommandKind.Keep).Single().Ped;
        Assert.Contains(host.Of(CommandKind.Hide), c => c.Ped == enemy);
        int bringIndex = host.Commands.FindIndex(c => c.Kind == CommandKind.Bring && c.Ped == enemy);
        Assert.True(bringIndex >= 0);
        Assert.DoesNotContain(host.Commands.Skip(bringIndex + 1), c => c.Kind == CommandKind.Flee && c.Ped == enemy);
        Assert.Equal(2, host.Of(CommandKind.Film).Count());
        Assert.Empty(host.Kept);
    }

    [Fact]
    public void Waits_for_the_player_to_be_in_control()
    {
        var host = new ScriptedHost { ReactToOrders = true, Flags = PlayerFlags.HasDate | PlayerFlags.Loading };
        var test = new InGameTest(host, TestData.Folder, _mod);
        for (int i = 0; i < 40; i++)
        {
            Step(host, i);
            test.Tick();
        }

        Assert.Empty(host.Of(CommandKind.SetInvincible));
        Assert.Empty(test.Steps);
    }

    [Fact]
    public void Stops_when_the_player_cannot_be_made_invincible()
    {
        var host = new RefusingHost(new ScriptedHost { ReactToOrders = true });
        var test = new InGameTest(host, TestData.Folder, _mod);
        for (int i = 0; i < 100 && !test.Finished; i++)
        {
            Step(host.Inner, i);
            test.Tick();
        }

        Assert.True(test.Finished);
        Assert.Equal(1, test.Failures);
        Assert.Empty(host.Inner.Of(CommandKind.SpawnAmbient));
        Assert.Contains("ÉCHEC  rendre le perso invincible", test.Report());
    }

    [Fact]
    public void Leaves_the_players_saves_alone()
    {
        string saves = Path.Combine(_mod, "saves");
        Directory.CreateDirectory(saves);
        File.WriteAllText(Path.Combine(saves, "SARC0015.vendetta.json"), "mine");
        var host = new ScriptedHost { ReactToOrders = true };
        var test = new InGameTest(host, TestData.Folder, _mod);
        for (int i = 0; i < 4000 && !test.Finished; i++)
        {
            Step(host, i);
            test.Tick();
        }

        Assert.Equal("mine", File.ReadAllText(Path.Combine(saves, "SARC0015.vendetta.json")));
        Assert.Single(Directory.GetFiles(saves));
    }

    /// <summary>Half a second of play; a game minute every other step.</summary>
    private static void Step(ScriptedHost host, int i)
    {
        host.Advance(500);
        if (i % 2 == 0)
        {
            host.Minute++;
            if (host.Minute >= 60)
            {
                host.Minute = 0;
                host.Hour = (host.Hour + 1) % 24;
            }
        }
    }

    /// <summary>A plugin without the invincibility native.</summary>
    private sealed class RefusingHost : IGta6Host
    {
        public RefusingHost(ScriptedHost inner)
        {
            Inner = inner;
        }

        public ScriptedHost Inner { get; }

        public bool ShouldStop => Inner.ShouldStop;

        public WorldSnapshot? ReadSnapshot() => Inner.ReadSnapshot();

        public HostResult Send(HostCommand command, int timeoutMilliseconds) =>
            command.Kind == CommandKind.SetInvincible ? HostResult.Of(HostStatus.Unsupported) : Inner.Send(command, timeoutMilliseconds);

        public void Log(string message) => Inner.Log(message);

        public void Notify(string message, int durationMilliseconds) => Inner.Notify(message, durationMilliseconds);

        public void Subtitle(string line, int durationMilliseconds) => Inner.Subtitle(line, durationMilliseconds);
    }
}
