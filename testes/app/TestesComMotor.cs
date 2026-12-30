using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace Psbbn.Testes;

/// <summary>
/// O programa inteiro: janela, motor de verdade e um PS2 de mentira (testes/motor/palco.sh).
/// Só roda com PSBBN_PALCO=N, num computador em que o Linux do PSBBN já foi preparado.
/// </summary>
public class TestesComMotor() : Bancada(motorFalso: false)
{
    static string Repositorio()
    {
        var d = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(d, "testes", "motor", "palco.sh"))) d = Path.GetDirectoryName(d)!;
        return d;
    }

    [AvaloniaFact]
    public async Task CopiaPausaERetomaNoMotorDeVerdade()
    {
        var n = Environment.GetEnvironmentVariable("PSBBN_PALCO");
        Assert.SkipUnless(n is { Length: > 0 }, "defina PSBBN_PALCO");
        var palco = new Processo(Sistema.ComoRoot(["bash", Sistema.ParaLinux(Path.Combine(Repositorio(), "testes", "motor", "palco.sh"))!, n!]));
        try
        {
            var dados = (await Linha(palco, "pronto")).Split(' ');
            Sistema.AmbienteExtra = [$"PSBBN_NBD_DEV={dados[1]}", $"PSBBN_NBD_LABEL={dados[2]}", $"PSBBN_NBD_PORT={dados[3]}", "PSBBN_DETALHES=0"];
            var jogo = new byte[40 << 20];
            new Random(1).NextBytes(jogo);
            "CD001"u8.CopyTo(jogo.AsSpan(32769));
            "NSR02"u8.CopyTo(jogo.AsSpan(18 * 2048 + 1));
            var caminho = Arquivo("Corrida & Cia (Brasil).iso", jogo);

            Abrir();
            Achar<TextBox>("Ip").Text = "127.0.0.1";
            Achar<CheckBox>("NaColecao").IsChecked = false;
            Clicar("Testar");
            await Ate(() => Livre, 60);
            Assert.Equal("Conexão boa com o PS2", Texto("Etapa"));
            Assert.Equal("Jogos no PS2 (1)", Texto("TituloJogos"));

            Janela.AdicionarJogos([caminho]);
            var item = Achar<ListBox>("Fila").Items.Cast<Item>().Single();
            Clicar("Acao");
            await Ate(() => item.Estado.EndsWith('%') && item.Estado != "0%", 60);
            Clicar("Acao");
            await Ate(() => Livre, 60);
            Assert.Equal("Pausado", item.Estado);
            Clicar("Acao");
            await Ate(() => Livre, 60);
            Assert.Equal("1 jogo instalado", Texto("Etapa"));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(Pasta, "backups"), "indice-*.gz"));

            palco.Enviar($"confere {Sistema.ParaLinux(caminho)}");
            Assert.Equal("igual", await Linha(palco, ""));
        }
        finally
        {
            Sistema.AmbienteExtra = [];
            palco.Fechar();
            for (var i = 0; i < 200 && !palco.Terminou; i++) { while (palco.Proxima() is not null) { } await Task.Delay(50); }
        }
    }

    /// <summary>Cria um Linux novo e o prepara, como na primeira vez. Baixa cerca de 1 GB.</summary>
    [AvaloniaFact]
    public async Task PreparaUmLinuxDoZero()
    {
        Assert.SkipUnless(Sistema.Maquina.EndsWith("-TESTE", StringComparison.OrdinalIgnoreCase), "defina PSBBN_MAQUINA com um nome terminado em -TESTE");
        Abrir();
        await Ate(() => Achar<Border>("Preparo").IsVisible, 60);
        Assert.False(Achar<Button>("Testar").IsEnabled);
        Foto("7-preparar");
        Clicar("Preparar");
        await Ate(() => !Livre);
        await Ate(() => Livre, 1500);
        Assert.Equal("Tudo pronto", Texto("Etapa"));
        Assert.True(Achar<Button>("Testar").IsEnabled);
        Janela.Close();
        Abrir();
        await Task.Delay(8000);
        Assert.False(Achar<Border>("Preparo").IsVisible);
    }

    static async Task<string> Linha(Processo p, string comeco)
    {
        var tudo = "";
        for (var i = 0; i < 1200; i++)
        {
            while (p.Proxima() is { } l) { if (l.StartsWith(comeco)) return l; tudo += l + "\n"; }
            Assert.False(p.Terminou, $"o palco fechou: {tudo}");
            await Task.Delay(50);
        }
        throw new TimeoutException($"esperando \"{comeco}\": {tudo}");
    }
}
