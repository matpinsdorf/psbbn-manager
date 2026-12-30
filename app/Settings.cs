using System.Text.Json;

namespace PsbbnManager;

class Settings
{
    public string Language { get; set; } = "en";
    public string Address { get; set; } = "";
    public bool GameCollection { get; set; } = true;
    public bool Widescreen { get; set; } = true;
    public bool VirtualCards { get; set; }
    public string? GamesFolder { get; set; }
    public string? BackupsFolder { get; set; }
    public bool RepairFirst { get; set; }
    public bool Paused { get; set; }
    public List<QueuedGame> Queue { get; set; } = [];

    public class QueuedGame
    {
        public string Path { get; set; } = "";
        public string Folder { get; set; } = "DVD";
        public bool Paused { get; set; }
    }

    static readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    static string FilePath => Path.Combine(Host.Data, "settings.json");

    public static Settings Read()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), options) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }

    public void Save()
    {
        var fresh = FilePath + ".new";
        File.WriteAllText(fresh, JsonSerializer.Serialize(this, options));
        File.Move(fresh, FilePath, true);
    }
}
