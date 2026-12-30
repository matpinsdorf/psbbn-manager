using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Psbbn;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var janela = new Janela(desktop.Args?.Contains("--disco") == true);
            // Um defeito na janela não pode derrubar o programa no meio de uma gravação.
            Dispatcher.UIThread.UnhandledException += (_, e) => { janela.ErroInesperado(e.Exception); e.Handled = true; };
            desktop.MainWindow = janela;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
