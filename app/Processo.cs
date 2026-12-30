using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Psbbn;

record Comando(string Programa, params string[] Argumentos);

/// <summary>Um programa em segundo plano. A janela retira as linhas da fila no ritmo dela.</summary>
class Processo
{
    static readonly UTF8Encoding utf8 = new(false);

    readonly ConcurrentQueue<string> linhas = new();
    readonly Process p;
    volatile bool terminou;

    public bool Terminou => terminou && linhas.IsEmpty;
    public int Codigo { get; private set; }

    public Processo(Comando comando)
    {
        var i = new ProcessStartInfo(comando.Programa, comando.Argumentos)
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
        var saida = Ler(p.StandardOutput);
        var erro = Ler(p.StandardError);
        Task.Run(async () =>
        {
            await Task.WhenAll(saida, erro);
            await p.WaitForExitAsync();
            Codigo = p.ExitCode;
            terminou = true;
        });
    }

    Task Ler(StreamReader leitor) => Task.Run(async () =>
    {
        while (await leitor.ReadLineAsync() is { } linha) linhas.Enqueue(linha);
    });

    public string? Proxima() => linhas.TryDequeue(out var linha) ? linha : null;

    public void Enviar(string linha)
    {
        try
        {
            p.StandardInput.BaseStream.Write(utf8.GetBytes(linha + "\n"));
            p.StandardInput.BaseStream.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }    // o programa acabou de fechar
    }

    /// <summary>Fecha a entrada do programa.</summary>
    public void Fechar() => p.StandardInput.Close();

    /// <summary>Roda até o fim e devolve a saída. Para consultas curtas.</summary>
    public static async Task<(int Codigo, string Saida)> Consultar(Comando comando)
    {
        try
        {
            var p = new Processo(comando);
            var s = new StringBuilder();
            while (!p.Terminou)
                if (p.Proxima() is { } l) s.AppendLine(l); else await Task.Delay(30);
            return (p.Codigo, s.ToString());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { return (-1, e.Message); }
    }
}

/// <summary>Impede o computador de dormir no meio de uma gravação.</summary>
static class Acordado
{
    static Process? ajudante;

    public static void Ligar(bool ligado)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = SetThreadExecutionState(ligado ? 0x80000001u : 0x80000000u);
            return;
        }
        try
        {
            if (!ligado) { ajudante?.Kill(true); ajudante = null; }
            else if (ajudante is null or { HasExited: true })
                ajudante = OperatingSystem.IsMacOS()
                    ? Process.Start("/usr/bin/caffeinate", ["-i", "-w", $"{Environment.ProcessId}"])
                    : Process.Start("systemd-inhibit", ["--what=idle:sleep", "--who=PSBBN Gerenciador", "--why=Gravando no PS2",
                                                        "tail", $"--pid={Environment.ProcessId}", "-f", "/dev/null"]);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }    // conforto, nao e essencial
    }

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint estado);
}
