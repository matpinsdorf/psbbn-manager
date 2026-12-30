using System.Reflection;
using System.Text.RegularExpressions;

namespace Psbbn;

enum SO { Windows, Linux, Mac }

/// <summary>
/// O motor (pasta "motor" do repositório) são scripts de Linux que rodam como root.
/// Aqui se decide onde: no WSL (Windows), direto (Linux) ou numa máquina Lima (Mac).
/// </summary>
static partial class Sistema
{
    public static readonly SO Atual = OperatingSystem.IsWindows() ? SO.Windows : OperatingSystem.IsMacOS() ? SO.Mac : SO.Linux;

    public const string Projeto = "/root/PSBBN-Definitive-Project";
    public const string SiteProjeto = "https://github.com/CosmicScale/PSBBN-Definitive-Project";

    /// <summary>Nome da distribuição do WSL (o mesmo do launcher original) ou da máquina Lima.</summary>
    public static readonly string Maquina = Environment.GetEnvironmentVariable("PSBBN_MAQUINA") is { Length: > 0 } m ? m
        : Atual == SO.Mac ? "psbbn" : "PSBBN";

    public static readonly string Versao = typeof(Sistema).Assembly.GetName().Version!.ToString(3);

    public static string Dados { get; internal set; } = Environment.GetEnvironmentVariable("PSBBN_DADOS") is { Length: > 0 } d ? Path.GetFullPath(d)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "PSBBN-Gerenciador");

    /// <summary>Só para os testes: variáveis a mais e um motor de mentira.</summary>
    internal static string[] AmbienteExtra = [];
    internal static Func<string, string[], Comando>? MotorFalso;

    static string PastaMotor => Path.Combine(Dados, "motor");

    /// <summary>Tira os scripts de dentro do programa.</summary>
    public static void ExtrairMotor()
    {
        Directory.CreateDirectory(PastaMotor);
        var a = Assembly.GetExecutingAssembly();
        foreach (var nome in a.GetManifestResourceNames().Where(n => n.StartsWith("motor/")))
        {
            using var origem = a.GetManifestResourceStream(nome)!;
            using var m = new MemoryStream();
            origem.CopyTo(m);
            var destino = Path.Combine(PastaMotor, nome["motor/".Length..]);
            if (!File.Exists(destino) || !File.ReadAllBytes(destino).AsSpan().SequenceEqual(m.ToArray())) File.WriteAllBytes(destino, m.ToArray());
        }
    }

    /// <summary>O mesmo arquivo, visto pelo motor. null se ele não alcança essa pasta.</summary>
    public static string? ParaLinux(string caminho) => Atual switch
    {
        SO.Windows => DiscoDoWindows().IsMatch(caminho)
            ? "/mnt/" + char.ToLowerInvariant(caminho[0]) + caminho[2..].Replace('\\', '/').TrimEnd('/') : null,
        SO.Mac => caminho.StartsWith("/Users/") || caminho.StartsWith("/Volumes/") ? caminho : null,
        _ => caminho.StartsWith('/') ? caminho : null,
    };

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex DiscoDoWindows();

    /// <summary>Roda um script do motor.</summary>
    public static Comando Motor(string script, IEnumerable<string> ambiente, params string[] argumentos)
    {
        if (MotorFalso is { } falso) return falso(script, argumentos);
        var programa = script.EndsWith(".py") ? "python3" : "bash";
        return ComoRoot(["env", "PSBBN_EVENTOS=1", .. ambiente, .. AmbienteExtra, programa, ParaLinux(Path.Combine(PastaMotor, script))!, .. argumentos]);
    }

    public static Comando ComoRoot(string[] comando) => Atual switch
    {
        SO.Windows => new("wsl.exe", ["-d", Maquina, "-u", "root", "--cd", "/", "--exec", .. comando]),
        // Liga a maquina Lima se ela estiver parada (se ja estiver ligada, nao faz nada).
        SO.Mac => new("/bin/bash", ["-c", "l=$0; m=$1; shift; \"$l\" start --tty=false \"$m\" >/dev/null 2>&1; exec \"$l\" shell --workdir / \"$m\" sudo \"$@\"",
                                    Lima ?? "limactl", Maquina, .. comando]),
        _ => Environment.UserName == "root" ? new(comando[0], comando[1..]) : new("pkexec", comando),
    };

    // Um programa aberto pelo Finder nao recebe o PATH do Homebrew.
    static string? Achar(string nome) => new[] { "/opt/homebrew/bin/", "/usr/local/bin/", "/usr/bin/" }.Select(p => p + nome).FirstOrDefault(File.Exists);
    public static string? Lima => Achar("limactl");
    public static string? Homebrew => Achar("brew");

    public static string ArquivoDoMotor(string nome) => Path.Combine(PastaMotor, nome);
}
