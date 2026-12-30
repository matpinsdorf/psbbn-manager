namespace Psbbn.Testes;

public class TestesDeApoio
{
    [Theory]
    [InlineData(@"C:\Jogos\Um Jogo.iso", "/mnt/c/Jogos/Um Jogo.iso")]
    [InlineData(@"D:\", "/mnt/d")]
    [InlineData(@"\\servidor\pasta\a.iso", null)]
    public void CaminhoNoWindows(string caminho, string? esperado)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "so no Windows");
        Assert.Equal(esperado, Sistema.ParaLinux(caminho));
    }

    [Theory]
    [InlineData(4.7e9, "4,70 GB")]
    [InlineData(210e6, "210 MB")]
    [InlineData(1.5e12, "1,5 TB")]
    public void Tamanhos(double bytes, string esperado) => Assert.Equal(esperado, Formato.Tamanho(bytes));

    [Theory]
    [InlineData(20, "menos de 1 min")]
    [InlineData(90, "2 min")]
    [InlineData(6000, "1 h 40 min")]
    public void Tempos(double segundos, string esperado) => Assert.Equal(esperado, Formato.Tempo(segundos));

    [Fact]
    public void ListaDeDiscos()
    {
        var d = Janela.LerListaDeDiscos("""
            aviso qualquer
            [{"n":0,"nome":"SSD","serie":"A1","bytes":1000204886016,"windows":true,"rotulos":["Windows"]},
             {"n":1,"nome":"Pendrive","serie":"B2","bytes":8000000000,"windows":false,"rotulos":[]},
             {"n":2,"nome":"HD do PS2","serie":"C3","bytes":500107862016,"windows":false,"rotulos":["","OPL"]}]
            """);
        Assert.Equal(["Disco do Windows", "Pequeno demais", "PSBBN encontrado"], d.Select(x => x.Aviso));
        Assert.Equal([false, false, true], d.Select(x => x.Pode));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("Get-Disk : Acesso negado")]
    public void ListaDeDiscosComErroFicaVazia(string saida) => Assert.Empty(Janela.LerListaDeDiscos(saida));

    [Fact]
    public void MotorVaiDentroDoPrograma()
    {
        var antes = Sistema.Dados;
        Sistema.Dados = Directory.CreateTempSubdirectory("psbbn-teste-").FullName;
        try
        {
            Sistema.ExtrairMotor();
            foreach (var n in new[] { "ps2-nbd.sh", "ps2-colecao.sh", "ps2-detalhes.sh", "ps2_rede.py", "ponte.py", "preparar.sh", "lima.yaml" })
                Assert.DoesNotContain((byte)'\r', File.ReadAllBytes(Sistema.ArquivoDoMotor(n)));
        }
        finally { Directory.Delete(Sistema.Dados, true); Sistema.Dados = antes; }
    }
}
