using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using PsbbnManager;
using PsbbnManager.Tests;

[assembly: AvaloniaTestApplication(typeof(Setup))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PsbbnManager.Tests;

static class Setup
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static string Repository([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}

/// <summary>A real window (without a screen), with its own data folder and a pretend engine.</summary>
public abstract class TestBase : IDisposable
{
    // On the Mac, Linux only sees the home folder, and the temporary one is outside of it.
    protected readonly string Folder = OperatingSystem.IsMacOS()
        ? Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $".psbbn-test-{Guid.NewGuid():N}")).FullName
        : Directory.CreateTempSubdirectory("psbbn-test-").FullName;
    private protected MainWindow Window = null!;

    protected TestBase(bool fakeEngine = true)
    {
        Host.Data = Folder;
        Finder.Find = (_, _) => Task.FromResult<System.Net.IPAddress?>(null);      // the tests do not search the real network
        Host.FakeEngine = fakeEngine ? (script, args) =>
            new(OperatingSystem.IsWindows() ? "python" : "python3", [Path.Combine(AppContext.BaseDirectory, "fake_engine.py"), Folder, script, .. args]) : null;
    }

    protected void Open() { Window = new MainWindow(); Window.Show(); }

    protected void Behave(string mode) => File.WriteAllText(Path.Combine(Folder, "mode"), mode);

    protected string MakeFile(string name, byte[] bytes)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(Folder, "pc")).FullName, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    protected T Find<T>(string name) where T : Control => Window.FindControl<T>(name)!;
    protected string Text(string name) => Find<TextBlock>(name).Text ?? "";

    protected void Click(string name) => Click(Find<Button>(name));
    protected static void Click(Button b)
    {
        Assert.True(b.IsEffectivelyEnabled, $"button is off: {b.Content}");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    protected async Task Until(Func<bool> condition, double seconds = 20, [CallerArgumentExpression(nameof(condition))] string? what = null)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, $"did not happen: {what}\nstage: {Text("Stage")} / {Text("Detail")}\n{Find<TextBox>("Log").Text}");
            await Task.Delay(30);
        }
    }

    protected bool Idle => Find<TextBox>("Address").IsEnabled;

    /// <summary>Keeps an image of the window when PSBBN_SCREENSHOTS points to a folder.</summary>
    protected void Screenshot(string name)
    {
        if (Environment.GetEnvironmentVariable("PSBBN_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    public void Dispose()
    {
        Window?.Close();
        Host.FakeEngine = null;
        Finder.Find = Finder.Search;
        Lang.Use("en");
        try { Directory.Delete(Folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
