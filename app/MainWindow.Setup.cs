using System.Diagnostics;
using static PsbbnManager.Lang;

namespace PsbbnManager;

/// <summary>First run: gets ready the Linux in which the engine runs.</summary>
partial class MainWindow
{
    bool engineReady, setupChecked;

    static string ReadyFile => Path.Combine(Host.Data, "ready");

    async void StartSetup()
    {
        SetupButton.Click += (_, _) => SetUpLinux();
        // Without waiting: the check starts Linux, which takes a few seconds.
        engineReady = true;
        if (Host.FakeEngine is not null) { setupChecked = true; return; }
        var missing = await WhatIsMissing();
        setupChecked = true;
        if (missing is null) return;
        engineReady = false;
        SetupText.Text = missing + " " + T("It is done once, and downloads about 1 GB.");
        SetupBanner.IsVisible = true;
        UpdateButtons();
    }

    /// <summary>What is missing, in words, or null if everything is ready.</summary>
    static async Task<string?> WhatIsMissing()
    {
        switch (Host.Current)
        {
            case Os.Windows:
                if (!await HasWsl()) return T("WSL, the Linux that comes with Windows, is missing. The program installs it.");
                if (!await HasMachine()) return T("The PSBBN Linux still has to be installed inside Windows.");
                break;
            case Os.Mac:
                if (Host.Lima is null) return T("Lima, which runs a small Linux inside the Mac, is missing.");
                if (!await HasMachine()) return T("The PSBBN Linux still has to be created inside the Mac.");
                break;
            case Os.Linux:      // without asking for a password just to check
                return (await BackgroundProcess.Query(new("bash", Host.EngineFile("prepare.sh"), "check"))).ExitCode == 0
                    || File.Exists(ReadyFile) ? null : T("Some programs used to open the PS2 drive are missing.");
        }
        var (code, _) = await BackgroundProcess.Query(Host.Engine("prepare.sh", [], "check"));
        return code == 0 ? null : T("Some tools are missing in the PSBBN Linux.");
    }

    static async Task<bool> HasWsl() => (await BackgroundProcess.Query(new("wsl.exe", "--version"))).ExitCode == 0;

    static async Task<bool> HasMachine()
    {
        var (code, output) = await BackgroundProcess.Query(Host.Current == Os.Windows
            ? new("wsl.exe", "--list", "--quiet") : new(Host.Lima!, "list", "--quiet"));
        return code == 0 && output.Split('\n').Any(l => l.Trim() == Host.Machine);
    }

    async void SetUpLinux()
    {
        NavNetwork.IsChecked = true;
        mode = Mode.Setup;
        lastError = "";
        Bar.Value = 0;
        WriteLog($"\n[{Now}] set up");
        SetStage(T("Checking what is missing"));
        UpdateButtons();
        try
        {
            if (Host.Current == Os.Windows)
            {
                if (!await HasWsl())
                {
                    SetStage(T("Installing WSL"));
                    // Asks for administrator permission; the black window belongs to Windows itself.
                    using var p = Process.Start(new ProcessStartInfo("wsl.exe", "--install --no-distribution") { UseShellExecute = true, Verb = "runas" })!;
                    await p.WaitForExitAsync();
                    if (!await HasWsl()) { End(T("Restart Windows"), T("WSL was installed and only starts working after a restart. Then open the program and click Set up again.")); return; }
                }
                if (!await HasMachine() && !await RunStage(T("Installing the PSBBN Linux"),
                    new("wsl.exe", "--install", "--distribution", "Debian", "--name", Host.Machine, "--no-launch"))) return;
            }
            else if (Host.Current == Os.Mac)
            {
                if (Host.Lima is null)
                {
                    if (Host.Homebrew is not { } brew)
                    {
                        OpenInSystem("https://brew.sh");
                        End(T("Install Homebrew"), T("It brings Lima and the PSBBN tools to the Mac. Follow the page that opened and click Set up again."));
                        return;
                    }
                    if (!await RunStage(T("Installing Lima"), new(brew, "install", "lima"))) return;
                }
                if (!await HasMachine() && !await RunStage(T("Creating the PSBBN Linux"),
                    new(Host.Lima!, "start", "--tty=false", $"--name={Host.Machine}", Host.EngineFile("lima.yaml")))) return;
            }
            if (!await RunStage(T("Setting up Linux"), Host.Engine("prepare.sh", []))) return;
            File.WriteAllText(ReadyFile, Host.Version);
            engineReady = true;
            SetupBanner.IsVisible = false;
            SearchNow();
            End(T("All set"), T("Start the NBD server on the PS2. The program finds it by itself."), true);
        }
        catch (System.ComponentModel.Win32Exception) { End(T("It did not work"), T("WSL cannot be installed without administrator permission.")); }

        async Task<bool> RunStage(string title, Command command)
        {
            SetStage(title);
            var end = new TaskCompletionSource<int>();
            Start(command, OnEngineLine, end.SetResult);
            var code = await end.Task;
            if (code != 0) End(T("It did not work"), lastError.Length > 0 ? lastError : T("\"{0}\" stopped with an error. See the Log.", title));
            return code == 0;
        }

        void End(string title, string detail, bool success = false)
        {
            mode = Mode.Idle;
            SetStage(title, detail, success ? Palette.Green : Palette.Yellow);
            Bar.Value = success ? 1000 : 0;
            UpdateButtons();
        }
    }
}
