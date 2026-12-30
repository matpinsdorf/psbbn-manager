using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace PsbbnManager;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(desktop.Args?.Contains("--drive") == true);
            // A bug in the window must not take the program down in the middle of a write.
            Dispatcher.UIThread.UnhandledException += (_, e) => { ((MainWindow)desktop.MainWindow).UnexpectedError(e.Exception); e.Handled = true; };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
