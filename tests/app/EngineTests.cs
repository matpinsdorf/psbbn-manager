using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace PsbbnManager.Tests;

/// <summary>
/// The whole program: window, real engine and a pretend PS2 (tests/engine/fake-ps2.sh).
/// Only runs with PSBBN_FAKE_PS2=N, on a computer where the PSBBN Linux was already set up.
/// </summary>
public class EngineTests() : TestBase(fakeEngine: false)
{
    [AvaloniaFact]
    public async Task CopiesPausesAndResumesOnTheRealEngine()
    {
        var n = Environment.GetEnvironmentVariable("PSBBN_FAKE_PS2");
        Assert.SkipUnless(n is { Length: > 0 }, "set PSBBN_FAKE_PS2");
        var ps2 = new BackgroundProcess(Host.AsRoot(["bash", Host.ToLinux(Path.Combine(Setup.Repository(), "tests", "engine", "fake-ps2.sh"))!, n!]));
        try
        {
            var data = (await Line(ps2, "ready")).Split(' ');
            Host.ExtraEnvironment = [$"PSBBN_NBD_DEV={data[1]}", $"PSBBN_NBD_LABEL={data[2]}", $"PSBBN_NBD_PORT={data[3]}", $"PSBBN_TOOLKIT={data[4]}", "PSBBN_DETAILS=0"];
            var bytes = new byte[40 << 20];
            new Random(1).NextBytes(bytes);
            "CD001"u8.CopyTo(bytes.AsSpan(32769));
            "NSR02"u8.CopyTo(bytes.AsSpan(18 * 2048 + 1));
            var path = MakeFile("Race & Co (Brasil) - Edição.iso", bytes);

            // The pretend PS2 has the same server as RiptOPL: it must be found, and still be fine afterwards.
            Finder.Port = int.Parse(data[3]);
            Finder.Addresses = () => [System.Net.IPAddress.Parse("127.0.0.1")];
            Finder.Find = Finder.Search;
            Open();
            await Until(() => Text("Ps2Status") == "PS2 connected", 60);
            await Until(() => Idle && Text("GamesTitle") == "Games on the PS2 (1)", 60);
            Find<CheckBox>("ToCollection").IsChecked = false;
            Click("TestButton");
            await Until(() => Idle, 60);
            Assert.Equal("Good connection to the PS2", Text("Stage"));
            Assert.Equal("Games on the PS2 (1)", Text("GamesTitle"));

            Window.AddGames([path]);
            var game = Find<ListBox>("QueueList").Items.Cast<Game>().Single();
            Click("ActionButton");
            await Until(() => game.Status.EndsWith('%') && game.Status != "0%", 60);
            Click("ActionButton");
            await Until(() => Idle, 60);
            Assert.Equal(GameState.Paused, game.State);
            Click("ActionButton");
            await Until(() => Idle, 60);
            Assert.Equal("1 game installed", Text("Stage"));
            Assert.Equal("Games on the PS2 (2)", Text("GamesTitle"));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(Folder, "backups"), "index-*.gz"));

            ps2.Send($"compare {Host.ToLinux(path)}");
            Assert.Equal("same", await Line(ps2, ""));
        }
        finally
        {
            Host.ExtraEnvironment = [];
            ps2.CloseInput();
            for (var i = 0; i < 200 && !ps2.Ended; i++) { while (ps2.NextLine() is not null) { } await Task.Delay(50); }
        }
    }

    /// <summary>Creates a new Linux and sets it up, as on the first run. Downloads about 1 GB.</summary>
    [AvaloniaFact]
    public async Task SetsUpALinuxFromScratch()
    {
        Assert.SkipUnless(Host.Machine.EndsWith("-TEST", StringComparison.OrdinalIgnoreCase), "set PSBBN_MACHINE to a name ending in -TEST");
        Open();
        await Until(() => Find<Border>("SetupBanner").IsVisible, 60);
        Assert.False(Find<Button>("TestButton").IsEnabled);
        Click("SetupButton");
        await Until(() => !Idle);
        await Until(() => Idle, 3600);       // on an Intel Mac, Homebrew builds Lima from source
        Assert.Equal("All set", Text("Stage"));
        Assert.True(Find<Button>("TestButton").IsEnabled);
        Window.Close();
        Open();
        await Task.Delay(8000);
        Assert.False(Find<Border>("SetupBanner").IsVisible);
    }

    static async Task<string> Line(BackgroundProcess p, string start)
    {
        var all = "";
        for (var i = 0; i < 1200; i++)
        {
            while (p.NextLine() is { } l) { if (l.StartsWith(start)) return l; all += l + "\n"; }
            Assert.False(p.Ended, $"the pretend PS2 closed: {all}");
            await Task.Delay(50);
        }
        throw new TimeoutException($"waiting for \"{start}\": {all}");
    }
}
