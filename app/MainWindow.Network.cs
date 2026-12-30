using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static PsbbnManager.Lang;

namespace PsbbnManager;

/// <summary>Page "PS2 over the network": the queue of games and the actions on the drive inside the console.</summary>
partial class MainWindow
{
    readonly ObservableCollection<Game> queue = [], games = [];

    List<Game> running = [];      // games of the queue that this run is copying
    Game? current;
    bool repairFirst;             // the last copy dropped: repair before resuming
    bool paused, pausing, canPause;
    bool completing;              // downloading artwork and filling the Game Collection
    bool mustComplete;            // it stopped at that part: the games are already there
    bool needsRepair;
    int failures;
    string lastError = "";
    DateTime stageSince;
    bool noProgress;

    static string QueueFile => Path.Combine(Host.Data, "queue.txt");
    static string PauseFile => Path.Combine(Host.Data, "pause");

    [GeneratedRegex(@"^\d{1,3}(\.\d{1,3}){3}$")] private static partial Regex Ipv4();
    [GeneratedRegex(@"^@@ (\w+) ?(.*)$")] private static partial Regex EventLine();
    [GeneratedRegex(@"\[ERROR\]\s*(.+)$")] private static partial Regex ErrorLine();
    [GeneratedRegex(@"\s*Run( first)?: \S+ repair IP$")] private static partial Regex RepairHint();
    [GeneratedRegex("""^\s*FILE\s+"?(.+?)"?\s+\w+\s*$""", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex CueFile();

    void StartNetworkPage()
    {
        QueueList.ItemsSource = queue;
        GamesList.ItemsSource = games;
        QueueEmpty.Text = T("Drag your games here, or click Add games.") + "\nPS2: .iso, .zso    PS1: .cue";
        Address.Text = settings.Address;
        ToCollection.IsChecked = settings.GameCollection;
        Widescreen.IsChecked = settings.Widescreen;
        VirtualCards.IsChecked = settings.VirtualCards;

        foreach (var q in settings.Queue)
        {
            if (Enqueue(q.Path) is not { } g) continue;
            g.Folder = q.Folder;
            if (q.Paused) g.State = GameState.Paused;
        }
        paused = settings.Paused && queue.Count > 0;
        repairFirst = settings.RepairFirst && queue.Count > 0;
        if (paused) SetStage(T("There is a paused copy"), T("Start the NBD server on the PS2 and click Resume."), Palette.Yellow);

        TestButton.Click += (_, _) => { if (ReadAddress() is not null) { games.Clear(); Run("test", T("Good connection to the PS2"), T("The reads are reliable. You can click Complete games or Install.")); } };
        ListButton.Click += (_, _) => { if (ReadAddress() is not null) { games.Clear(); Run("list", T("List of games read")); } };
        CompleteButton.Click += (_, _) => CompleteGames();
        RepairButton.Click += (_, _) => { repairFirst = false; Run("repair", T("Drive checked, no errors")); };
        CleanButton.Click += (_, _) => Ask(T("Delete partial copies?"),
            T("Deletes from the PS2 what was already copied of paused or interrupted games. Complete games are not touched."), T("Delete"), () =>
            {
                paused = false;
                foreach (var g in queue.Where(g => g.State is GameState.Paused or GameState.Interrupted)) g.State = GameState.Waiting;
                Run("clean", T("Partial copies deleted"));
            });
        ActionButton.Click += (_, _) => OnAction();
        RemoveButton.Click += (_, _) =>
        {
            foreach (var g in QueueList.SelectedItems!.OfType<Game>().ToList()) queue.Remove(g);
            if (!queue.Any(g => g.State == GameState.Paused)) paused = false;
            UpdateButtons();
            SaveSettings();
        };
        AddButton.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("Choose the games"),
                AllowMultiple = true,
                FileTypeFilter = [new(T("PS2 and PS1 games")) { Patterns = ["*.iso", "*.zso", "*.cue", "*.ISO", "*.ZSO", "*.CUE"] }],
            });
            AddGames(files.Select(f => f.TryGetLocalPath()).OfType<string>());
        };

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles() is not { } dropped) return;
            NavNetwork.IsChecked = true;
            AddGames(dropped.Select(f => f.TryGetLocalPath()).OfType<string>());
        });
    }

    // -------------------------------------------------------------------- status

    void SetStage(string stage, string detail = " ", IBrush? color = null)
    {
        Stage.Text = stage;
        Stage.Foreground = color ?? Palette.Text;
        Detail.Text = detail;
        stageSince = DateTime.UtcNow;
        noProgress = string.IsNullOrWhiteSpace(detail);
    }

    // A stage without a percentage: the counter shows that the program is not stuck.
    void CountWait()
    {
        var s = (int)(DateTime.UtcNow - stageSince).TotalSeconds;
        if (s >= 2) Detail.Text = T("Working for {0} s.", s) + " " + (mode == Mode.Setup ? T("This only happens once.") : T("The PS2 answers slowly, it is normal to take a while."));
    }

    void UpdateButtons()
    {
        var idle = mode == Mode.Idle;
        foreach (var b in new Control[] { TestButton, CompleteButton, RepairButton, CleanButton, ListButton }) b.IsEnabled = idle && engineReady;
        foreach (var b in new Control[] { RemoveButton, Address, ToCollection, Widescreen, VirtualCards, SetupButton, FindDisks, ChooseFolder, AdminButton, LanguageBox }) b.IsEnabled = idle;
        Options.IsEnabled = idle && CanUseDrive;

        var pending = queue.Count(g => !g.Finished);
        QueueEmpty.IsVisible = queue.Count == 0;
        QueueTitle.Text = T("Queue") + (pending > 0 ? $" ({pending})" : "");
        GamesTitle.Text = T("Games on the PS2") + (games.Count > 0 ? $" ({games.Count})" : "");
        if (mode == Mode.Queue)
        {
            ActionButton.Content = pausing ? T("Pausing") : T("Pause");
            ActionButton.IsEnabled = canPause && !pausing;
        }
        else
        {
            ActionButton.Content = repairFirst ? T("Repair and resume") : paused ? T("Resume") : mustComplete && pending == 0 ? T("Complete") : T("Install");
            ActionButton.IsEnabled = idle && engineReady && (pending > 0 || mustComplete);
        }
    }

    // --------------------------------------------------- talking to the engine

    void RunEngine(Mode newMode, Action<int> onEnd, params string[] command)
    {
        mode = newMode;
        lastError = "";
        canPause = pausing = completing = false;
        Bar.Value = 0;
        File.Delete(PauseFile);
        SetStage(Host.Current == Os.Linux ? T("Starting") : T("Starting Linux"));
        WriteLog($"\n[{Now}] {string.Join(' ', command)}");
        static string Flag(CheckBox c) => c.IsChecked == true ? "1" : "0";
        var engine = Host.Engine("ps2-nbd.sh",
            [$"PSBBN_PAUSE={Host.ToLinux(PauseFile)}", $"PSBBN_NBD_BACKUP={Host.ToLinux(BackupsFolder)}",
             $"PSBBN_COLLECTION={Flag(ToCollection)}", $"PSBBN_WIDESCREEN={Flag(Widescreen)}", $"PSBBN_VMC={Flag(VirtualCards)}"], command);
        Start(engine, OnEngineLine, code =>
        {
            mode = Mode.Idle;
            onEnd(code);
            SaveSettings();
            if (closeAfterwards && mode == Mode.Idle) Close();
        });
        UpdateButtons();
    }

    void OnEngineLine(string line)
    {
        if (EventLine().Match(line) is not { Success: true } e)
        {
            if (line.Trim().Length > 0) WriteLog(Lang.Engine(line));
            if (ErrorLine().Match(line) is { Success: true } error)
            {
                // The terminal command is of no use here: the button does the same.
                lastError = error.Groups[1].Value;
                needsRepair |= RepairHint().IsMatch(lastError);
                lastError = Lang.Engine(RepairHint().Replace(lastError, ""));
            }
            return;
        }
        var value = e.Groups[2].Value;
        switch (e.Groups[1].Value)
        {
            case "stage":
                SetStage(Lang.Engine(value));
                Bar.Value = 0;
                canPause = mode == Mode.Queue && value.StartsWith("Copying ");
                UpdateButtons();
                break;
            case "completing":
                completing = value == "1";
                break;
            case "game":
                var parts = value.Split(' ', 2);
                SetGame(running[int.Parse(parts[0])], parts[1]);
                break;
            case "progress":
                ShowProgress([.. value.Split(' ').Select(long.Parse)]);
                break;
            case "item":
                var fields = value.Split('|', 3);
                PutOnPs2(fields[2], fields[0], long.Parse(fields[1]));
                break;
        }
    }

    void SetGame(Game game, string state)
    {
        game.State = state switch
        {
            "copying" => GameState.Copying,
            "done" => GameState.Done,
            "duplicate" => GameState.Duplicate,
            "paused" => GameState.Paused,
            "interrupted" => GameState.Interrupted,
            _ => GameState.Failed,
        };
        current = game.State == GameState.Copying ? game : null;
        if (game.State == GameState.Copying) QueueList.ScrollIntoView(game);
        if (game.State == GameState.Done) PutOnPs2(game.Name, game.Folder, game.Bytes);
        if (game.State == GameState.Failed) failures++;
    }

    void ShowProgress(long[] n)
    {
        long done = n[0], total = n[1];
        if (total <= 0) return;
        noProgress = false;
        Bar.Value = 1000.0 * done / total;
        if (n.Length < 3)
        {
            Detail.Text = total > 100_000 ? T("{0} of {1}", Format.Size(done), Format.Size(total)) : T("{0} of {1}", done, total);
            return;
        }
        if (current is not null) current.Percent = (int)(100 * done / total);
        var text = T("{0} of {1}", Format.Size(done), Format.Size(total));
        if (done >= total) text += "    " + T("Checking the copy");
        else if (n[2] > 0) text += $"    {Number(n[2] / 1e6)} MB/s    " + T("{0} left", Format.Time((total - done) / (double)n[2]));
        var after = running.Count(g => g.State == GameState.Queued);
        if (after > 0) text += "    " + T("After this one: {0}", after);
        Detail.Text = text;
    }

    void PutOnPs2(string name, string folder, long bytes)
    {
        name = Path.GetExtension(name).ToLowerInvariant() is ".iso" or ".zso" or ".cue" ? name[..^4] : name;
        if (!games.Any(g => g.Name == name && g.Folder == folder)) games.Add(new Game { Name = name, Folder = folder, Bytes = bytes });
    }

    // ------------------------------------------------------------------- actions

    string? ReadAddress()
    {
        // Takes the address with the port, as RiptOPL shows it.
        var ip = (Address.Text ?? "").Trim().Replace(":10809", "");
        if (Ipv4().IsMatch(ip)) { Address.Text = ip; return ip; }
        Tell(T("PS2 address"), T("Type the address that RiptOPL shows, only the numbers. Example: 192.168.0.10"));
        return null;
    }

    void Run(string action, string success, string hint = " ")
    {
        if (ReadAddress() is not { } ip) return;
        needsRepair = false;
        RunEngine(Mode.Network, c => Conclude(c, success, hint), action, ip);
    }

    // End of the simple actions: shows the result and remembers if the drive needs a repair.
    void Conclude(int code, string success, string hint = " ")
    {
        if (code == 0)
        {
            SetStage(success, hint, Palette.Green);
            Bar.Value = 1000;
            return;
        }
        var error = lastError.Length > 0 ? lastError : code is 126 or 127 && Host.Current == Os.Linux
            ? T("The drive cannot be used without the administrator password.") : T("Exit code {0}. See the Log.", code);
        SetStage(T("It did not work"), error + (needsRepair ? " " + T("Click Repair drive.") : ""), Palette.Red);
    }

    // Artwork, info, widescreen and Game Collection for every game on the PS2.
    void CompleteGames()
    {
        if (ReadAddress() is not { } ip) return;
        needsRepair = false;
        RunEngine(Mode.Network, c =>
        {
            mustComplete = c != 0 && completing;
            repairFirst |= mustComplete;
            Conclude(c, T("Every game is complete"));
        }, "complete", ip);
    }

    void RequestPause()
    {
        File.WriteAllText(PauseFile, "");
        pausing = true;
        UpdateButtons();
    }

    void OnAction()
    {
        if (mode == Mode.Queue) RequestPause();
        else if (repairFirst)
        {
            if (ReadAddress() is not { } ip) return;
            needsRepair = false;
            RunEngine(Mode.Network, c =>
            {
                if (c != 0) { Conclude(c, ""); return; }
                repairFirst = false;
                Continue();
            }, "repair", ip);
        }
        else Continue();

        void Continue() { if (queue.Any(g => !g.Finished)) CopyQueue(); else CompleteGames(); }
    }

    void CopyQueue()
    {
        if (ReadAddress() is not { } ip) return;
        foreach (var g in queue.Where(g => g.Finished).ToList()) queue.Remove(g);
        // The paused game goes first: that way the index already saved is still good.
        running = [.. queue.OrderBy(g => g.State != GameState.Paused)];
        if (running.Count == 0) { UpdateButtons(); return; }
        var list = new StringBuilder();
        foreach (var g in running) { g.State = GameState.Queued; list.Append($"{g.Folder}|{Host.ToLinux(g.Path)}\n"); }
        File.WriteAllText(QueueFile, list.ToString());
        paused = needsRepair = false;
        failures = 0;
        current = null;
        RunEngine(Mode.Queue, OnQueueEnd, "queue", ip, Host.ToLinux(QueueFile)!);
    }

    void OnQueueEnd(int code)
    {
        var done = running.Count(g => g.State == GameState.Done);
        if (current is not null) { current.State = GameState.Interrupted; current = null; }
        var dropped = running.Any(g => g.State == GameState.Interrupted);
        mustComplete = code is not (0 or 75) && completing;
        repairFirst = code != 75 && (dropped || needsRepair || mustComplete);
        if (code == 75)
        {
            paused = true;
            SetStage(T("Paused"), T("The PS2 has been released and can even be turned off. To go on, start the NBD server and click Resume."), Palette.Yellow);
        }
        else if (code == 0) Conclude(0, done == 1 ? T("1 game installed") : T("{0} games installed", done));
        else if (mustComplete)
            SetStage(T("Games installed, but not complete"), lastError + " " + T("The games already work. Start the NBD server on the PS2 again and click Repair and resume to finish the artwork and the Game Collection."), Palette.Yellow);
        else if (repairFirst)
            SetStage(T("The copy stopped halfway"), lastError + " " + T("Start the NBD server on the PS2 again and click Repair and resume: the copy goes on from where it stopped."), Palette.Red);
        else
        {
            Conclude(code, "");
            if (done > 0) Stage.Text = T("Installed: {0}. Not everything worked", done);
            if (failures > 1) Detail.Text = T("{0} games failed. The reason for each one is in the Log.", failures);
        }
    }

    // ------------------------------------------------------------- list of games

    void OnToggleKind(object? s, RoutedEventArgs e)
    {
        if (mode == Mode.Queue || (s as Control)?.DataContext is not Game g || g.Folder == "EMBER") return;
        g.Folder = g.Folder == "DVD" ? "CD" : "DVD";
        SaveSettings();
    }

    static bool IsGame(string file) => Path.GetExtension(file).ToLowerInvariant() is ".iso" or ".zso" or ".cue";
    static bool IsCue(string file) => file.EndsWith(".cue", StringComparison.OrdinalIgnoreCase);

    internal void AddGames(IEnumerable<string> paths)
    {
        var refused = new List<string>();
        foreach (var p in paths)
        {
            IEnumerable<string> files = [p];
            if (Directory.Exists(p))
            {
                var inside = Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(IsGame).Order().ToList();
                // An .iso next to a .cue of the same name is the data track of the PS1 game.
                var cues = inside.Where(IsCue).Select(f => Path.ChangeExtension(f, null)).ToHashSet();
                files = inside.Where(f => IsCue(f) || !cues.Contains(Path.ChangeExtension(f, null)));
            }
            foreach (var f in files)
                if (!queue.Any(g => g.Path == f) && Enqueue(f) is null) refused.Add(Path.GetFileName(f));
        }
        if (refused.Count > 0)
            Tell(T("Some files were left out"), T("Accepted: .iso and .zso (PS2) and .cue (PS1), on a drive of this computer.") + "\n\n" + string.Join('\n', refused));
        UpdateButtons();
        SaveSettings();
    }

    /// <summary>Null if the file is no good or cannot be read.</summary>
    Game? Enqueue(string file)
    {
        if (!IsGame(file) || !File.Exists(file) || Host.ToLinux(file) is null) return null;
        try
        {
            var bytes = IsCue(file) ? Ps1Size(file) : new FileInfo(file).Length;
            var game = new Game { Name = Path.GetFileNameWithoutExtension(file), Path = file, Bytes = bytes, Folder = IsCue(file) ? "EMBER" : Ps2Folder(file, bytes), State = GameState.Waiting };
            queue.Add(game);
            return game;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A DVD also has a UDF file system, which CDs do not have.</summary>
    internal static string Ps2Folder(string path, long bytes)
    {
        if (bytes > 737L << 20 || !path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return "DVD";
        using var f = File.OpenRead(path);
        var b = new byte[32768];
        f.Seek(32768, SeekOrigin.Begin);
        var read = f.ReadAtLeast(b, b.Length, false);
        return b.AsSpan(0, read).IndexOf("NSR0"u8) >= 0 ? "DVD" : "CD";
    }

    /// <summary>Sum of the tracks of the .cue. A track with the wrong name is looked up by the name of the .cue, as the engine does.</summary>
    internal static long Ps1Size(string cue)
    {
        long sum = 0;
        foreach (Match m in CueFile().Matches(File.ReadAllText(cue).Replace("\r", "")))
        {
            var options = new[] { Path.Combine(Path.GetDirectoryName(cue)!, m.Groups[1].Value) }
                .Concat(new[] { ".bin", ".iso", ".img" }.Select(x => Path.ChangeExtension(cue, x)));
            if (options.FirstOrDefault(File.Exists) is { } track) sum += new FileInfo(track).Length;
        }
        return sum;
    }
}
