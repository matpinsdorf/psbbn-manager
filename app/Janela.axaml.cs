using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Psbbn;

enum Modo { Livre, Preparo, Rede, Fila, Pc }

/// <summary>
/// A janela: aqui, o que as páginas têm em comum. Cada página continua em
/// Janela.Rede.cs, Janela.Disco.cs e Janela.Preparo.cs.
/// </summary>
partial class Janela : Window
{
    readonly Config config = Config.Ler();
    readonly DispatcherTimer relogio = new() { Interval = TimeSpan.FromMilliseconds(100) };

    // Só uma coisa roda por vez.
    Modo modo = Modo.Livre;
    (Processo Processo, Action<string> AoLer, Action<int> AoTerminar)? trabalho;
    bool fecharDepois;

    public Janela() : this(false) { }

    public Janela(bool abrirDisco)
    {
        InitializeComponent();
        Sistema.ExtrairMotor();
        Rodape.Text = $"Versão {Sistema.Versao}. Não oficial, usa as ferramentas do PSBBN Definitive Project.";

        MenuRede.IsCheckedChanged += (_, _) => MostrarPagina();
        MenuDisco.IsCheckedChanged += (_, _) => MostrarPagina();
        MenuRegistro.IsCheckedChanged += (_, _) => MostrarPagina();
        AbrirBackups.Click += (_, _) =>
        {
            if (Directory.Exists(PastaBackups)) AbrirNoSistema(PastaBackups);
            else Avisar("Ainda não há backups", "A pasta é criada na primeira gravação pela rede.");
        };
        ConfirmarNao.Click += (_, _) => Confirmar.IsVisible = false;
        ConfirmarSim.Click += (_, _) => { Confirmar.IsVisible = false; aoConfirmar?.Invoke(); };
        ConfirmarPalavra.TextChanged += (_, _) => { if (palavra is not null) ConfirmarSim.IsEnabled = ConfirmarPalavra.Text?.Trim() == palavra; };
        Closing += AoFechar;

        IniciarRede();
        IniciarDisco();
        IniciarPreparo();
        AtualizarBotoes();
        relogio.Tick += (_, _) => Passo();
        relogio.Start();
        if (abrirDisco) MenuDisco.IsChecked = true;
    }

    string PastaBackups => config.Backups is { Length: > 0 } p ? p : Path.Combine(Sistema.Dados, "backups");

    // ---------------------------------------------------------------- utilidades

    void Registrar(string texto)
    {
        Registro.Text += texto + "\n";
        Registro.CaretIndex = Registro.Text.Length;
    }

    internal void ErroInesperado(Exception e)
    {
        Registrar($"Erro interno: {e}");
        Avisar("Aconteceu um erro inesperado", "O programa continua aberto. O detalhe está no Registro.");
    }

    static string Agora => DateTime.Now.ToString("dd/MM HH:mm");

    static void AbrirNoSistema(string alvo)
    {
        try { Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { }
    }

    string? palavra;
    Action? aoConfirmar;

    /// <summary>Pergunta por cima da janela. Com digitar, só continua depois de escrever a palavra.</summary>
    void Perguntar(string titulo, string texto, string sim, Action? fazer, string? digitar = null)
    {
        ConfirmarTitulo.Text = titulo;
        ConfirmarTexto.Text = texto;
        ConfirmarSim.Content = sim;
        palavra = null;
        ConfirmarPalavra.Text = "";
        palavra = digitar;
        aoConfirmar = fazer;
        ConfirmarPalavra.IsVisible = digitar is not null;
        ConfirmarSim.IsEnabled = digitar is null;
        ConfirmarNao.IsVisible = fazer is not null;
        Confirmar.IsVisible = true;
        if (digitar is null) ConfirmarSim.Focus(); else ConfirmarPalavra.Focus();
    }

    void Avisar(string titulo, string texto) => Perguntar(titulo, texto, "Entendi", null);

    void MostrarPagina()
    {
        PaginaRede.IsVisible = MenuRede.IsChecked == true;
        PaginaDisco.IsVisible = MenuDisco.IsChecked == true;
        PaginaRegistro.IsVisible = MenuRegistro.IsChecked == true;
        if (PaginaDisco.IsVisible) AoMostrarDisco();
    }

    // ------------------------------------------------- processo em segundo plano

    void Iniciar(Comando comando, Action<string> aoLer, Action<int> aoTerminar)
    {
        Acordado.Ligar(true);
        try { trabalho = (new Processo(comando), aoLer, aoTerminar); }
        catch (System.ComponentModel.Win32Exception e)
        {
            Acordado.Ligar(false);
            Registrar($"Não consegui abrir {comando.Programa}: {e.Message}");
            aoLer($"  [ERRO] Não consegui abrir o programa {comando.Programa}. Ele está instalado?");
            aoTerminar(-1);
            AtualizarBotoes();
        }
    }

    void Passo()
    {
        if (trabalho is not { } t) return;
        try
        {
            for (var n = 0; n < 300 && t.Processo.Proxima() is { } linha; n++) t.AoLer(linha);
            if (t.Processo.Terminou)
            {
                trabalho = null;
                Acordado.Ligar(false);
                t.AoTerminar(t.Processo.Codigo);
                AtualizarBotoes();
            }
            else if (semProgresso && modo is Modo.Rede or Modo.Fila or Modo.Preparo) ContarEspera();
        }
        catch (Exception e)
        {
            Registrar($"Erro interno: {e}");
            if (trabalho is not null) return;
            if (modo == Modo.Pc) RecuperarDisco();
            else { modo = Modo.Livre; AtualizarBotoes(); }
        }
    }

    // --------------------------------------------------------------------- fechar

    void AoFechar(object? s, WindowClosingEventArgs e)
    {
        if (modo == Modo.Livre) { SalvarConfig(); return; }
        e.Cancel = true;
        switch (modo)
        {
            case Modo.Fila when !fecharDepois:
                fecharDepois = true;
                PedirPausa();
                Avisar("Pausando antes de fechar", "O programa fecha sozinho assim que o disco do PS2 estiver liberado. Na próxima vez, é só clicar em Retomar.");
                break;
            case Modo.Rede:
                Avisar("Espere um pouco", "Fechar agora deixaria o disco do PS2 no meio de uma operação.");
                break;
            case Modo.Preparo:
                Avisar("Espere um pouco", "O Linux ainda está sendo preparado. Isso só acontece uma vez.");
                break;
            case Modo.Pc:
                Avisar("O instalador ainda está rodando", "Espere terminar, ou use Interromper antes de fechar.");
                break;
        }
    }

    void SalvarConfig()
    {
        config.Ip = Ip.Text?.Trim() ?? "";
        config.Colecao = NaColecao.IsChecked == true;
        config.Widescreen = Widescreen.IsChecked == true;
        config.Vmc = Vmc.IsChecked == true;
        config.Pasta = Pasta.Text;
        config.Reparar = reparar;
        config.Pausada = pausada;
        config.Fila = [.. fila.Where(i => !i.Feito).Select(i => new Config.NaFila { Caminho = i.Caminho, Pasta = i.Pasta, Pausado = i.Estado == "Pausado" })];
        config.Salvar();
    }
}
