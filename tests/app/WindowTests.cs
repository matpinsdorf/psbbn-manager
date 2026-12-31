using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PsbbnManager.Tests;

public class WindowTests : TestBase
{
    static byte[] Iso(int mb, bool dvd)
    {
        var b = new byte[mb << 20];
        "CD001"u8.CopyTo(b.AsSpan(32769));
        if (dvd) "NSR02"u8.CopyTo(b.AsSpan(18 * 2048 + 1));
        return b;
    }

    List<Game> Queue => [.. Find<ListBox>("QueueList").Items.Cast<Game>()];
    List<Game> OnPs2 => [.. Find<ListBox>("GamesList").Items.Cast<Game>()];
    Button Action => Find<Button>("ActionButton");
    static readonly System.Net.IPAddress ps2 = System.Net.IPAddress.Parse("192.168.0.77");
    bool IsWaiting => Find<Panel>("Waiting").IsVisible;

    /// <summary>Opens the window with the PS2 already on, and waits for the list of games.</summary>
    async Task OpenConnected()
    {
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(ps2);
        Open();
        await Until(() => !IsWaiting && OnPs2.Count == 2 && Idle);
    }

    async Task OpenWithGames()
    {
        var track = MakeFile("Race (Japan).bin", new byte[2352 * 100]);
        var cue = MakeFile("Race (Japan).cue", "FILE \"Race (Japan).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n"u8.ToArray());
        await OpenConnected();
        Window.AddGames([MakeFile("Ação & Cia's [v1.0].iso", Iso(2, true)), MakeFile("Small Game (USA).iso", Iso(1, false)), cue]);
        Assert.Equal(new FileInfo(track).Length, Queue[2].Bytes);
    }

    [AvaloniaFact]
    public async Task TestShowsStagesAndGames()
    {
        await OpenConnected();
        Screenshot("1-start");
        Click("TestButton");
        await Until(() => Find<ProgressBar>("Bar").Value is > 0 and < 1000);
        Assert.Equal("Games on the PS2 (2)", Text("GamesTitle"));
        await Until(() => Idle);
        Assert.Equal("Good connection to the PS2", Text("Stage"));
        Assert.Equal(["Maze (Japan)", "Street Football (Europe)"], OnPs2.Select(g => g.Name));
    }

    [AvaloniaFact]
    public async Task FindsThePs2AndShowsItsGamesByItself()
    {
        var on = false;
        Finder.Find = (_, _) => Task.FromResult(on ? ps2 : null);
        Behave("slow");
        Open();
        await Task.Delay(500);
        Assert.True(IsWaiting);
        Assert.Equal("Waiting for the PS2", Text("WaitingTitle"));
        var spinner = Window.GetVisualDescendants().OfType<Spinner>().Single(s => s.IsEffectivelyVisible);
        var angle = spinner.StartAngle;
        await Until(() => spinner.StartAngle != angle);
        Assert.NotNull(spinner.Stroke);
        Assert.False(Find<Button>("TestButton").IsEffectivelyEnabled);
        Assert.False(Find<TextBox>("Address").IsEffectivelyVisible);
        Screenshot("10-waiting");

        on = true;
        await Until(() => !IsWaiting);
        Assert.Equal("PS2 connected", Text("Ps2Status"));
        await Until(() => Text("LoadingText") == "Connecting to the PS2");
        Assert.True(Find<StackPanel>("LoadingGames").IsVisible);
        Screenshot("11-loading");
        await Until(() => OnPs2.Count == 2 && Idle);
        Assert.False(Find<StackPanel>("LoadingGames").IsVisible);
        Assert.Equal("192.168.0.77", Find<TextBox>("Address").Text);
        Assert.Equal("Ready to start", Text("Stage"));
        await Until(() => OnPs2.All(g => g.Cover is not null));
        Assert.False(Find<StackPanel>("Browsing").IsVisible);
        await Task.Delay(200);
        Screenshot("8-found");
        Assert.Single(Find<TextBox>("Log").Text!.Split('\n'), l => l.EndsWith("list 192.168.0.77"));
    }

