using System.Reflection;
using System.Text.RegularExpressions;

namespace PsbbnManager;

enum Os { Windows, Linux, Mac }

/// <summary>
/// The engine (the "engine" folder of the repository) is a set of Linux scripts that run as root.
/// This decides where: in WSL (Windows), directly (Linux) or in a Lima machine (Mac).
/// </summary>
static partial class Host
{
    public static readonly Os Current = OperatingSystem.IsWindows() ? Os.Windows : OperatingSystem.IsMacOS() ? Os.Mac : Os.Linux;

    public const string Toolkit = "/root/PSBBN-Definitive-Project";
    public const string ToolkitSite = "https://github.com/CosmicScale/PSBBN-Definitive-Project";
    public const string RiptOplSite = "https://github.com/NathanNeurotic/RiptOPL";

    /// <summary>Name of the WSL distribution (the same as the original launcher) or of the Lima machine.</summary>
    public static readonly string Machine = Environment.GetEnvironmentVariable("PSBBN_MACHINE") is { Length: > 0 } m ? m
        : Current == Os.Mac ? "psbbn" : "PSBBN";

    public static readonly string Version = typeof(Host).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public static string Data { get; internal set; } = Environment.GetEnvironmentVariable("PSBBN_DATA") is { Length: > 0 } d ? Path.GetFullPath(d)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "PSBBN-Manager");

    /// <summary>Only for the tests: extra variables and a pretend engine.</summary>
    internal static string[] ExtraEnvironment = [];
    internal static Func<string, string[], Command>? FakeEngine;

    static string EngineFolder => Path.Combine(Data, "engine");
    public static string Covers => Path.Combine(Data, "covers");
    public static string EngineFile(string name) => Path.Combine(EngineFolder, name);

    /// <summary>Takes the scripts out of the program.</summary>
    public static void UnpackEngine()
    {
        Directory.CreateDirectory(EngineFolder);
        var a = Assembly.GetExecutingAssembly();
        foreach (var name in a.GetManifestResourceNames().Where(n => n.StartsWith("engine/")))
        {
            using var source = a.GetManifestResourceStream(name)!;
            using var m = new MemoryStream();
            source.CopyTo(m);
            var target = EngineFile(name["engine/".Length..]);
            if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(m.ToArray())) File.WriteAllBytes(target, m.ToArray());
        }
    }

    /// <summary>The same file, as seen by the engine. null if it cannot reach that folder.</summary>
    public static string? ToLinux(string path) => Current switch
    {
        Os.Windows => WindowsDrive().IsMatch(path)
            ? "/mnt/" + char.ToLowerInvariant(path[0]) + path[2..].Replace('\\', '/').TrimEnd('/') : null,
        Os.Mac => path.StartsWith("/Users/") || path.StartsWith("/Volumes/") ? path : null,
        _ => path.StartsWith('/') ? path : null,
    };

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex WindowsDrive();

    /// <summary>Runs a script of the engine.</summary>
    public static Command Engine(string script, IEnumerable<string> environment, params string[] arguments)
    {
        if (FakeEngine is { } fake) return fake(script, arguments);
        var program = script.EndsWith(".py") ? "python3" : "bash";
        return AsRoot(["env", "PSBBN_EVENTS=1", .. environment, .. ExtraEnvironment, program, ToLinux(EngineFile(script))!, .. arguments]);
    }

    public static Command AsRoot(string[] command) => Current switch
    {
        Os.Windows => new("wsl.exe", ["-d", Machine, "-u", "root", "--cd", "/", "--exec", .. command]),
        // Starts the Lima machine if it is stopped (if it is already running, does nothing).
        Os.Mac => new("/bin/bash", ["-c", "l=$0; m=$1; shift; \"$l\" start --tty=false \"$m\" >/dev/null 2>&1; exec \"$l\" shell --workdir / \"$m\" sudo \"$@\"",
                                    Lima ?? "limactl", Machine, .. command]),
        _ => Environment.UserName == "root" ? new(command[0], command[1..]) : new("pkexec", command),
    };

    // A program opened from Finder does not get the PATH of Homebrew.
    static string? Find(string name) => new[] { "/opt/homebrew/bin/", "/usr/local/bin/", "/usr/bin/" }.Select(p => p + name).FirstOrDefault(File.Exists);
    public static string? Lima => Find("limactl");
    public static string? Homebrew => Find("brew");
}
