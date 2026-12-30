using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Psbbn;
using Psbbn.Testes;

[assembly: AvaloniaTestApplication(typeof(Montagem))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Psbbn.Testes;

static class Montagem
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Uma janela de verdade (sem tela), com pasta de dados própria e o motor de mentira.</summary>
public abstract class Bancada : IDisposable
{
    protected readonly string Pasta = Directory.CreateTempSubdirectory("psbbn-teste-").FullName;
    private protected Janela Janela = null!;

    protected Bancada(bool motorFalso = true)
    {
        Sistema.Dados = Pasta;
        Sistema.MotorFalso = motorFalso ? (script, args) =>
            new(OperatingSystem.IsWindows() ? "python" : "python3", [Path.Combine(AppContext.BaseDirectory, "motor_falso.py"), Pasta, script, .. args]) : null;
    }

    protected void Abrir() { Janela = new Janela(); Janela.Show(); }

    protected void Modo(string modo) => File.WriteAllText(Path.Combine(Pasta, "modo"), modo);

    protected string Arquivo(string nome, byte[] bytes)
    {
        var c = Path.Combine(Directory.CreateDirectory(Path.Combine(Pasta, "pc")).FullName, nome);
        File.WriteAllBytes(c, bytes);
        return c;
    }

    protected T Achar<T>(string nome) where T : Control => Janela.FindControl<T>(nome)!;
    protected string Texto(string nome) => Achar<TextBlock>(nome).Text ?? "";

    protected void Clicar(string nome) => Clicar(Achar<Button>(nome));
    protected static void Clicar(Button b)
    {
        Assert.True(b.IsEffectivelyEnabled, $"botao desligado: {b.Content}");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    protected async Task Ate(Func<bool> condicao, double segundos = 20, [CallerArgumentExpression(nameof(condicao))] string? oQue = null)
    {
        var fim = DateTime.UtcNow.AddSeconds(segundos);
        while (!condicao())
        {
            Assert.True(DateTime.UtcNow < fim, $"nao aconteceu: {oQue}\netapa: {Texto("Etapa")} / {Texto("Detalhe")}\n{Achar<TextBox>("Registro").Text}");
            await Task.Delay(30);
        }
    }

    protected bool Livre => Achar<TextBox>("Ip").IsEnabled;

    /// <summary>Guarda uma imagem da janela quando PSBBN_FOTOS aponta para uma pasta.</summary>
    protected void Foto(string nome)
    {
        if (Environment.GetEnvironmentVariable("PSBBN_FOTOS") is not { Length: > 0 } pasta) return;
        Directory.CreateDirectory(pasta);
        Janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, nome + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    public void Dispose()
    {
        Janela?.Close();
        Sistema.MotorFalso = null;
        try { Directory.Delete(Pasta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
