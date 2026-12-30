using System.Text.Json;
using System.Text.RegularExpressions;

namespace PsbbnManager.Tests;

public class SupportTests : IDisposable
{
    public void Dispose() => Lang.Use("en");

    [Theory]
    [InlineData(@"C:\Games\A Game.iso", "/mnt/c/Games/A Game.iso")]
    [InlineData(@"D:\", "/mnt/d")]
    [InlineData(@"\\server\share\a.iso", null)]
    public void PathOnWindows(string path, string? expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal(expected, Host.ToLinux(path));
    }

    [Theory]
    [InlineData("en", 4.7e9, "4.70 GB")]
    [InlineData("en", 210e6, "210 MB")]
    [InlineData("pt", 1.5e12, "1,5 TB")]
    public void Sizes(string language, double bytes, string expected)
    {
        Lang.Use(language);
        Assert.Equal(expected, Format.Size(bytes));
    }

    [Theory]
    [InlineData("en", 20, "less than 1 min")]
    [InlineData("pt", 20, "menos de 1 min")]
    [InlineData("en", 90, "2 min")]
    [InlineData("en", 6000, "1 h 40 min")]
    public void Times(string language, double seconds, string expected)
    {
        Lang.Use(language);
        Assert.Equal(expected, Format.Time(seconds));
    }

    [Fact]
    public void DiskList()
    {
        var d = MainWindow.ReadDiskList("""
            some warning
            [{"number":0,"name":"SSD","serial":"A1","bytes":1000204886016,"windows":true,"labels":["Windows"]},
             {"number":1,"name":"Stick","serial":"B2","bytes":8000000000,"windows":false,"labels":[]},
             {"number":2,"name":"PS2 drive","serial":"C3","bytes":500107862016,"windows":false,"labels":["","OPL"]}]
            """);
        Assert.Equal(["Windows drive", "Too small", "PSBBN found"], d.Select(x => x.Note));
        Assert.Equal([false, false, true], d.Select(x => x.Usable));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("Get-Disk : Access denied")]
    public void DiskListWithErrorIsEmpty(string output) => Assert.Empty(MainWindow.ReadDiskList(output));

    [Fact]
    public void EngineTravelsInsideTheProgram()
    {
        var before = Host.Data;
        Host.Data = Directory.CreateTempSubdirectory("psbbn-test-").FullName;
        try
        {
            Host.UnpackEngine();
            foreach (var n in new[] { "ps2-nbd.sh", "ps2-collection.sh", "ps2-details.sh", "ps2_disk.py", "bridge.py", "prepare.sh", "lima.yaml" })
                Assert.DoesNotContain((byte)'\r', File.ReadAllBytes(Host.EngineFile(n)));
        }
        finally { Directory.Delete(Host.Data, true); Host.Data = before; }
    }
}

/// <summary>Whoever adds a text finds out here that a translation is missing.</summary>
public partial class LanguageTests : IDisposable
{
    internal record Dictionaries(Dictionary<string, string> App, Dictionary<string, string> Engine);

    public void Dispose() => Lang.Use("en");

    static IEnumerable<(string File, string Text)> Sources(string folder, params string[] kinds) =>
        kinds.SelectMany(k => Directory.GetFiles(Path.Combine(Setup.Repository(), folder), k)).Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    internal static Dictionaries Read(string code) =>
        JsonSerializer.Deserialize<Dictionaries>(File.ReadAllText(Path.Combine(Setup.Repository(), "app", "Languages", code + ".json")), JsonSerializerOptions.Web)!;

    public static TheoryData<string> Codes => [.. Lang.All.Select(l => l.Code).Where(c => c != "en")];

    [GeneratedRegex("""\bT\("((?:[^"\\]|\\.)*)\x22""")] private static partial Regex InCode();
    [GeneratedRegex(@"\{l:T '([^']*)'\}")] private static partial Regex InXaml();
    [GeneratedRegex("""(?<![\w"-])(?:(?:die|ok|info|event stage|echo|printf '(?:  \[(?:ERROR|WARNING)\] |\s*Missing: )%s\\n') |problem=|missing\+=\()\x22""")] private static partial Regex InShell();
    [GeneratedRegex("""(?:die\(|print\(|event\("stage", )((?:\s*f?"(?:[^"\\]|\\.)*")+)""")] private static partial Regex InPython();
    [GeneratedRegex("""f?"((?:[^"\\]|\\.)*)\x22""")] private static partial Regex PythonPiece();
    [GeneratedRegex(@"\{\d\}")] private static partial Regex Placeholder();

    [Theory, MemberData(nameof(Codes))]
    public void EveryTextOfTheAppIsTranslated(string code)
    {
        var used = Sources("app", "*.cs").SelectMany(s => InCode().Matches(s.Text).Select(m => JsonSerializer.Deserialize<string>($"\"{m.Groups[1].Value}\"")!))
            .Concat(Sources("app", "*.axaml").SelectMany(s => InXaml().Matches(s.Text).Select(m => m.Groups[1].Value))).ToHashSet();
        Assert.True(used.Count > 150, $"only {used.Count} texts found");
        var app = Read(code).App;
        Assert.Equal([], used.Except(app.Keys));
        Assert.Equal([], app.Keys.Except(used));          // leftovers
    }

    [Theory, MemberData(nameof(Codes))]
    public void EveryMessageOfTheEngineIsTranslated(string code)
    {
        Lang.Use(code);
        var messages = EngineMessages().ToList();
        Assert.True(messages.Count > 130, $"only {messages.Count} messages found");
        Assert.Equal([], messages.Where(m => Lang.Engine("  [ OK ] " + m) == "  [ OK ] " + m));
    }

    [Theory, MemberData(nameof(Codes))]
    public void PlaceholdersMatch(string code)
    {
        var d = Read(code);
        foreach (var (key, value) in d.App.Concat(d.Engine))
            Assert.Equal(Placeholder().Matches(key).Select(m => m.Value).Order(), Placeholder().Matches(value).Select(m => m.Value).Order());
    }

    // The messages of the scripts, with a made-up value in place of each variable.
    static IEnumerable<string> EngineMessages()
    {
        foreach (var (_, text) in Sources("engine", "*.sh"))
        {
            var code = string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith('#') && !l.Contains("LOG_FILE\"")));
            foreach (Match m in InShell().Matches(code))
            {
                var s = ShellText(code, m.Index + m.Length);
                if (Regex.IsMatch(s, "[A-Za-z]{4}") && s is not ("python3-pyte" or "exfat")) yield return s;
            }
        }
        foreach (var (_, text) in Sources("engine", "ps2_disk.py"))
            foreach (Match m in InPython().Matches(text))
            {
                var s = string.Concat(PythonPiece().Matches(m.Groups[1].Value).Select(p => p.Groups[1].Value));
                s = Regex.Replace(Regex.Replace(s, @"\{(?:[^{}]|\{[^{}]*\})*\}", "9"), @"^\s*(\[[^\]]*\])?\s*|\s*(\\r)?$", "");
                if (Regex.IsMatch(s, "[A-Za-z]{3} ")) yield return s.EndsWith(':') ? s + " 9" : s;
            }
    }