    [AvaloniaFact]
    public async Task ListThatFailsDoesNotRepeat()
    {
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(ps2);
        Behave("no-list");
        Open();
        await Until(() => Text("Stage") == "It did not work");
        await Task.Delay(1500);
        Assert.Single(Find<TextBox>("Log").Text!.Split('\n'), l => l.EndsWith("list 192.168.0.77"));
        Assert.Equal("Could not open the games partition.", Text("Detail"));
    }

    [AvaloniaFact]
    public async Task InstallingDoesNotWaitForTheCovers()
    {
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(ps2);
        await OpenWithGames();
        Behave("slow-covers");
        Click("ListButton");
        await Until(() => Text("BrowsingText") == "Loading the covers");
        Screenshot("9-covers");
        Click("ActionButton");
        Assert.False(Action.IsEnabled);
        await Until(() => Queue[0].Status.EndsWith('%'));
        Click("ActionButton");
        await Until(() => Idle);
        Assert.Equal(GameState.Paused, Queue[0].State);
        Assert.Equal(["Maze (Japan)", "Street Football (Europe)"], OnPs2.Select(g => g.Name));
    }

    [AvaloniaFact]
    public async Task ClosingWhileReadingTheGamesLetsGoFirst()
    {
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(ps2);
        Behave("slow-covers");
        Open();
        await Until(() => Text("BrowsingText") == "Loading the covers");
        var closed = false;
        Window.Closed += (_, _) => closed = true;
        Window.Close();
        Assert.False(closed);
        await Until(() => closed);
        Assert.Contains("Disconnected.", Find<TextBox>("Log").Text);
    }

    [AvaloniaFact]
    public async Task LongWaitShowsACounter()
    {
        await OpenConnected();
        Behave("slow");
        Click("TestButton");
        await Until(() => Text("Detail").StartsWith("Working for"));
        await Until(() => Idle);
    }

    [AvaloniaFact]
    public async Task WhenThePs2GoesAwayWaitsForItAgain()
    {
        await OpenConnected();
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(null);
        Behave("no-server");
        Click("TestButton");
        await Until(() => Idle && Text("Stage") == "It did not work");
        Assert.Contains("RiptOPL", Text("Detail"));
        Assert.False(IsWaiting);        // one silence is not enough
        await Until(() => IsWaiting);
        Assert.Contains("It did not work\nNo connection.", Text("WaitingNote"));
        Screenshot("12-gone");
        Behave("fine");
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(ps2);
        await Until(() => !IsWaiting);
    }

    [AvaloniaFact]
    public async Task TypedAddressConnectsWithoutTheSearch()
    {
        Open();
        Click("AdvancedButton");
        Assert.True(Find<TextBox>("Address").IsEffectivelyVisible);
        Find<TextBox>("Address").Text = "192.168.0.10:10809";
        Behave("no-list");
        Click("ConnectButton");
        Assert.Equal("Connecting to 192.168.0.10", Text("WaitingTitle"));
        await Until(() => Idle);
        Assert.True(IsWaiting);
        Assert.Equal("It did not work\nCould not open the games partition.", Text("WaitingNote"));
        Screenshot("13-advanced");

        Behave("fine");
        Click("ConnectButton");
        await Until(() => !IsWaiting);
        await Until(() => Idle);
        Assert.Equal(2, OnPs2.Count);
        await Task.Delay(2500);         // the search does not see it, and that is fine
        Assert.False(IsWaiting);
        Assert.Equal("PS2 connected", Text("Ps2Status"));
    }

