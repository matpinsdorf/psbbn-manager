using System.ComponentModel;
using System.Globalization;
using Avalonia.Media;

namespace Psbbn;

static class Cores
{
    static readonly Dictionary<string, IBrush> pinceis = [];     // antes das cores, que ja o usam

    public static readonly IBrush Texto = Pincel("#E6ECF7"), Suave = Pincel("#93A1BC"), Azul = Pincel("#7FA8FF"),
        Verde = Pincel("#4CC38A"), Amarela = Pincel("#E5B454"), Vermelha = Pincel("#F26D6D");

    public static IBrush Pincel(string cor)
    {
        if (!pinceis.TryGetValue(cor, out var p)) pinceis[cor] = p = Brush.Parse(cor).ToImmutable();
        return p;
    }
}

static class Formato
{
    static readonly NumberFormatInfo virgula = new() { NumberDecimalSeparator = "," };

    public static string Numero(double n, string formato = "0.0") => n.ToString(formato, virgula);

    public static string Tamanho(double bytes) => bytes switch
    {
        >= 1e12 => Numero(bytes / 1e12) + " TB",
        >= 1e9 => Numero(bytes / 1e9, "0.00") + " GB",
        _ => Numero(bytes / 1e6, "0") + " MB",
    };

    public static string Tempo(double segundos)
    {
        var t = TimeSpan.FromSeconds(Math.Clamp(segundos, 0, 1e8));
        if (t.TotalHours >= 1) return $"{Math.Floor(t.TotalHours)} h {t.Minutes:00} min";
        return t.TotalMinutes >= 1 ? $"{Math.Ceiling(t.TotalMinutes)} min" : "menos de 1 min";
    }
}

/// <summary>Um jogo, na fila do PC ou na lista do PS2.</summary>
class Item : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    string pasta = "DVD", estado = "";
    IBrush cor = Cores.Suave;

    public string Nome { get; init; } = "";
    public string Caminho { get; init; } = "";
    public long Bytes { get; init; }
    public string Tamanho => Bytes >= 1e9 ? Formato.Numero(Bytes / 1e9) + " GB" : Formato.Tamanho(Bytes);

    /// <summary>DVD, CD (pastas do OPL) ou EMBER (PS1).</summary>
    public string Pasta { get => pasta; set { pasta = value; Mudou(nameof(Pasta)); Mudou(nameof(Tipo)); } }
    public string Tipo => pasta == "EMBER" ? "PS1" : "PS2 " + pasta;
    public string Estado { get => estado; set { estado = value; Mudou(nameof(Estado)); } }
    public IBrush Cor { get => cor; private set { cor = value; Mudou(nameof(Cor)); } }

    public bool Feito => estado is "Pronto" or "Já está no PS2";

    public void Marcar(string texto, IBrush novaCor) { Estado = texto; Cor = novaCor; }

    void Mudou(string nome) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nome));
}

/// <summary>Um disco ligado neste computador (só no Windows).</summary>
class Disco
{
    public int Numero { get; init; }
    public string Nome { get; init; } = "";
    public string Serial { get; init; } = "";
    public string Detalhe { get; init; } = "";
    public string Aviso { get; init; } = "";
    public IBrush Cor { get; init; } = Cores.Suave;
    public bool Pode { get; init; } = true;
}
