using System.Diagnostics;

namespace Psbbn;

/// <summary>Primeira execução: deixa pronto o Linux em que o motor roda.</summary>
partial class Janela
{
    bool motorPronto;

    async void IniciarPreparo()
    {
        Preparar.Click += (_, _) => PrepararLinux();
        // Sem esperar: a conferencia abre o Linux, o que leva alguns segundos.
        motorPronto = true;
        if (Sistema.MotorFalso is not null) return;
        if (await FaltaPreparar() is not { } falta) return;
        motorPronto = false;
        PreparoTexto.Text = falta;
        Preparo.IsVisible = true;
        AtualizarBotoes();
    }

    /// <summary>O que falta, em palavras, ou null se está tudo pronto.</summary>
    static async Task<string?> FaltaPreparar()
    {
        const string cauda = " É uma vez só, e baixa cerca de 1 GB.";
        switch (Sistema.Atual)
        {
            case SO.Windows:
                if (!await TemWsl()) return "Falta o WSL, o Linux que vem no Windows. O programa instala." + cauda;
                if (!await TemMaquina()) return "Falta instalar o Linux do PSBBN dentro do Windows." + cauda;
                break;
            case SO.Mac:
                if (Sistema.Lima is null) return "Falta o Lima, que roda um Linux pequeno dentro do Mac." + cauda;
                if (!await TemMaquina()) return "Falta criar o Linux do PSBBN dentro do Mac." + cauda;
                break;
            case SO.Linux:      // sem pedir senha so para conferir
                return (await Processo.Consultar(new("bash", Sistema.ArquivoDoMotor("preparar.sh"), "conferir"))).Codigo == 0
                    || File.Exists(Path.Combine(Sistema.Dados, "pronto")) ? null : "Faltam programas usados para abrir o disco do PS2." + cauda;
        }
        var (codigo, _) = await Processo.Consultar(Sistema.Motor("preparar.sh", [], "conferir"));
        return codigo == 0 ? null : "Faltam ferramentas no Linux do PSBBN." + cauda;
    }

    static async Task<bool> TemWsl() => (await Processo.Consultar(new("wsl.exe", "--version"))).Codigo == 0;

    static async Task<bool> TemMaquina()
    {
        var (codigo, saida) = await Processo.Consultar(Sistema.Atual == SO.Windows
            ? new("wsl.exe", "--list", "--quiet") : new(Sistema.Lima!, "list", "--quiet"));
        return codigo == 0 && saida.Split('\n').Any(l => l.Trim() == Sistema.Maquina);
    }

    async void PrepararLinux()
    {
        MenuRede.IsChecked = true;
        modo = Modo.Preparo;
        ultimoErro = "";
        Barra.Value = 0;
        Registrar($"\n[{Agora}] preparar");
        Situar("Vendo o que falta");
        AtualizarBotoes();
        try
        {
            if (Sistema.Atual == SO.Windows)
            {
                if (!await TemWsl())
                {
                    Situar("Instalando o WSL");
                    // Pede permissao de administrador; a janela preta e do proprio Windows.
                    using var p = Process.Start(new ProcessStartInfo("wsl.exe", "--install --no-distribution") { UseShellExecute = true, Verb = "runas" })!;
                    await p.WaitForExitAsync();
                    if (!await TemWsl()) { Parar("Reinicie o Windows", "O WSL foi instalado e só começa a funcionar depois de reiniciar. Depois, abra o programa e clique em Preparar de novo."); return; }
                }
                if (!await TemMaquina() && !await Etapa1("Instalando o Linux do PSBBN",
                    new("wsl.exe", "--install", "--distribution", "Debian", "--name", Sistema.Maquina, "--no-launch"))) return;
            }
            else if (Sistema.Atual == SO.Mac)
            {
                if (Sistema.Lima is null)
                {
                    if (Sistema.Homebrew is not { } brew)
                    {
                        AbrirNoSistema("https://brew.sh");
                        Parar("Instale o Homebrew", "Ele traz o Lima e as ferramentas do PSBBN para o Mac. Siga a página que abriu e clique em Preparar de novo.");
                        return;
                    }
                    if (!await Etapa1("Instalando o Lima", new(brew, "install", "lima"))) return;
                }
                if (!await TemMaquina() && !await Etapa1("Criando o Linux do PSBBN",
                    new(Sistema.Lima!, "start", "--tty=false", $"--name={Sistema.Maquina}", Sistema.ArquivoDoMotor("lima.yaml")))) return;
            }
            if (!await Etapa1("Preparando o Linux", Sistema.Motor("preparar.sh", []))) return;
            File.WriteAllText(Path.Combine(Sistema.Dados, "pronto"), Sistema.Versao);
            motorPronto = true;
            Preparo.IsVisible = false;
            Parar("Tudo pronto", "Abra o servidor NBD no PS2, digite o endereço dele e clique em Testar conexão.", true);
        }
        catch (System.ComponentModel.Win32Exception) { Parar("Não deu certo", "Sem a permissão de administrador, não dá para instalar o WSL."); }

        async Task<bool> Etapa1(string titulo, Comando comando)
        {
            Situar(titulo);
            var fim = new TaskCompletionSource<int>();
            Iniciar(comando, LerRede, fim.SetResult);
            var codigo = await fim.Task;
            if (codigo != 0) Parar("Não deu certo", ultimoErro.Length > 0 ? ultimoErro : $"\"{titulo}\" parou com um erro. Veja o Registro.");
            return codigo == 0;
        }

        void Parar(string titulo, string detalhe, bool certo = false)
        {
            modo = Modo.Livre;
            Situar(titulo, detalhe, certo ? Cores.Verde : Cores.Amarela);
            Barra.Value = certo ? 1000 : 0;
            AtualizarBotoes();
        }
    }
}