    [AvaloniaFact]
    public void QueueCanBePreparedWithoutThePs2()
    {
        Open();
        Click("AdvancedButton");
        Click("OfflineButton");
        Assert.False(IsWaiting);
        Window.AddGames([MakeFile("Game.iso", Iso(1, true))]);
        Assert.Equal("The games show up here when the PS2 connects.", Text("GamesEmpty"));
        Screenshot("14-offline");
        Click("ActionButton");
        Assert.True(IsWaiting);
        Assert.True(Idle);
    }

    [AvaloniaTheory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("192.168.0")]
    public void WrongAddressDoesNotStart(string ip)
    {
        Open();
        Click("AdvancedButton");
        Find<TextBox>("Address").Text = ip;
        Click("ConnectButton");
        Assert.True(Find<Panel>("Confirm").IsVisible);
        Assert.True(Idle);
    }

    [AvaloniaFact]
    public async Task CopyPausesResumesAndFinishes()
    {
        await OpenWithGames();
        Assert.Equal(["PS2 DVD", "PS2 CD", "PS1"], Queue.Select(g => g.Kind));
        Click("ActionButton");
        await Until(() => Queue[0].Status is "40%" or "45%" or "50%");
        Assert.Matches(@"MB of 1\.00 GB    0\.7 MB/s    \d+ min left    After this one: 2", Text("Detail"));
        Screenshot("2-copying");
        Click("ActionButton");
        await Until(() => Idle);
        Assert.Equal(GameState.Paused, Queue[0].State);
        Assert.Equal("Resume", Action.Content);

        // Closing and opening again remembers the pause.
        Window.Close();
        await OpenConnected();
        Assert.Equal("Paused", Queue[0].Status);
        Assert.Equal("Resume", Action.Content);
        Assert.Equal("PS2 CD", Queue[1].Kind);

        Click("ActionButton");
        await Until(() => Idle, 30);
        Assert.Equal("3 games installed", Text("Stage"));
        Assert.All(Queue, g => Assert.Equal(GameState.Done, g.State));
    }

    [AvaloniaFact]
    public async Task DropAsksForRepairAndContinues()
    {
        await OpenWithGames();
        Behave("drop");
        Click("ActionButton");
        await Until(() => Idle);
        Assert.Equal("Repair and resume", Action.Content);
        Assert.DoesNotContain("ps2-nbd.sh", Text("Detail"));
        Click("ActionButton");
        await Until(() => Idle && Queue.All(g => g.Finished), 30);
        Assert.Equal("Install", Action.Content);
    }

    [AvaloniaFact]
    public async Task ClosingHalfwayPausesFirst()
    {
        await OpenWithGames();
        Click("ActionButton");
        await Until(() => Queue[0].Status.EndsWith('%'));
        var closed = false;
        Window.Closed += (_, _) => closed = true;
        Window.Close();
        Assert.False(closed);
        await Until(() => closed);
        Assert.True(Settings.Read().Paused);
    }

    [AvaloniaFact]
    public void WholeFolderSkipsDataTracks()
    {
        MakeFile("Game.cue", "FILE \"Game.iso\" BINARY\n  TRACK 01 MODE2/2352\n"u8.ToArray());
        MakeFile("Game.iso", new byte[4704]);
        MakeFile("Other.iso", Iso(1, true));
        MakeFile("readme.txt", []);
        Open();
        Window.AddGames([Path.Combine(Folder, "pc")]);
        Assert.Equal(["Game:PS1", "Other:PS2 DVD"], Queue.Select(g => $"{g.Name}:{g.Kind}"));
    }

