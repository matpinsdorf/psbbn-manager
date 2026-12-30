using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static PsbbnManager.Lang;

namespace PsbbnManager;

/// <summary>
/// Page "Drive on this PC": the six options of the original installer, which only runs
/// in a terminal. On Windows and Linux it shows up in here (engine/bridge.py); on the Mac,
/// for which the installer has its own version, it opens in Terminal.
/// </summary>
partial class MainWindow
{
    record InstallerOption(int Number, string Name, string Text, bool Erases = false);

    InstallerOption[] installerOptions = [];

    const int Columns = 110, Rows = 45, RowHeight = 18;

    readonly List<TextBlock> terminalRows = [];
    InstallerOption option = null!;
    Disk? disk;
    bool diskInLinux;             // Windows let go of the drive: give it back in the end
    bool terminalPaused;
    string stepOutput = "";
    double columnWidth;

    static bool IsAdmin => Host.Current != Os.Windows || Environment.IsPrivilegedProcess;
    bool CanUseDrive => IsAdmin && (Host.Current == Os.Mac || engineReady);

    void StartDrivePage()
    {
        var windows = Host.Current == Os.Windows;
        AdminBanner.IsVisible = !IsAdmin;
        FindDisks.IsVisible = IsAdmin;
        DisksPanel.IsVisible = FolderPanel.IsVisible = windows;
        if (Host.Current == Os.Mac) NavDrive.Content = T("Drive on this Mac");
        DriveIntro.Text = Host.Current switch
        {
            Os.Windows => T("The original features of the PSBBN Definitive Project. Attach the PS2 drive to the computer, choose it below and then what to do."),
            Os.Mac => T("The original features of the PSBBN Definitive Project. Attach the PS2 drive to the computer and click an option: the original installer opens in Terminal, where you pick the same option."),
            _ => T("The original features of the PSBBN Definitive Project. Attach the PS2 drive to the computer and click an option: the installer asks which drive it is."),
        };
        GamesFolder.Text = settings.GamesFolder is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "PSBBN", "games");

