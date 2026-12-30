using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Psbbn;

/// <summary>
/// Página "HD ligado no PC": as seis opções do instalador original, que só roda num
/// terminal. No Windows e no Linux ele aparece aqui dentro (motor/ponte.py); no Mac,
/// que tem versão própria do instalador, abre no Terminal.
/// </summary>
partial class Janela
{
    record Opcao(int N, string Nome, string Texto, bool Apaga = false);

    static readonly Opcao[] opcoes =
    [
        new(1, "Instalar PSBBN e HOSDMenu", "Do zero. Apaga o disco inteiro.", true),
        new(2, "Instalar só o HOSDMenu", "Do zero. Apaga o disco inteiro.", true),
        new(3, "Atualizar o sistema", "Mantém jogos e arquivos."),
        new(4, "Instalar jogos e apps", "Copia da pasta dos jogos e refaz a Coleção."),
        new(5, "Instalar música, filmes e fotos", "Copia das pastas music, movie e photo."),
        new(6, "Extras", "PS2 Linux, idioma, tela e botões."),
    ];

    const int Colunas = 110, Linhas = 45, AlturaLinha = 18;

    readonly List<TextBlock> linhasTela = [];
    Opcao opcao = opcoes[0];
    Disco? hd;
    bool hdNoLinux;               // o Windows soltou o disco: devolver no fim
    bool telaPausada;
    string saidaPasso = "";
    double larguraColuna;

    static bool Admin => Sistema.Atual != SO.Windows || Environment.IsPrivilegedProcess;
    bool PodeUsarDisco => Admin && (Sistema.Atual == SO.Mac || motorPronto);

    void IniciarDisco()
    {
        var windows = Sistema.Atual == SO.Windows;
        PrecisaAdmin.IsVisible = !Admin;
        LerDiscos.IsVisible = Admin;
        PainelDiscos.IsVisible = PainelPasta.IsVisible = windows;
        MenuDisco.Content = Sistema.Atual == SO.Mac ? "HD ligado no Mac" : "HD ligado no PC";
        DiscoTexto.Text = "As funções originais do PSBBN Definitive Project. Ligue o HD do PS2 no computador, " + Sistema.Atual switch
        {
            SO.Windows => "escolha o disco e depois o que fazer.",
            SO.Mac => "e clique em uma opção: o instalador original abre no Terminal, e lá você escolhe a mesma opção.",
            _ => "e clique em uma opção: o instalador pergunta qual é o disco.",
        };
        Pasta.Text = config.Pasta is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "PSBBN", "jogos");