    [AvaloniaFact]
    public async Task OriginalInstallerTalksThroughTheBridge()
    {
        Open();
        Find<RadioButton>("NavDrive").IsChecked = true;
        Screenshot("3-drive");
        Window.ForTests_OpenInstaller();
        var answers = Find<WrapPanel>("TerminalAnswers");
        await Until(() => answers.Children.Count == 2);
        Assert.Equal("40%", Text("TerminalPercent"));
        Screenshot("4-terminal");
        Click((Button)answers.Children[0]);
        await Until(() => Idle);
        Assert.Contains("Answer: y", Window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines?.Text));
    }

    [AvaloniaTheory]
    [InlineData("en", "ERASE")]
    [InlineData("pt", "APAGAR")]
    public void ErasingTheDriveNeedsAWord(string language, string word)
    {
        new Settings { Language = language }.Save();
        Open();
        Window.ForTests_AskToErase();
        var yes = Find<Button>("ConfirmYes");
        Assert.False(yes.IsEnabled);
        Type(word.ToLowerInvariant());
        Assert.False(yes.IsEnabled);
        Type(word);
        Assert.True(yes.IsEnabled);
        Assert.Contains(word, Text("ConfirmText"));
        Screenshot("5-erase-" + language);
        Click("ConfirmNo");
        Assert.False(Find<Panel>("Confirm").IsVisible);

        void Type(string text)
        {
            Find<TextBox>("ConfirmWord").Text = text;
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void NothingStaysInEnglish()
    {
        new Settings { Language = "pt" }.Save();
        Open();
        var english = LanguageTests.Read("pt").App.Where(w => w.Key != w.Value).Select(w => w.Key).ToHashSet();
        var shown = Window.GetLogicalDescendants().OfType<Control>()
            .SelectMany(c => new[] { (c as TextBlock)?.Text, (c as ContentControl)?.Content as string, ToolTip.GetTip(c) as string }).OfType<string>().ToList();
        Assert.Contains("Instalar PSBBN e HOSDMenu", shown);
        Assert.Contains("Testar conexão", shown);
        Assert.Contains("Esperando o PS2", shown);
        Click("AdvancedButton");
        Screenshot("15-waiting-pt");
        Assert.Equal([], shown.Intersect(english));
        Window.ForTests_AskToErase();
        Assert.Equal("Instalar PSBBN e HOSDMenu: apagar o disco?", Text("ConfirmTitle"));
    }

    [AvaloniaFact]
    public async Task LanguageChangesWithoutLosingAnything()
    {
        await OpenWithGames();
        Click("TestButton");
        await Until(() => Idle);
        Assert.Equal("Install", Action.Content);
        Find<ComboBox>("LanguageBox").SelectedItem = Lang.All.Single(l => l.Code == "pt");
        Window = Window.Successor!;
        Assert.Equal("Instalar", Action.Content);
        Assert.Equal("Jogos no PS2 (2)", Text("GamesTitle"));
        Assert.Equal("Fila (3)", Text("QueueTitle"));
        Assert.Equal(["PS2 DVD", "PS2 CD", "PS1"], Queue.Select(g => g.Kind));
        Assert.Contains("Reliable reads", Find<TextBox>("Log").Text);
        Screenshot("6-portuguese");

        // The engine speaks English; what shows up is in Portuguese.
        Click("ActionButton");
        await Until(() => Text("Stage") == "Copiando Ação & Cia's [v1.0].iso");
        await Until(() => Text("Detail").Contains("1,00 GB    0,7 MB/s    Falta"));
        Screenshot("7-portuguese-copying");
        Assert.False(Find<ComboBox>("LanguageBox").IsEnabled);
        Click("ActionButton");
        await Until(() => Idle);
        Assert.Equal("Pausado", Queue[0].Status);
        Behave("drop");
        Click("ActionButton");
        await Until(() => Idle);
        Assert.StartsWith("Falha de leitura ou gravação (Input/output error). A conexão com o PS2 pode ter caído.", Text("Detail"));

        // And it is remembered.
        Window.Close();
        await OpenConnected();
        Assert.Equal("Reparar e retomar", Action.Content);
        Find<ComboBox>("LanguageBox").SelectedIndex = 0;
        Window = Window.Successor!;
        Assert.Equal("Repair and resume", Action.Content);
    }
}
