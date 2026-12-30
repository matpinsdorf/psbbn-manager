using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PsbbnManager;

static class Palette
{
    static readonly Dictionary<string, IBrush> brushes = [];     // before the colors, which already use it

    public static readonly IBrush Text = Brush("#E6ECF7"), Muted = Brush("#93A1BC"), Blue = Brush("#7FA8FF"),
        Green = Brush("#4CC38A"), Yellow = Brush("#E5B454"), Red = Brush("#F26D6D");

    public static IBrush Brush(string color)
    {
        if (!brushes.TryGetValue(color, out var b)) brushes[color] = b = Avalonia.Media.Brush.Parse(color).ToImmutable();
        return b;
    }
}

static class Format
{
    public static string Size(double bytes) => bytes switch
    {
        >= 1e12 => Lang.Number(bytes / 1e12) + " TB",
        >= 1e9 => Lang.Number(bytes / 1e9, "0.00") + " GB",
        _ => Lang.Number(bytes / 1e6, "0") + " MB",
    };

    public static string Time(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 1e8));
        if (t.TotalHours >= 1) return $"{Math.Floor(t.TotalHours)} h {t.Minutes:00} min";
        return t.TotalMinutes >= 1 ? $"{Math.Ceiling(t.TotalMinutes)} min" : Lang.T("less than 1 min");
    }
}

enum GameState { None, Waiting, Queued, Copying, Done, Duplicate, Paused, Interrupted, Failed }

/// <summary>A game, in the queue on the PC or in the list of the PS2.</summary>
class Game : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    string folder = "DVD";
    GameState state;
    int? percent;

    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public long Bytes { get; init; }
    public string Size => Bytes >= 1e9 ? Lang.Number(Bytes / 1e9) + " GB" : Format.Size(Bytes);

    /// <summary>DVD, CD (OPL folders) or EMBER (PS1).</summary>
    public string Folder { get => folder; set { folder = value; Changed(nameof(Kind)); } }
    public string Kind => folder == "EMBER" ? "PS1" : "PS2 " + folder;

    public GameState State { get => state; set { state = value; percent = null; Changed(nameof(Status)); Changed(nameof(Color)); } }
    public int Percent { set { percent = value; Changed(nameof(Status)); } }
    public bool Finished => state is GameState.Done or GameState.Duplicate;

    public string Status => state switch
    {
        GameState.Waiting => Lang.T("Waiting"),
        GameState.Queued => Lang.T("Queued"),
        GameState.Copying => percent is { } p ? $"{p}%" : Lang.T("Copying"),
        GameState.Done => Lang.T("Done"),
        GameState.Duplicate => Lang.T("Already on the PS2"),
        GameState.Paused => Lang.T("Paused"),
        GameState.Interrupted => Lang.T("Interrupted"),
        GameState.Failed => Lang.T("Failed"),
        _ => "",
    };

    public IBrush Color => state switch
    {
        GameState.Copying => Palette.Blue,
        GameState.Done => Palette.Green,
        GameState.Duplicate or GameState.Paused => Palette.Yellow,
        GameState.Interrupted or GameState.Failed => Palette.Red,
        _ => Palette.Muted,
    };

    public Bitmap? Cover { get; private set; }

    /// <summary>Keeps a small copy of the image in memory. Without it, the list shows the console.</summary>
    public async void LoadCover(string file)
    {
        try
        {
            Cover = await Task.Run(() => { using var f = File.OpenRead(file); return Bitmap.DecodeToHeight(f, 160); });
            Changed(nameof(Cover));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { }
    }

    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A drive attached to this computer (Windows only).</summary>
class Disk
{
    public int Number { get; init; }
    public string Name { get; init; } = "";
    public string Serial { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Note { get; init; } = "";
    public IBrush Color { get; init; } = Palette.Muted;
    public bool Usable { get; init; } = true;
}
