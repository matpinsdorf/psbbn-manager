using System.Text.Json;

namespace Psbbn;

class Config
{
    public string Ip { get; set; } = "";
    public bool Colecao { get; set; } = true;
    public bool Widescreen { get; set; } = true;
    public bool Vmc { get; set; }
    public string? Pasta { get; set; }
    public string? Backups { get; set; }
    public bool Reparar { get; set; }
    public bool Pausada { get; set; }
    public List<NaFila> Fila { get; set; } = [];

    public class NaFila
    {
        public string Caminho { get; set; } = "";
        public string Pasta { get; set; } = "DVD";
        public bool Pausado { get; set; }
    }

    static readonly JsonSerializerOptions opcoes = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    static string Arquivo => Path.Combine(Sistema.Dados, "config.json");

    public static Config Ler()
    {
        try { return JsonSerializer.Deserialize<Config>(File.ReadAllText(Arquivo), opcoes) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }

    public void Salvar()
    {
        var novo = Arquivo + ".novo";
        File.WriteAllText(novo, JsonSerializer.Serialize(this, opcoes));
        File.Move(novo, Arquivo, true);
    }
}
