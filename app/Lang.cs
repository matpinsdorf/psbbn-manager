using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Markup.Xaml;

namespace PsbbnManager;

/// <summary>
/// The app and the engine are written in English. Each other language is a dictionary in
/// Languages/CODE.json; to add one, create the file and list it in <see cref="All"/>.
/// </summary>
static partial class Lang
{
    public record Language(string Code, string Name) { public override string ToString() => Name; }

    public static readonly Language[] All = [new("en", "English"), new("pt", "Português")];

    /// <summary>"engine" has the messages of the scripts, with {0}, {1}... for what varies.</summary>
    record Dictionaries(Dictionary<string, string> App, Dictionary<string, string> Engine);

    static Dictionaries words = new([], []);
    static List<(Regex Pattern, string Text)> templates = [];
    static NumberFormatInfo numbers = NumberFormatInfo.InvariantInfo;

    public static Language Current { get; private set; } = All[0];

    public static void Use(string? code)
    {
        Current = All.FirstOrDefault(l => l.Code == code) ?? All[0];
        words = new([], []);
        numbers = new NumberFormatInfo { NumberDecimalSeparator = Current.Code == "pt" ? "," : "." };
        if (Current.Code != "en")
        {
            using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("languages/" + Current.Code)!;
            words = JsonSerializer.Deserialize<Dictionaries>(file, JsonSerializerOptions.Web)!;
        }
        templates = [.. words.Engine.Where(w => w.Key.Contains("{0}")).Select(w =>
            (new Regex("^" + Placeholder().Replace(Regex.Escape(w.Key), "(.+)") + "$"), w.Value))];
    }

    // Regex.Escape turns "{0}" into "\{0}".
    [GeneratedRegex(@"\\\{\d\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"^(\s*)(\[[^\]]+\])?(\s*)(.*?)(\s+Run(?: first)?: .+)?$")] private static partial Regex EngineLine();

    public static string T(string text) => words.App.GetValueOrDefault(text, text);
    public static string T(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, T(text), values);

    public static string Number(double n, string format = "0.0") => n.ToString(format, numbers);

    /// <summary>A line written by the scripts. What is not in the dictionary stays as it came.</summary>
    public static string Engine(string line)
    {
        if (words.Engine.Count == 0 || EngineLine().Match(line) is not { Success: true } m) return line;
        return m.Groups[1].Value + Message(m.Groups[2].Value) + m.Groups[3].Value + Message(m.Groups[4].Value) + m.Groups[5].Value;
    }

    static string Message(string text)
    {
        if (text.Length == 0) return text;
        if (words.Engine.TryGetValue(text, out var exact)) return exact;
        foreach (var (pattern, target) in templates)
            if (pattern.Match(text) is { Success: true } m)
                return string.Format(target, [.. m.Groups.Values.Skip(1).Select(g => Part(g.Value))]);
        return text;
    }

    // What fills a template may itself be a message, or a list such as "cover, screenshots".
    static string Part(string text)
    {
        var parts = text.Split(", ");
        return parts.Any(words.Engine.ContainsKey) ? string.Join(", ", parts.Select(p => words.Engine.GetValueOrDefault(p, p))) : Message(text);
    }
}

/// <summary>Translated text in XAML: {l:T 'Test connection'}</summary>
class TExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services) => Lang.T(text);
}
