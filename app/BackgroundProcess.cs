using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PsbbnManager;

record Command(string Program, params string[] Arguments);

/// <summary>A program in the background. The window takes its lines at its own pace.</summary>
class BackgroundProcess
{
    static readonly UTF8Encoding utf8 = new(false);

    readonly ConcurrentQueue<string> lines = new();
    readonly Process p;
    volatile bool ended;

    public bool Ended => ended && lines.IsEmpty;
    public int ExitCode { get; private set; }

    public BackgroundProcess(Command command)
    {
        var i = new ProcessStartInfo(command.Program, command.Arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        i.Environment["WSL_UTF8"] = "1";
        p = Process.Start(i)!;
        var output = Read(p.StandardOutput);
        var error = Read(p.StandardError);
        Task.Run(async () =>
        {
            await Task.WhenAll(output, error);
            await p.WaitForExitAsync();
            ExitCode = p.ExitCode;
            ended = true;
        });
    }

    Task Read(StreamReader reader) => Task.Run(async () =>
    {
        while (await reader.ReadLineAsync() is { } line) lines.Enqueue(line);
    });

    public string? NextLine() => lines.TryDequeue(out var line) ? line : null;

    public void Send(string line)
    {
        try
        {
            p.StandardInput.BaseStream.Write(utf8.GetBytes(line + "\n"));
            p.StandardInput.BaseStream.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }    // the program has just closed
    }

    /// <summary>Closes the input of the program.</summary>
    public void CloseInput() => p.StandardInput.Close();

    /// <summary>Runs to the end and returns the output. For short queries.</summary>
    public static async Task<(int ExitCode, string Output)> Query(Command command)
    {
        try
        {
            var p = new BackgroundProcess(command);
            var s = new StringBuilder();
            while (!p.Ended)
                if (p.NextLine() is { } l) s.AppendLine(l); else await Task.Delay(30);
            return (p.ExitCode, s.ToString());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { return (-1, e.Message); }
    }
}

/// <summary>Keeps the computer from sleeping in the middle of a write.</summary>
static class KeepAwake
{
    static Process? helper;

    public static void Set(bool on)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);
            return;
        }
        try
        {
            if (!on) { helper?.Kill(true); helper = null; }
            else if (helper is null or { HasExited: true })
                helper = OperatingSystem.IsMacOS()
                    ? Process.Start("/usr/bin/caffeinate", ["-i", "-w", $"{Environment.ProcessId}"])
                    : Process.Start("systemd-inhibit", ["--what=idle:sleep", "--who=PSBBN Manager", "--why=Writing to the PS2",
                                                        "tail", $"--pid={Environment.ProcessId}", "-f", "/dev/null"]);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }    // nice to have, not essential
    }

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint state);
}