        foreach (var o in opcoes)
        {
            var b = new Button
            {
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = o.Nome, FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = o.Texto, FontSize = 12, Foreground = o.Apaga ? Cores.Pincel("#F2A0A0") : Cores.Suave },
                    },
                },
            };
            b.Classes.Add("cartao");
            b.Click += (_, _) => Escolher(o);
            Opcoes.Children.Add(b);
        }

        LerDiscos.Click += async (_, _) => await ProcurarDiscos();
        ComoAdmin.Click += (_, _) =>
        {
            SalvarConfig();
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--disco") { UseShellExecute = true, Verb = "runas" }); }
            catch (System.ComponentModel.Win32Exception) { return; }      // a pessoa recusou a permissão
            Close();
        };
        EscolherPasta.Click += async (_, _) =>
        {
            var r = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Pasta com as subpastas DVD, CD, Ember, APPS..." });
            if (r.Count == 0) return;
            if (r[0].TryGetLocalPath() is not { } pasta || Sistema.ParaLinux(pasta) is null) { Avisar("Pasta dos jogos", "Escolha uma pasta num disco deste PC."); return; }
            Pasta.Text = pasta;
            SalvarConfig();
        };
        AbrirPasta.Click += (_, _) => { CriarPastas(); AbrirNoSistema(Pasta.Text!); };
        IniciarTela();
    }

    void CriarPastas()
    {
        foreach (var n in new[] { "DVD", "CD", "Ember", "POPS", "APPS", "music", "movie", "photo" }) Directory.CreateDirectory(Path.Combine(Pasta.Text!, n));
    }

    async void AoMostrarDisco()
    {
        if (Sistema.Atual == SO.Windows && Admin && Discos.ItemsSource is null) await ProcurarDiscos();
    }

    async Task ProcurarDiscos()
    {
        LerDiscos.IsEnabled = false;
        const string script = """
            [Console]::OutputEncoding = [Text.Encoding]::UTF8
            ConvertTo-Json -Compress @(Get-Disk | Sort-Object Number | ForEach-Object { @{
              n = $_.Number; nome = "$($_.FriendlyName)"; serie = "$($_.SerialNumber)".Trim(); bytes = [long]$_.Size; windows = [bool]($_.IsBoot -or $_.IsSystem)
              rotulos = @(Get-Partition -DiskNumber $_.Number -ErrorAction SilentlyContinue | Get-Volume -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FileSystemLabel)" }) } })
            """;
        var (_, saida) = await Processo.Consultar(new("powershell.exe", "-NoProfile", "-Command", script));
        LerDiscos.IsEnabled = modo == Modo.Livre;
        var lista = LerListaDeDiscos(saida);
        Discos.ItemsSource = lista;
        Discos.SelectedItem = lista.FirstOrDefault(d => d.Aviso == "PSBBN encontrado");
    }

    internal static List<Disco> LerListaDeDiscos(string json)
    {
        JsonArray? discos;
        try { discos = JsonNode.Parse(json[Math.Max(json.IndexOf('['), 0)..])?.AsArray(); }
        catch (JsonException) { return []; }
        return [.. (discos ?? []).Select(d =>
        {
            var (n, bytes, serie) = ((int)d!["n"]!, (long)d["bytes"]!, (string)d["serie"]!);
            var (aviso, cor, pode) = (bool)d["windows"]! ? ("Disco do Windows", Cores.Suave, false)
                : bytes < 31L << 30 ? ("Pequeno demais", Cores.Suave, false)
                : d["rotulos"]!.AsArray().Any(r => (string?)r == "OPL") ? ("PSBBN encontrado", Cores.Verde, true) : ("", Cores.Suave, true);
            return new Disco { Numero = n, Nome = (string)d["nome"]!, Serial = serie, Aviso = aviso, Cor = cor, Pode = pode,
                               Detalhe = $"Disco {n}    {Formato.Tamanho(bytes)}    Série {serie}" };
        })];
    }

    void Escolher(Opcao o)
    {
        opcao = o;
        hd = Discos.SelectedItem as Disco;
        if (Sistema.Atual == SO.Mac) { AbrirNoTerminal(); return; }
        var quem = "";
        if (Sistema.Atual == SO.Windows)
        {
            if (hd is null) { Avisar("Escolha o disco", "Selecione na lista o HD do PS2. Se ele não aparece, ligue-o no PC e clique em Procurar discos."); return; }
            if (hd.Serial.Length == 0 || hd.Serial.Any(char.IsWhiteSpace)) { Avisar("Este disco não serve", "O instalador original encontra o disco pelo número de série, e este adaptador não informa um válido."); return; }
            if (Sistema.ParaLinux(Pasta.Text!) is null) { Avisar("Pasta dos jogos", "Escolha uma pasta num disco deste PC."); return; }
            quem = $"{hd.Nome} ({hd.Detalhe})";
        }
        PerguntarAntes(o, quem);
    }

    void PerguntarAntes(Opcao o, string quem)
    {
        if (o.Apaga)
            Perguntar($"{o.Nome}: apagar o disco?", (quem.Length > 0 ? $"Tudo o que está em {quem} será apagado" : "Tudo o que está no disco que você escolher será apagado")
                + ", inclusive os jogos. Não há como desfazer.\n\nPara continuar, digite APAGAR.", "Apagar e instalar", Comecar, "APAGAR");
        else
            Perguntar(o.Nome, (quem.Length > 0 ? $"Disco: {quem}\n\n" : "") + (o.N == 4
                ? "Quando o instalador perguntar, escolha Adicionar. Sincronizar apaga do HD os jogos que não estão na pasta do PC, inclusive os instalados pela rede."
                : "O instalador original abre aqui dentro."), "Começar", Comecar);
    }

    // No Mac o instalador original roda direto, sem maquina virtual.
    void AbrirNoTerminal()
    {
        var arquivo = Path.Combine(Sistema.Dados, "instalador.command");
        File.WriteAllText(arquivo, $"""
            #!/bin/bash
            pasta="$HOME/PSBBN-Definitive-Project"
            [ -d "$pasta" ] || git clone --depth 1 {Sistema.SiteProjeto}.git "$pasta" || exit 1
            cd "$pasta" && git pull -q --ff-only
            exec ./PSBBN-Definitive-Patch.sh

            """);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(arquivo, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Process.Start("open", [arquivo]);
        Avisar("O instalador abriu no Terminal", $"No menu dele, escolha a opção {opcao.N} ({opcao.Nome})."
            + (opcao.N == 4 ? " Quando ele perguntar, escolha Adicionar: Sincronizar apaga do HD os jogos que não estão no Mac." : ""));
    }

    // Cada passo só começa se o anterior deu certo; o disco é sempre devolvido no fim.
    void DarPasso(string titulo, Comando comando, Action<int> seguinte)
    {
        TelaPergunta.Text = titulo;
        saidaPasso = "";
        Iniciar(comando, l => { if (l.Trim().Length > 0) { saidaPasso += l + "\n"; Registrar(l); } }, seguinte);
    }

    static Comando PowerShell(string comando) => new("powershell.exe", "-NoProfile", "-Command", comando);
    string Dispositivo => $@"\\.\PHYSICALDRIVE{hd!.Numero}";

    void Comecar()
    {
        modo = Modo.Pc;
        telaPausada = false;
        TelaPausar.Content = "Pausar";
        TelaTitulo.Text = opcao.Nome;
        TelaBarra.Value = 0;
        TelaPct.Text = "";
        TelaRespostas.Children.Clear();
        foreach (var l in linhasTela) l.Inlines!.Clear();
        DiscoEscolha.IsVisible = false;
        DiscoTela.IsVisible = true;
        TelaPausar.IsEnabled = TelaParar.IsEnabled = false;
        SalvarConfig();
        AtualizarBotoes();
        Registrar($"\n[{Agora}] {opcao.Nome}");
        DarPasso("Atualizando as ferramentas do PSBBN", Sistema.ComoRoot(["bash", "-c",
            $"cd {Sistema.Projeto} && git fetch -q origin main && git checkout -q main && git pull -q --ff-only"]), c =>
        {
            if (c != 0) { Encerrar("Não consegui atualizar as ferramentas. Confira a internet. Nada foi alterado no disco."); return; }
            if (Sistema.Atual != SO.Windows) { AbrirInstalador([], Encerrar); return; }
            CriarPastas();
            hdNoLinux = true;
            DarPasso("Tirando o disco do Windows", PowerShell($"Set-Disk {hd!.Numero} -IsOffline $true -ErrorAction SilentlyContinue"), _ =>
                DarPasso("Passando o disco para o Linux", new("wsl.exe", "-d", Sistema.Maquina, "--mount", Dispositivo, "--bare"), c =>
                {
                    if (c != 0 && !saidaPasso.Contains("WSL_E_DISK_ALREADY_ATTACHED")) DevolverDisco($"O Windows não deixou usar o disco. {saidaPasso.Trim()}");
                    else AbrirInstalador(["-wsl", hd.Serial, Sistema.ParaLinux(Pasta.Text!)!], DevolverDisco);
                }));
        });
    }

    void AbrirInstalador(string[] argumentos, Action<string> aoTerminar)
    {
        TelaPausar.IsEnabled = TelaParar.IsEnabled = true;
        TelaFoco.Focus();
        Iniciar(Sistema.Motor("ponte.py", [], ["--pasta", Sistema.Projeto, "--opcao", $"{opcao.N}", "--", "env", "SYS_LANG=por", "LANG=pt_BR.UTF-8",
                                                "./PSBBN-Definitive-Patch.sh", .. argumentos]), LerPonte,
            c => aoTerminar(c != 0 ? $"O instalador parou com um erro (saída {c})." : "Terminado."));
    }

    void DevolverDisco(string resultado)
    {
        hdNoLinux = false;
        TelaPausar.IsEnabled = TelaParar.IsEnabled = false;
        TelaRespostas.Children.Clear();
        DarPasso("Devolvendo o disco para o Windows", new("wsl.exe", "-d", Sistema.Maquina, "--unmount", Dispositivo), c =>
        {
            resultado += c != 0 && !saidaPasso.Contains("ERROR_FILE_NOT_FOUND")
                ? " O disco não foi devolvido: feche o programa e rode \"wsl --shutdown\" antes de desligar o HD." : " O disco já pode ser desligado.";
            DarPasso("Devolvendo o disco para o Windows", PowerShell($"Set-Disk {hd!.Numero} -IsOffline $false -ErrorAction SilentlyContinue"), _ => Encerrar(resultado));
        });
    }

    void RecuperarDisco()
    {
        if (hdNoLinux) DevolverDisco("Erro interno. Veja o Registro."); else Encerrar("Erro interno. Veja o Registro.");
    }

    void Encerrar(string texto)
    {
        modo = Modo.Livre;
        Registrar(texto);
        TelaPergunta.Text = texto;
        TelaPausar.IsEnabled = TelaParar.IsEnabled = false;
        TelaRespostas.Children.Clear();
        PorResposta("Voltar", () => { DiscoTela.IsVisible = false; DiscoEscolha.IsVisible = true; });
        AtualizarBotoes();
    }

    // Os testes entram por aqui: não têm disco para escolher.
    internal void ParaTeste_AbrirInstalador() { modo = Modo.Pc; DiscoEscolha.IsVisible = false; DiscoTela.IsVisible = true; AtualizarBotoes(); AbrirInstalador([], Encerrar); }
    internal void ParaTeste_PerguntarApagar() => PerguntarAntes(opcoes[0], "");

    // ------------------------------------------ quadro com o terminal do script original

    static readonly Dictionary<Key, string> teclas = new()
    {
        [Key.Enter] = "\r", [Key.Back] = "\x7f", [Key.Tab] = "\t", [Key.Escape] = "\x1b",
        [Key.Up] = "\x1b[A", [Key.Down] = "\x1b[B", [Key.Right] = "\x1b[C", [Key.Left] = "\x1b[D",
        [Key.Home] = "\x1b[H", [Key.End] = "\x1b[F", [Key.PageUp] = "\x1b[5~", [Key.PageDown] = "\x1b[6~", [Key.Delete] = "\x1b[3~",
    };

    void IniciarTela()
    {
        var fonte = this.TryFindResource("Mono", out var f) && f is FontFamily m ? m : FontFamily.Default;
        for (var n = 0; n < Linhas; n++)
        {
            var l = new TextBlock { FontFamily = fonte, FontSize = 14, Height = AlturaLinha, LineHeight = AlturaLinha, Foreground = Cores.Pincel("#DDE4F0"), Inlines = [] };
            linhasTela.Add(l);
            Tela.Children.Add(l);
        }
        var medida = new TextBlock { FontFamily = fonte, FontSize = 14, Text = new string('M', Colunas) };
        medida.Measure(Size.Infinity);
        Tela.Width = medida.DesiredSize.Width;
        larguraColuna = Tela.Width / Colunas;

        TelaFoco.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && teclas.TryGetValue(e.Key, out var t)) { Enviar(new() { ["texto"] = t }); e.Handled = true; }
        };
        TelaFoco.TextInput += (_, e) => { if (e.Text is [>= ' ', ..]) { Enviar(new() { ["texto"] = e.Text }); e.Handled = true; } };
        TelaFoco.PointerPressed += (_, e) => { TelaFoco.Focus(); EnviarMouse(e, 0); };
        TelaFoco.PointerWheelChanged += (_, e) => { EnviarMouse(e, e.Delta.Y > 0 ? 64 : 65); e.Handled = true; };
        TelaPausar.Click += (_, _) =>
        {
            telaPausada = !telaPausada;
            Enviar(new() { ["acao"] = telaPausada ? "pausar" : "continuar" });
            TelaPausar.Content = telaPausada ? "Retomar" : "Pausar";
        };
        TelaParar.Click += (_, _) => Perguntar("Interromper no meio?",
            "Parar durante uma gravação pode deixar a instalação incompleta. Se só quer esperar, use Pausar.", "Interromper", () =>
            {
                telaPausada = false;
                TelaPausar.Content = "Pausar";
                Enviar(new() { ["acao"] = "parar" });
            });
    }

    void Enviar(JsonObject mensagem) { if (modo == Modo.Pc) trabalho?.Processo.Enviar(mensagem.ToJsonString()); }

    void EnviarMouse(PointerEventArgs e, int botao)
    {
        var p = e.GetPosition(Tela);
        int x = (int)Math.Floor(p.X / larguraColuna), y = (int)Math.Floor(p.Y / AlturaLinha);
        if (x is >= 0 and < Colunas && y is >= 0 and < Linhas) Enviar(new() { ["mouse"] = new JsonArray(botao, x, y) });
    }

    void PorResposta(string rotulo, Action fazer)
    {
        var b = new Button { Content = rotulo, Margin = new(0, 0, 8, 0), MinWidth = 90 };
        b.Click += (_, _) => fazer();
        TelaRespostas.Children.Add(b);
    }

    void PorResposta(string rotulo, string texto) => PorResposta(rotulo, () =>
    {
        TelaRespostas.Children.Clear();
        TelaPergunta.Text = "";
        Enviar(new() { ["texto"] = texto });
        TelaFoco.Focus();
    });

    void LerPonte(string linha)
    {
        if (!linha.StartsWith('{')) { Registrar(linha); return; }
        var m = JsonNode.Parse(linha)!.AsObject();
        if (m["linhas"] is JsonObject mudou)
        {
            foreach (var (y, trechos) in mudou)
            {
                var destino = linhasTela[int.Parse(y)].Inlines!;
                destino.Clear();
                foreach (var t in trechos!.AsArray())
                {
                    var r = new Run((string)t![0]!);
                    if ((string)t[1]! is { Length: > 0 } cor) r.Foreground = Cores.Pincel(cor);
                    if ((string)t[2]! is { Length: > 0 } fundo) r.Background = Cores.Pincel(fundo);
                    destino.Add(r);
                }
            }
            TelaBarra.Value = (double?)m["pct"] ?? 0;
            TelaPct.Text = m["pct"] is { } pct ? $"{pct}%" : "";
            TelaRespostas.Children.Clear();
            TelaPergunta.Text = "";
        }
        if (m["pergunta"] is not JsonObject q) return;
        TelaRespostas.Children.Clear();
        TelaPergunta.Text = (string?)q["texto"] ?? "";
        var escolhas = q["opcoes"]?.AsArray().Select(o => (string)o!).ToArray() ?? [];
        switch ((string)q["tipo"]!)
        {
            case "sn": PorResposta("Sim", escolhas[0] + "\r"); PorResposta("Não", escolhas[1] + "\r"); break;
            case "numero": foreach (var o in escolhas) PorResposta(o, o + "\r"); break;
            case "tecla": PorResposta("Continuar", "\r"); break;
            case "texto": TelaPergunta.Text += "  (clique no quadro, digite e tecle Enter)"; break;
            case "livre" when (bool?)q["mouse"] == true: TelaPergunta.Text = "Use o mouse e a rodinha direto no quadro."; break;
        }
    }
}