        installerOptions =
        [
            new(1, T("Install PSBBN & HOSDMenu"), T("From scratch. Erases the whole drive."), true),
            new(2, T("Install HOSDMenu only"), T("From scratch. Erases the whole drive."), true),
            new(3, T("Update PS2 system software"), T("Keeps games and files.")),
            new(4, T("Install games and apps"), T("Copies from the games folder and rebuilds the Game Collection.")),
            new(5, T("Install media"), T("Copies from the folders music, movie and photo.")),
            new(6, T("Optional extras"), T("PS2 Linux, language, screen and buttons.")),
        ];
        foreach (var o in installerOptions)
        {
            var b = new Button
            {
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = o.Name, FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = o.Text, FontSize = 12, Foreground = o.Erases ? Palette.Brush("#F2A0A0") : Palette.Muted },
                    },
                },
            };
            b.Classes.Add("card");
            b.Click += (_, _) => Pick(o);
            Options.Children.Add(b);
        }

        FindDisks.Click += async (_, _) => await LookForDisks();
        AdminButton.Click += (_, _) =>
        {
            SaveSettings();
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--drive") { UseShellExecute = true, Verb = "runas" }); }
            catch (System.ComponentModel.Win32Exception) { return; }      // the permission was refused
            Close();
        };
        ChooseFolder.Click += async (_, _) =>
        {
            var r = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("Folder with the subfolders DVD, CD, Ember, APPS...") });
            if (r.Count == 0) return;
            if (r[0].TryGetLocalPath() is not { } folder || Host.ToLinux(folder) is null) { Tell(T("Games folder"), T("Choose a folder on a drive of this PC.")); return; }
            GamesFolder.Text = folder;
            SaveSettings();
        };
        OpenFolder.Click += (_, _) => { CreateFolders(); OpenInSystem(GamesFolder.Text!); };
        StartTerminal();
    }

    void CreateFolders()
    {
        foreach (var n in new[] { "DVD", "CD", "Ember", "POPS", "APPS", "music", "movie", "photo" }) Directory.CreateDirectory(Path.Combine(GamesFolder.Text!, n));
    }

    async void OnDrivePageShown()
    {
        if (Host.Current == Os.Windows && IsAdmin && DisksList.ItemsSource is null) await LookForDisks();
    }

    async Task LookForDisks()
    {
        FindDisks.IsEnabled = false;
        const string script = """
            [Console]::OutputEncoding = [Text.Encoding]::UTF8
            ConvertTo-Json -Compress @(Get-Disk | Sort-Object Number | ForEach-Object { @{
              number = $_.Number; name = "$($_.FriendlyName)"; serial = "$($_.SerialNumber)".Trim(); bytes = [long]$_.Size; windows = [bool]($_.IsBoot -or $_.IsSystem)
              labels = @(Get-Partition -DiskNumber $_.Number -ErrorAction SilentlyContinue | Get-Volume -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FileSystemLabel)" }) } })
            """;
        var (_, output) = await BackgroundProcess.Query(new("powershell.exe", "-NoProfile", "-Command", script));
        FindDisks.IsEnabled = mode == Mode.Idle;
        var disks = ReadDiskList(output);
        DisksList.ItemsSource = disks;
        DisksList.SelectedItem = disks.FirstOrDefault(d => d.Color == Palette.Green);
    }

    internal static List<Disk> ReadDiskList(string json)
    {
        JsonArray? disks;
        try { disks = JsonNode.Parse(json[Math.Max(json.IndexOf('['), 0)..])?.AsArray(); }
        catch (JsonException) { return []; }
        return [.. (disks ?? []).Select(d =>
        {
            var (n, bytes, serial) = ((int)d!["number"]!, (long)d["bytes"]!, (string)d["serial"]!);
            var (note, color, usable) = (bool)d["windows"]! ? (T("Windows drive"), Palette.Muted, false)
                : bytes < 31L << 30 ? (T("Too small"), Palette.Muted, false)
                : d["labels"]!.AsArray().Any(r => (string?)r == "OPL") ? (T("PSBBN found"), Palette.Green, true) : ("", Palette.Muted, true);
            return new Disk { Number = n, Name = (string)d["name"]!, Serial = serial, Note = note, Color = color, Usable = usable,
                              Detail = T("Disk {0}    {1}    Serial {2}", n, Format.Size(bytes), serial) };
        })];
    }

    void Pick(InstallerOption o)
    {
        option = o;
        disk = DisksList.SelectedItem as Disk;
        if (Host.Current == Os.Mac) { OpenInMacTerminal(); return; }
        var target = "";
        if (Host.Current == Os.Windows)
        {
            if (disk is null) { Tell(T("Choose the drive"), T("Select the PS2 drive in the list. If it is not there, attach it to the PC and click Look for drives.")); return; }
            if (disk.Serial.Length == 0 || disk.Serial.Any(char.IsWhiteSpace)) { Tell(T("This drive will not do"), T("The original installer finds the drive by its serial number, and this adapter does not report a valid one.")); return; }
            if (Host.ToLinux(GamesFolder.Text!) is null) { Tell(T("Games folder"), T("Choose a folder on a drive of this PC.")); return; }
            target = $"{disk.Name} ({disk.Detail})";
        }
        AskBefore(o, target);
    }

    void AskBefore(InstallerOption o, string target)
    {
        if (o.Erases)
            Ask(T("{0}: erase the drive?", o.Name),
                (target.Length > 0 ? T("Everything on {0} will be erased, including the games. There is no undo.", target) : T("Everything on the drive you choose will be erased, including the games. There is no undo."))
                + "\n\n" + T("To go on, type {0}.", T("ERASE")), T("Erase and install"), Begin, T("ERASE"));
        else
            Ask(o.Name, (target.Length > 0 ? T("Drive: {0}", target) + "\n\n" : "") + (o.Number == 4
                ? T("When the installer asks, choose Add. Synchronize deletes from the drive the games that are not in the folder on the PC, including those installed over the network.")
                : T("The original installer opens right here.")), T("Start"), Begin);
    }

    // On the Mac the original installer runs directly, without a virtual machine.
    void OpenInMacTerminal()
    {
        var file = Path.Combine(Host.Data, "installer.command");
        File.WriteAllText(file, $"""
            #!/bin/bash
            folder="$HOME/PSBBN-Definitive-Project"
            [ -d "$folder" ] || git clone --depth 1 {Host.ToolkitSite}.git "$folder" || exit 1
            cd "$folder" && git pull -q --ff-only
            exec ./PSBBN-Definitive-Patch.sh

            """);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Process.Start("open", [file]);
        Tell(T("The installer opened in Terminal"), T("In its menu, choose option {0} ({1}).", option.Number, option.Name)
            + (option.Number == 4 ? " " + T("When it asks, choose Add: Synchronize deletes from the drive the games that are not on the Mac.") : ""));
    }

    // Each step only starts if the previous one worked; the drive is always given back in the end.
    void RunStep(string title, Command command, Action<int> next)
    {
        TerminalQuestion.Text = title;
        stepOutput = "";
        Start(command, l => { if (l.Trim().Length > 0) { stepOutput += l + "\n"; WriteLog(l); } }, next);
    }

    static Command PowerShell(string command) => new("powershell.exe", "-NoProfile", "-Command", command);
    string Device => $@"\\.\PHYSICALDRIVE{disk!.Number}";

    void Begin()
    {
        if (AfterBrowsing(Begin)) return;
        mode = Mode.Drive;
        terminalPaused = false;
        TerminalPause.Content = T("Pause");
        TerminalTitle.Text = option.Name;
        TerminalBar.Value = 0;
        TerminalPercent.Text = "";
        TerminalAnswers.Children.Clear();
        foreach (var r in terminalRows) r.Inlines!.Clear();
        DriveChooser.IsVisible = false;
        TerminalPage.IsVisible = true;
        TerminalPause.IsEnabled = TerminalStop.IsEnabled = false;
        SaveSettings();
        UpdateButtons();
        WriteLog($"\n[{Now}] {option.Name}");
        RunStep(T("Updating the PSBBN tools"), Host.AsRoot(["bash", "-c",
            $"cd {Host.Toolkit} && git fetch -q origin main && git checkout -q main && git pull -q --ff-only"]), c =>
        {
            if (c != 0) { Finish(T("Could not update the tools. Check your internet connection. Nothing was changed on the drive.")); return; }
            if (Host.Current != Os.Windows) { OpenInstaller([], Finish); return; }
            CreateFolders();
            diskInLinux = true;
            RunStep(T("Taking the drive from Windows"), PowerShell($"Set-Disk {disk!.Number} -IsOffline $true -ErrorAction SilentlyContinue"), _ =>
                RunStep(T("Handing the drive over to Linux"), new("wsl.exe", "-d", Host.Machine, "--mount", Device, "--bare"), c =>
                {
                    if (c != 0 && !stepOutput.Contains("WSL_E_DISK_ALREADY_ATTACHED")) GiveDiskBack(T("Windows did not let go of the drive.") + " " + stepOutput.Trim());
                    else OpenInstaller(["-wsl", disk.Serial, Host.ToLinux(GamesFolder.Text!)!], GiveDiskBack);
                }));
        });
    }

    void OpenInstaller(string[] arguments, Action<string> onEnd)
    {
        TerminalPause.IsEnabled = TerminalStop.IsEnabled = true;
        TerminalFocus.Focus();
        string[] language = Lang.Current.Code == "pt" ? ["SYS_LANG=por", "LANG=pt_BR.UTF-8"] : ["SYS_LANG=eng", "LANG=en_US.UTF-8"];
        Start(Host.Engine("bridge.py", [], ["--dir", Host.Toolkit, "--option", $"{option?.Number}", "--", "env", .. language,
                                             "./PSBBN-Definitive-Patch.sh", .. arguments]), OnBridgeLine,
            c => onEnd(c != 0 ? T("The installer stopped with an error (exit code {0}).", c) : T("Finished.")));
    }

    void GiveDiskBack(string result)
    {
        diskInLinux = false;
        TerminalPause.IsEnabled = TerminalStop.IsEnabled = false;
        TerminalAnswers.Children.Clear();
        RunStep(T("Giving the drive back to Windows"), new("wsl.exe", "-d", Host.Machine, "--unmount", Device), c =>
        {
            result += " " + (c != 0 && !stepOutput.Contains("ERROR_FILE_NOT_FOUND")
                ? T("The drive was not given back: close the program and run \"wsl --shutdown\" before disconnecting it.") : T("The drive can now be disconnected."));
            RunStep(T("Giving the drive back to Windows"), PowerShell($"Set-Disk {disk!.Number} -IsOffline $false -ErrorAction SilentlyContinue"), _ => Finish(result));
        });
    }

    void RecoverDisk()
    {
        var text = T("Internal error. See the Log.");
        if (diskInLinux) GiveDiskBack(text); else Finish(text);
    }

    void Finish(string text)
    {
        mode = Mode.Idle;
        WriteLog(text);
        TerminalQuestion.Text = text;
        TerminalPause.IsEnabled = TerminalStop.IsEnabled = false;
        TerminalAnswers.Children.Clear();
        AddAnswer(T("Back"), () => { TerminalPage.IsVisible = false; DriveChooser.IsVisible = true; });
        UpdateButtons();
    }

    // The tests come in through here: they have no drive to choose.
    internal void ForTests_OpenInstaller() { mode = Mode.Drive; DriveChooser.IsVisible = false; TerminalPage.IsVisible = true; UpdateButtons(); OpenInstaller([], Finish); }
    internal void ForTests_AskToErase() => AskBefore(installerOptions[0], "");

    // ----------------------------------- terminal in which the original script runs

    static readonly Dictionary<Key, string> keys = new()
    {
        [Key.Enter] = "\r", [Key.Back] = "\x7f", [Key.Tab] = "\t", [Key.Escape] = "\x1b",
        [Key.Up] = "\x1b[A", [Key.Down] = "\x1b[B", [Key.Right] = "\x1b[C", [Key.Left] = "\x1b[D",
        [Key.Home] = "\x1b[H", [Key.End] = "\x1b[F", [Key.PageUp] = "\x1b[5~", [Key.PageDown] = "\x1b[6~", [Key.Delete] = "\x1b[3~",
    };

    void StartTerminal()
    {
        TerminalPause.Content = T("Pause");
        var font = this.TryFindResource("Mono", out var f) && f is FontFamily m ? m : FontFamily.Default;
        for (var n = 0; n < Rows; n++)
        {
            var r = new TextBlock { FontFamily = font, FontSize = 14, Height = RowHeight, LineHeight = RowHeight, Foreground = Palette.Brush("#DDE4F0"), Inlines = [] };
            terminalRows.Add(r);
            Terminal.Children.Add(r);
        }
        var ruler = new TextBlock { FontFamily = font, FontSize = 14, Text = new string('M', Columns) };
        ruler.Measure(Size.Infinity);
        Terminal.Width = ruler.DesiredSize.Width;
        columnWidth = Terminal.Width / Columns;

        TerminalFocus.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && keys.TryGetValue(e.Key, out var k)) { Send(new() { ["text"] = k }); e.Handled = true; }
        };
        TerminalFocus.TextInput += (_, e) => { if (e.Text is [>= ' ', ..]) { Send(new() { ["text"] = e.Text }); e.Handled = true; } };
        TerminalFocus.PointerPressed += (_, e) => { TerminalFocus.Focus(); SendMouse(e, 0); };
        TerminalFocus.PointerWheelChanged += (_, e) => { SendMouse(e, e.Delta.Y > 0 ? 64 : 65); e.Handled = true; };
        TerminalPause.Click += (_, _) =>
        {
            terminalPaused = !terminalPaused;
            Send(new() { ["action"] = terminalPaused ? "pause" : "resume" });
            TerminalPause.Content = terminalPaused ? T("Resume") : T("Pause");
        };
        TerminalStop.Click += (_, _) => Ask(T("Stop halfway?"),
            T("Stopping during a write can leave the installation incomplete. If you only want to wait, use Pause."), T("Stop"), () =>
            {
                terminalPaused = false;
                TerminalPause.Content = T("Pause");
                Send(new() { ["action"] = "stop" });
            });
    }

    void Send(JsonObject message) { if (mode == Mode.Drive) job?.Process.Send(message.ToJsonString()); }

    void SendMouse(PointerEventArgs e, int button)
    {
        var p = e.GetPosition(Terminal);
        int x = (int)Math.Floor(p.X / columnWidth), y = (int)Math.Floor(p.Y / RowHeight);
        if (x is >= 0 and < Columns && y is >= 0 and < Rows) Send(new() { ["mouse"] = new JsonArray(button, x, y) });
    }

    void AddAnswer(string label, Action then)
    {
        var b = new Button { Content = label, Margin = new(0, 0, 8, 0), MinWidth = 90 };
        b.Click += (_, _) => then();
        TerminalAnswers.Children.Add(b);
    }

    void AddAnswer(string label, string text) => AddAnswer(label, () =>
    {
        TerminalAnswers.Children.Clear();
        TerminalQuestion.Text = "";
        Send(new() { ["text"] = text });
        TerminalFocus.Focus();
    });

    void OnBridgeLine(string line)
    {
        if (!line.StartsWith('{')) { WriteLog(line); return; }
        var m = JsonNode.Parse(line)!.AsObject();
        if (m["lines"] is JsonObject changed)
        {
            foreach (var (y, runs) in changed)
            {
                var target = terminalRows[int.Parse(y)].Inlines!;
                target.Clear();
                foreach (var r in runs!.AsArray())
                {
                    var run = new Run((string)r![0]!);
                    if ((string)r[1]! is { Length: > 0 } color) run.Foreground = Palette.Brush(color);
                    if ((string)r[2]! is { Length: > 0 } background) run.Background = Palette.Brush(background);
                    target.Add(run);
                }
            }
            TerminalBar.Value = (double?)m["pct"] ?? 0;
            TerminalPercent.Text = m["pct"] is { } percent ? $"{percent}%" : "";
            TerminalAnswers.Children.Clear();
            TerminalQuestion.Text = "";
        }
        if (m["question"] is not JsonObject q) return;
        TerminalAnswers.Children.Clear();
        TerminalQuestion.Text = (string?)q["text"] ?? "";
        var choices = q["options"]?.AsArray().Select(o => (string)o!).ToArray() ?? [];
        switch ((string)q["type"]!)
        {
            case "yesno": AddAnswer(T("Yes"), choices[0] + "\r"); AddAnswer(T("No"), choices[1] + "\r"); break;
            case "number": foreach (var c in choices) AddAnswer(c, c + "\r"); break;
            case "key": AddAnswer(T("Continue"), "\r"); break;
            case "text": TerminalQuestion.Text += "  " + T("(click the screen above, type and press Enter)"); break;
            case "free" when (bool?)q["mouse"] == true: TerminalQuestion.Text = T("Use the mouse and the wheel directly on the screen above."); break;
        }
    }
}
