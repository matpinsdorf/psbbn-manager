using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Psbbn.Testes;

public class TestesDaJanela : Bancada
{
    static byte[] Iso(int mb, bool dvd)
    {
        var b = new byte[mb << 20];
        "CD001"u8.CopyTo(b.AsSpan(32769));
        if (dvd) "NSR02"u8.CopyTo(b.AsSpan(18 * 2048 + 1));
        return b;
    }

    ListBox Fila => Achar<ListBox>("Fila");
    List<Item> NaFila => [.. Fila.Items.Cast<Item>()];
    Button Acao => Achar<Button>("Acao");

    void AbrirComJogos()
    {
        var ps1 = Arquivo("Corrida (Japan).bin", new byte[2352 * 100]);
        var cue = Arquivo("Corrida (Japan).cue", "FILE \"Corrida (Japan).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n"u8.ToArray());
        Abrir();
        Achar<TextBox>("Ip").Text = "192.168.0.10:10809";
        Janela.AdicionarJogos([Arquivo("Ação & Cia's [v1.0].iso", Iso(2, true)), Arquivo("Jogo Pequeno (USA).iso", Iso(1, false)), cue]);
        Assert.Equal(new FileInfo(ps1).Length, NaFila[2].Bytes);
    }

    [AvaloniaFact]
    public async Task TestarMostraEtapasEJogos()
    {
        Abrir();
        Achar<TextBox>("Ip").Text = "192.168.0.10";
        Foto("1-inicio");
        Clicar("Testar");
        await Ate(() => Achar<ProgressBar>("Barra").Value is > 0 and < 1000);
        Assert.Equal("Jogos no PS2 (2)", Texto("TituloJogos"));
        await Ate(() => Livre);
        Assert.Equal("Conexão boa com o PS2", Texto("Etapa"));
        Assert.Equal(["Futebol de Rua (Europe)", "Labirinto (Japan)"], Achar<ListBox>("Jogos").Items.Cast<Item>().Select(i => i.Nome));
    }

    [AvaloniaFact]
    public async Task EsperaLongaMostraContador()
    {
        Modo("lento");
        Abrir();
        Achar<TextBox>("Ip").Text = "192.168.0.10";
        Clicar("Testar");
        await Ate(() => Texto("Detalhe").StartsWith("Trabalhando há"));
        await Ate(() => Livre);
    }

    [AvaloniaFact]
    public async Task SemServidorExplicaOQueFazer()
    {
        Modo("vazio");
        Abrir();
        Achar<TextBox>("Ip").Text = "192.168.0.10";
        Clicar("Testar");
        await Ate(() => Livre && Texto("Etapa") == "Não deu certo");
        Assert.Contains("RiptOPL", Texto("Detalhe"));
    }

    [AvaloniaTheory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("192.168.0")]
    public void EnderecoErradoNaoComeca(string ip)
    {
        Abrir();
        Achar<TextBox>("Ip").Text = ip;
        Clicar("Testar");
        Assert.True(Achar<Panel>("Confirmar").IsVisible);
        Assert.True(Livre);
    }

    [AvaloniaFact]
    public async Task CopiaPausaRetomaETermina()
    {
        AbrirComJogos();
        Assert.Equal(["PS2 DVD", "PS2 CD", "PS1"], NaFila.Select(i => i.Tipo));
        Clicar("Acao");
        Assert.Equal("192.168.0.10", Achar<TextBox>("Ip").Text);
        await Ate(() => NaFila[0].Estado is "40%" or "45%" or "50%");
        Assert.Matches(@"MB de 1,00 GB    0,7 MB/s    Falta \d+ min    Depois deste: 2", Texto("Detalhe"));
        Foto("2-copiando");
        Clicar("Acao");
        await Ate(() => Livre);
        Assert.Equal("Pausado", NaFila[0].Estado);
        Assert.Equal("Retomar", Acao.Content);

        // Fechar e abrir de novo lembra a pausa.
        Janela.Close();
        Abrir();
        Assert.Equal("Pausado", NaFila[0].Estado);
        Assert.Equal("Retomar", Acao.Content);
        Assert.Equal("PS2 CD", NaFila[1].Tipo);

        Clicar("Acao");
        await Ate(() => Livre, 30);
        Assert.Equal("3 jogos instalados", Texto("Etapa"));
        Assert.All(NaFila, i => Assert.Equal("Pronto", i.Estado));
        Foto("3-pronto");
    }