    // What is inside the quotes that open just before `i`, with each $variable and $(command) turned into 9.
    static string ShellText(string code, int i)
    {
        var text = "";
        for (; i < code.Length && code[i] != '"'; i++)
        {
            if (code[i] != '$') { text += code[i]; continue; }
            text += '9';
            if (code[i + 1] is '(' or '{')
            {
                for (var depth = 0; ;) if (code[++i] is '(' or '{') depth++; else if (code[i] is ')' or '}' && --depth == 0) break;
            }
            else while (char.IsLetterOrDigit(code[i + 1]) || code[i + 1] is '_' or '*') i++;
        }
        return text;
    }

    [Theory]
    [InlineData("  [ERROR] The drive has errors. Run first: /mnt/c/x/ps2-nbd.sh repair IP", "  [ERRO] O disco tem erros. Run first: /mnt/c/x/ps2-nbd.sh repair IP")]
    [InlineData("  [ OK ] Speed: 0.6 MB/s", "  [ OK ] Velocidade: 0.6 MB/s")]
    [InlineData("  [ OK ] A Game: The Return: cover, screenshots, info", "  [ OK ] A Game: The Return: capa, fotos da tela, ficha")]
    [InlineData("         A Game: could not find background", "         A Game: não encontrei fundo")]
    [InlineData("  [ERROR] Could not create the shortcuts: A Game is incomplete. Try again; the backup of the table is in /x/y.gz",
                "  [ERRO] Não consegui criar os atalhos: A Game ficou incompleto. Tente de novo; o backup da tabela está em /x/y.gz")]
    [InlineData("         Missing: git, nbd module for Linux", "         Falta: git, módulo nbd do Linux")]
    [InlineData("something else from a tool", "something else from a tool")]
    public void EngineLinesInPortuguese(string line, string expected)
    {
        Lang.Use("pt");
        Assert.Equal(expected, Lang.Engine(line));
    }

    [Fact]
    public void EnglishStaysAsItIs()
    {
        Lang.Use("en");
        Assert.Equal("  [ OK ] No errors on the drive", Lang.Engine("  [ OK ] No errors on the drive"));
        Assert.Equal("Install", Lang.T("Install"));
    }

    [Fact]
    public void UnknownLanguageFallsBackToEnglish()
    {
        Lang.Use("xx");
        Assert.Equal("en", Lang.Current.Code);
    }
}
