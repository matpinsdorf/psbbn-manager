using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using static PsbbnManager.Lang;

namespace PsbbnManager;

enum Mode { Idle, Setup, Browse, Network, Queue, Drive }

/// <summary>
/// The window: here, what the pages have in common. Each page goes on in
/// MainWindow.Network.cs, MainWindow.Drive.cs and MainWindow.Setup.cs.
/// </summary>
partial class MainWindow : Window
{
    readonly Settings settings = Settings.Read();
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };

    // Only one thing runs at a time.
    Mode mode = Mode.Idle;
    (BackgroundProcess Process, Action<string> OnLine, Action<int> OnEnd)? job;
    bool closeAfterwards;

    /// <summary>The window that took over after a change of language.</summary>
    internal MainWindow? Successor { get; private set; }

    public MainWindow() : this(false) { }

    public MainWindow(bool openDrivePage)
    {
        Use(settings.Language);
        InitializeComponent();
        Host.UnpackEngine();

        VersionText.Text = T("Version {0}", Host.Version);
        CreditToolkit.Click += (_, _) => OpenInSystem(Host.ToolkitSite);
        CreditRiptOpl.Click += (_, _) => OpenInSystem(Host.RiptOplSite);
        LanguageBox.ItemsSource = All;
        LanguageBox.SelectedItem = Lang.Current;
        LanguageBox.SelectionChanged += (_, _) => { if (LanguageBox.SelectedItem is Language l && l != Lang.Current) ChangeLanguage(l); };

        NavNetwork.IsCheckedChanged += (_, _) => ShowPage();
        NavDrive.IsCheckedChanged += (_, _) => ShowPage();
        NavLog.IsCheckedChanged += (_, _) => ShowPage();
        OpenBackups.Click += (_, _) =>
        {
            if (Directory.Exists(BackupsFolder)) OpenInSystem(BackupsFolder);
            else Tell(T("No backups yet"), T("The folder is created the first time something is written over the network."));
        };
        ConfirmNo.Click += (_, _) => Confirm.IsVisible = false;
        ConfirmYes.Click += (_, _) => { Confirm.IsVisible = false; onConfirm?.Invoke(); };
        ConfirmWord.TextChanged += (_, _) => { if (requiredWord is not null) ConfirmYes.IsEnabled = ConfirmWord.Text?.Trim() == requiredWord; };
        Closing += OnClosing;
        Activated += (_, _) => { if (DateTime.UtcNow - lastSearch > TimeSpan.FromSeconds(10)) SearchNow(); };

        StartNetworkPage();
        StartDrivePage();
        StartSetup();
        UpdateButtons();
        clock.Tick += (_, _) => Step();
        clock.Start();
        if (openDrivePage) NavDrive.IsChecked = true;
    }

    string BackupsFolder => settings.BackupsFolder is { Length: > 0 } p ? p : Path.Combine(Host.Data, "backups");

    // The texts are read when the window is created, so another one takes its place.
    void ChangeLanguage(Language language)
    {
        settings.Language = language.Code;
        SaveSettings();
        var next = Successor = new MainWindow { Width = Width, Height = Height, WindowStartupLocation = WindowStartupLocation.Manual, Position = Position, WindowState = WindowState };
        foreach (var g in games) next.games.Add(g);
        next.covers = covers;
        (next.ps2, next.byHand, next.offline, next.listWhenFound, next.listed) = (ps2, byHand, offline, listWhenFound, listed);
        next.Advanced.IsVisible = Advanced.IsVisible;
        next.Log.Text = Log.Text;
        (NavDrive.IsChecked == true ? next.NavDrive : NavLog.IsChecked == true ? next.NavLog : next.NavNetwork).IsChecked = true;
        next.UpdateButtons();
        next.Show();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = next;
        clock.Stop();
        search?.Cancel();
        Closing -= OnClosing;      // the settings now belong to the other window
        Close();
    }

    // ------------------------------------------------------------------- helpers

    void WriteLog(string text)
    {
        Log.Text += text + "\n";
        Log.CaretIndex = Log.Text.Length;
    }

    internal void UnexpectedError(Exception e)
    {
        WriteLog($"Internal error: {e}");
        Tell(T("Something unexpected went wrong"), T("The program is still open. The details are in the Log."));
    }

    static string Now => DateTime.Now.ToString("yyyy-MM-dd HH:mm");

    static void OpenInSystem(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { }
    }

    string? requiredWord;
    Action? onConfirm;

    /// <summary>Asks on top of the window. With a word, only goes on after it is typed.</summary>
    void Ask(string title, string text, string yes, Action? then, string? word = null)
    {
        ConfirmTitle.Text = title;
        ConfirmText.Text = text;
        ConfirmYes.Content = yes;
        requiredWord = null;
        ConfirmWord.Text = "";
        requiredWord = word;
        onConfirm = then;
        ConfirmWord.IsVisible = word is not null;
        ConfirmYes.IsEnabled = word is null;
        ConfirmNo.IsVisible = then is not null;
        Confirm.IsVisible = true;
        if (word is null) ConfirmYes.Focus(); else ConfirmWord.Focus();
    }

    void Tell(string title, string text) => Ask(title, text, T("Got it"), null);

    void ShowPage()
    {
        PageNetwork.IsVisible = NavNetwork.IsChecked == true;
        PageDrive.IsVisible = NavDrive.IsChecked == true;
        PageLog.IsVisible = NavLog.IsChecked == true;
        if (PageDrive.IsVisible) OnDrivePageShown();
    }

    // ------------------------------------------------------- background process

    void Start(Command command, Action<string> onLine, Action<int> onEnd)
    {
        KeepAwake.Set(true);
        try { job = (new BackgroundProcess(command), onLine, onEnd); }
        catch (System.ComponentModel.Win32Exception e)
        {
            KeepAwake.Set(false);
            WriteLog($"{command.Program}: {e.Message}");
            onLine("  [ERROR] " + T("Could not open the program {0}. Is it installed?", command.Program));
            onEnd(-1);
            UpdateButtons();
        }
    }

    void Step()
    {
        if (job is not { } j) { LookForPs2(); return; }
        try
        {
            for (var n = 0; n < 300 && j.Process.NextLine() is { } line; n++) j.OnLine(line);
            if (j.Process.Ended)
            {
                job = null;
                KeepAwake.Set(false);
                j.OnEnd(j.Process.ExitCode);
                UpdateButtons();
            }
            else if (noProgress && mode is Mode.Network or Mode.Queue or Mode.Setup) CountWait();
        }
        catch (Exception e)
        {
            WriteLog($"Internal error: {e}");
            if (job is not null) return;
            if (mode == Mode.Drive) RecoverDisk();
            else { mode = Mode.Idle; UpdateButtons(); }
        }
    }

    // ------------------------------------------------------------------- closing

    void OnClosing(object? s, WindowClosingEventArgs e)
    {
        if (mode == Mode.Idle) { search?.Cancel(); SaveSettings(); return; }
        e.Cancel = true;
        switch (mode)
        {
            case Mode.Browse:
                closeAfterwards = true;
                next = null;
                StopBrowsing();
                break;
            case Mode.Queue when !closeAfterwards:
                closeAfterwards = true;
                RequestPause();
                Tell(T("Pausing before closing"), T("The program closes by itself as soon as the PS2 drive is released. Next time, just click Resume."));
                break;
            case Mode.Network:
                Tell(T("Wait a little"), T("Closing now would leave the PS2 drive in the middle of an operation."));
                break;
            case Mode.Setup:
                Tell(T("Wait a little"), T("Linux is still being set up. This only happens once."));
                break;
            case Mode.Drive:
                Tell(T("The installer is still running"), T("Wait for it to finish, or use Stop before closing."));
                break;
        }
    }

    void SaveSettings()
    {
        settings.Address = Address.Text?.Trim() ?? "";
        settings.GameCollection = ToCollection.IsChecked == true;
        settings.Widescreen = Widescreen.IsChecked == true;
        settings.VirtualCards = VirtualCards.IsChecked == true;
        settings.GamesFolder = GamesFolder.Text;
        settings.RepairFirst = repairFirst;
        settings.Paused = paused;
        settings.Queue = [.. queue.Where(g => !g.Finished).Select(g => new Settings.QueuedGame { Path = g.Path, Folder = g.Folder, Paused = g.State == GameState.Paused })];
        settings.Save();
    }
}