    /// <summary>As imagens do README: PSBBN_FOTOS=docs dotnet test --filter Fotos</summary>
    [AvaloniaFact]
    public async Task FotosDoReadme()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("PSBBN_FOTOS") is { Length: > 0 }, "defina PSBBN_FOTOS");
        Grande("Corrida Noturna (Brasil).iso", 1_000_000_000);
        Grande("Quebra-Cabeça (USA).iso", 640_000_000);
        Grande("Aventura Espacial (Japan).bin", 480_000_000);
        Arquivo("Aventura Espacial (Japan).cue", "FILE \"Aventura Espacial (Japan).bin\" BINARY\r\n"u8.ToArray());
        Abrir();
        Achar<TextBox>("Ip").Text = "192.168.0.10";
        Janela.AdicionarJogos([Path.Combine(Pasta, "pc", "Corrida Noturna (Brasil).iso"), Path.Combine(Pasta, "pc")]);
        Clicar("Testar");
        await Ate(() => Livre);
        Clicar("Acao");
        await Ate(() => NaFila.Any(i => i.Estado == "60%"));
        Foto("rede");
        Clicar("Acao");
        await Ate(() => Livre);

        Achar<RadioButton>("MenuDisco").IsChecked = true;
        Achar<TextBox>("Pasta").Text = OperatingSystem.IsWindows() ? @"D:\PS2\jogos" : "/home/ps2/jogos";
        Achar<Border>("PrecisaAdmin").IsVisible = false;
        Achar<Panel>("Opcoes").IsEnabled = true;
        var discos = Achar<ListBox>("Discos");
        discos.ItemsSource = Janela.LerListaDeDiscos("""
            [{"n":0,"nome":"SSD do PC","serie":"S1A2B3C4","bytes":1000204886016,"windows":true,"rotulos":[]},
             {"n":1,"nome":"HD do PS2","serie":"WD500PS2","bytes":500107862016,"windows":false,"rotulos":["OPL"]}]
            """);
        discos.SelectedIndex = 1;
        await Task.Delay(100);
        Foto("disco");

        void Grande(string nome, long bytes)
        {
            Arquivo(nome, []);
            using var f = File.OpenWrite(Path.Combine(Pasta, "pc", nome));
            f.SetLength(bytes);
        }
    }

    [AvaloniaFact]
    public async Task QuedaPedeReparoEContinua()
    {
        AbrirComJogos();
        Modo("cair");
        Clicar("Acao");
        await Ate(() => Livre);
        Assert.Equal("Reparar e retomar", Acao.Content);
        Assert.DoesNotContain("ps2-nbd.sh", Texto("Detalhe"));
        Clicar("Acao");
        await Ate(() => Livre && NaFila.All(i => i.Feito), 30);
        Assert.Equal("Instalar", Acao.Content);
    }

    [AvaloniaFact]
    public async Task FecharNoMeioPausaAntes()
    {
        AbrirComJogos();
        Clicar("Acao");
        await Ate(() => NaFila[0].Estado.EndsWith('%'));
        var fechou = false;
        Janela.Closed += (_, _) => fechou = true;
        Janela.Close();
        Assert.False(fechou);
        await Ate(() => fechou);
        Assert.True(Config.Ler().Pausada);
    }

    [AvaloniaFact]
    public void PastaInteiraIgnoraFaixaDeDados()
    {
        Arquivo("Jogo.cue", "FILE \"Jogo.iso\" BINARY\n  TRACK 01 MODE2/2352\n"u8.ToArray());
        Arquivo("Jogo.iso", new byte[4704]);
        Arquivo("Outro.iso", Iso(1, true));
        Arquivo("leia.txt", []);
        Abrir();
        Janela.AdicionarJogos([Path.Combine(Pasta, "pc")]);
        Assert.Equal(["Jogo:PS1", "Outro:PS2 DVD"], NaFila.Select(i => $"{i.Nome}:{i.Tipo}"));
    }

    [AvaloniaFact]
    public async Task InstaladorOriginalConversaPelaPonte()
    {
        Abrir();
        Achar<RadioButton>("MenuDisco").IsChecked = true;
        Foto("4-disco");
        Janela.ParaTeste_AbrirInstalador();
        var respostas = Achar<WrapPanel>("TelaRespostas");
        await Ate(() => respostas.Children.Count == 2);
        Assert.Equal("40%", Texto("TelaPct"));
        Foto("5-terminal");
        Clicar((Button)respostas.Children[0]);
        await Ate(() => Livre);
        Assert.Contains("Resposta: s", Janela.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines?.Text));
    }

    [AvaloniaFact]
    public void ApagarDiscoExigePalavra()
    {
        Abrir();
        Janela.ParaTeste_PerguntarApagar();
        var sim = Achar<Button>("ConfirmarSim");
        Assert.False(sim.IsEnabled);
        Digitar("apagar");
        Assert.False(sim.IsEnabled);
        Digitar("APAGAR");
        Assert.True(sim.IsEnabled);
        Foto("6-apagar");
        Clicar("ConfirmarNao");
        Assert.False(Achar<Panel>("Confirmar").IsVisible);

        void Digitar(string texto)
        {
            Achar<TextBox>("ConfirmarPalavra").Text = texto;
            Dispatcher.UIThread.RunJobs();
        }
    }
}
