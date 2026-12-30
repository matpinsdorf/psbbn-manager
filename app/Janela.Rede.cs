using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Psbbn;

/// <summary>Página "PS2 pela rede": a fila de jogos e as ações no disco dentro do console.</summary>
partial class Janela
{
    readonly ObservableCollection<Item> fila = [], jogos = [];

    List<Item> rodando = [];      // itens da fila que esta execução está copiando
    Item? atual;
    bool reparar;                 // a última cópia caiu: reparar antes de retomar
    bool pausada, pausando, podePausar;
    bool completando;             // baixando artes e pondo na Coleção
    bool faltaCompletar;          // parou nessa parte: os jogos já foram
    bool pedeReparo;
    int erros;
    string ultimoErro = "";
    DateTime etapaDesde;
    bool semProgresso;

    static string ArquivoFila => Path.Combine(Sistema.Dados, "fila.txt");
    static string ArquivoPausa => Path.Combine(Sistema.Dados, "pausar");

    [GeneratedRegex(@"^\d{1,3}(\.\d{1,3}){3}$")] private static partial Regex Ipv4();
    [GeneratedRegex(@"^@@ (\w+) ?(.*)$")] private static partial Regex Evento();
    [GeneratedRegex(@"\[ERRO\]\s*(.+)$")] private static partial Regex Erro();
    [GeneratedRegex(@"\s*Rode( antes)?:.*$")] private static partial Regex Dica();
    [GeneratedRegex("""^\s*FILE\s+"?(.+?)"?\s+\w+\s*$""", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex FaixaCue();

    void IniciarRede()
    {
        Fila.ItemsSource = fila;
        Jogos.ItemsSource = jogos;
        Ip.Text = config.Ip;
        NaColecao.IsChecked = config.Colecao;
        Widescreen.IsChecked = config.Widescreen;
        Vmc.IsChecked = config.Vmc;

        foreach (var g in config.Fila.Where(g => File.Exists(g.Caminho)).ToList())
        {
            if (PorNaFila(g.Caminho) is not { } i) continue;
            i.Pasta = g.Pasta;
            if (g.Pausado) i.Marcar("Pausado", Cores.Amarela);
        }
        pausada = config.Pausada && fila.Count > 0;
        reparar = config.Reparar && fila.Count > 0;
        if (pausada) Situar("Há uma cópia pausada", "Abra o servidor NBD no PS2 e clique em Retomar.", Cores.Amarela);

        Testar.Click += (_, _) => { if (LerIp() is not null) { jogos.Clear(); Agir("testar", "Conexão boa com o PS2", "A leitura é confiável. Já pode clicar em Completar jogos ou em Instalar."); } };
        Listar.Click += (_, _) => { if (LerIp() is not null) { jogos.Clear(); Agir("listar", "Lista de jogos lida"); } };
        Completar.Click += (_, _) => CompletarJogos();
        Reparar.Click += (_, _) => { reparar = false; Agir("reparar", "Disco conferido e sem erros"); };
        Limpar.Click += (_, _) => Perguntar("Apagar cópias incompletas?",
            "Apaga do PS2 o pedaço já copiado dos jogos pausados ou interrompidos. Os jogos completos não são tocados.", "Apagar", () =>
            {
                pausada = false;
                foreach (var i in fila.Where(i => i.Estado is "Pausado" or "Interrompido")) i.Marcar("Aguardando", Cores.Suave);
                Agir("limpar", "Cópias incompletas apagadas");
            });
        Acao.Click += (_, _) => AoClicarAcao();
        Remover.Click += (_, _) =>
        {
            foreach (var i in Fila.SelectedItems!.OfType<Item>().ToList()) fila.Remove(i);
            if (!fila.Any(i => i.Estado == "Pausado")) pausada = false;
            AtualizarBotoes();
            SalvarConfig();
        };
        Adicionar.Click += async (_, _) =>
        {
            var arquivos = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Escolha os jogos",
                AllowMultiple = true,
                FileTypeFilter = [new("Jogos de PS2 e PS1") { Patterns = ["*.iso", "*.zso", "*.cue", "*.ISO", "*.ZSO", "*.CUE"] }],
            });
            AdicionarJogos(arquivos.Select(a => a.TryGetLocalPath()).OfType<string>());
        };

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles() is not { } soltos) return;
            MenuRede.IsChecked = true;
            AdicionarJogos(soltos.Select(a => a.TryGetLocalPath()).OfType<string>());
        });
    }

    // ------------------------------------------------------------------- situação

    void Situar(string etapa, string detalhe = " ", IBrush? cor = null)
    {
        Etapa.Text = etapa;
        Etapa.Foreground = cor ?? Cores.Texto;
        Detalhe.Text = detalhe;
        etapaDesde = DateTime.UtcNow;
        semProgresso = string.IsNullOrWhiteSpace(detalhe);
    }

    // Etapa sem porcentagem: o contador mostra que o programa não travou.
    void ContarEspera()
    {
        var s = (int)(DateTime.UtcNow - etapaDesde).TotalSeconds;
        if (s >= 2) Detalhe.Text = $"Trabalhando há {s} s. " + (modo == Modo.Preparo ? "Isso só acontece uma vez." : "O PS2 responde devagar, é normal demorar.");
    }

    void AtualizarBotoes()
    {
        var livre = modo == Modo.Livre;
        foreach (var b in new Control[] { Testar, Completar, Reparar, Limpar, Listar }) b.IsEnabled = livre && motorPronto;
        foreach (var b in new Control[] { Remover, Ip, NaColecao, Widescreen, Vmc, Preparar, LerDiscos, EscolherPasta, ComoAdmin }) b.IsEnabled = livre;
        Opcoes.IsEnabled = livre && PodeUsarDisco;

        var pendentes = fila.Count(i => !i.Feito);
        FilaVazia.IsVisible = fila.Count == 0;
        TituloFila.Text = pendentes > 0 ? $"Fila ({pendentes})" : "Fila";
        TituloJogos.Text = jogos.Count > 0 ? $"Jogos no PS2 ({jogos.Count})" : "Jogos no PS2";
        if (modo == Modo.Fila)
        {
            Acao.Content = pausando ? "Pausando" : "Pausar";
            Acao.IsEnabled = podePausar && !pausando;
        }
        else
        {
            Acao.Content = reparar ? "Reparar e retomar" : pausada ? "Retomar" : faltaCompletar && pendentes == 0 ? "Completar" : "Instalar";
            Acao.IsEnabled = livre && motorPronto && (pendentes > 0 || faltaCompletar);
        }
    }

    // ----------------------------------------------------------- conversa com o motor

    void RodarRede(Modo novo, Action<int> aoTerminar, params string[] comando)
    {
        modo = novo;
        ultimoErro = "";
        podePausar = pausando = completando = false;
        Barra.Value = 0;
        File.Delete(ArquivoPausa);
        Situar(Sistema.Atual == SO.Linux ? "Começando" : "Abrindo o Linux");
        Registrar($"\n[{Agora}] {string.Join(' ', comando)}");
        static string Liga(CheckBox c) => c.IsChecked == true ? "1" : "0";
        var motor = Sistema.Motor("ps2-nbd.sh",
            [$"PSBBN_PAUSA={Sistema.ParaLinux(ArquivoPausa)}", $"PSBBN_NBD_BACKUP={Sistema.ParaLinux(PastaBackups)}",
             $"PSBBN_COLECAO={Liga(NaColecao)}", $"PSBBN_WIDESCREEN={Liga(Widescreen)}", $"PSBBN_VMC={Liga(Vmc)}"], comando);
        Iniciar(motor, LerRede, codigo =>
        {
            modo = Modo.Livre;
            aoTerminar(codigo);
            SalvarConfig();
            if (fecharDepois && modo == Modo.Livre) Close();
        });
        AtualizarBotoes();
    }

    void LerRede(string linha)
    {
        if (Evento().Match(linha) is not { Success: true } e)
        {
            if (linha.Trim().Length > 0) Registrar(linha);
            if (Erro().Match(linha) is { Success: true } erro)
            {
                // O comando do terminal não serve aqui: o botão faz o mesmo.
                ultimoErro = erro.Groups[1].Value;
                if (ultimoErro.Contains(" reparar ")) { pedeReparo = true; ultimoErro = Dica().Replace(ultimoErro, ""); }
            }
            return;
        }
        var valor = e.Groups[2].Value;
        switch (e.Groups[1].Value)
        {
            case "etapa":
                Situar(valor);
                Barra.Value = 0;
                podePausar = modo == Modo.Fila && valor.StartsWith("Copiando");
                AtualizarBotoes();
                break;
            case "completando":
                completando = valor == "1";
                break;
            case "jogo":
                var partes = valor.Split(' ', 2);
                MarcarJogo(rodando[int.Parse(partes[0])], partes[1]);
                break;
            case "progresso":
                MostrarProgresso([.. valor.Split(' ').Select(long.Parse)]);
                break;
            case "item":
                var campos = valor.Split('|', 3);
                PorNoPS2(campos[2], campos[0], long.Parse(campos[1]));
                break;
        }
    }

    void MarcarJogo(Item item, string estado)
    {
        switch (estado)
        {
            case "copiando": atual = item; item.Marcar("Copiando", Cores.Azul); Fila.ScrollIntoView(item); break;
            case "pronto": item.Marcar("Pronto", Cores.Verde); PorNoPS2(item.Nome, item.Pasta, item.Bytes); break;
            case "repetido": item.Marcar("Já está no PS2", Cores.Amarela); break;
            case "pausado": item.Marcar("Pausado", Cores.Amarela); break;
            case "interrompido": item.Marcar("Interrompido", Cores.Vermelha); break;
            case "erro": item.Marcar("Falhou", Cores.Vermelha); erros++; break;
        }
        if (estado != "copiando") atual = null;
    }

    void MostrarProgresso(long[] n)
    {
        long feito = n[0], total = n[1];
        if (total <= 0) return;
        semProgresso = false;
        Barra.Value = 1000.0 * feito / total;
        if (n.Length < 3)
        {
            Detalhe.Text = total > 100_000 ? $"{Formato.Tamanho(feito)} de {Formato.Tamanho(total)}" : $"{feito} de {total}";
            return;
        }
        if (atual is not null) atual.Estado = $"{100 * feito / total}%";
        var texto = $"{Formato.Tamanho(feito)} de {Formato.Tamanho(total)}";
        if (feito >= total) texto += "    Conferindo a cópia";
        else if (n[2] > 0) texto += $"    {Formato.Numero(n[2] / 1e6)} MB/s    Falta {Formato.Tempo((total - feito) / (double)n[2])}";
        var depois = rodando.Count(i => i.Estado == "Na fila");
        if (depois > 0) texto += $"    Depois deste: {depois}";
        Detalhe.Text = texto;
    }

    void PorNoPS2(string nome, string pasta, long bytes)
    {
        nome = Path.GetExtension(nome).ToLowerInvariant() is ".iso" or ".zso" or ".cue" ? nome[..^4] : nome;
        if (!jogos.Any(j => j.Nome == nome && j.Pasta == pasta)) jogos.Add(new Item { Nome = nome, Pasta = pasta, Bytes = bytes });
    }

    // ---------------------------------------------------------------------- ações

    string? LerIp()
    {
        // Aceita o endereço copiado com a porta, como aparece no RiptOPL.
        var ip = (Ip.Text ?? "").Trim().Replace(":10809", "");
        if (Ipv4().IsMatch(ip)) { Ip.Text = ip; return ip; }
        Avisar("Endereço do PS2", "Digite o endereço que aparece no RiptOPL, só os números. Exemplo: 192.168.0.10");
        return null;
    }

    void Agir(string acao, string certo, string dica = " ")
    {
        if (LerIp() is not { } ip) return;
        pedeReparo = false;
        RodarRede(Modo.Rede, c => Concluir(c, certo, dica), acao, ip);
    }

    // Fim das ações simples: mostra o resultado e lembra se o disco precisa de reparo.
    void Concluir(int codigo, string certo, string dica = " ")
    {
        if (codigo == 0)
        {
            Situar(certo, dica, Cores.Verde);
            Barra.Value = 1000;
            return;
        }
        var erro = ultimoErro.Length > 0 ? ultimoErro : codigo is 126 or 127 && Sistema.Atual == SO.Linux
            ? "Sem a senha de administrador, não dá para usar o disco." : $"Saída {codigo}. Veja o Registro.";
        Situar("Não deu certo", erro + (pedeReparo ? " Clique em Reparar disco." : ""), Cores.Vermelha);
    }

    // Artes, ficha, widescreen e Coleção de todos os jogos que estão no PS2.
    void CompletarJogos()
    {
        if (LerIp() is not { } ip) return;
        pedeReparo = false;
        RodarRede(Modo.Rede, c =>
        {
            faltaCompletar = c != 0 && completando;
            reparar |= faltaCompletar;
            Concluir(c, "Todos os jogos estão completos");
        }, "completar", ip);
    }

    void PedirPausa()
    {
        File.WriteAllText(ArquivoPausa, "");
        pausando = true;
        AtualizarBotoes();
    }

    void AoClicarAcao()
    {
        if (modo == Modo.Fila) PedirPausa();
        else if (reparar)
        {
            if (LerIp() is not { } ip) return;
            pedeReparo = false;
            RodarRede(Modo.Rede, c =>
            {
                if (c != 0) { Concluir(c, ""); return; }
                reparar = false;
                Continuar();
            }, "reparar", ip);
        }
        else Continuar();

        void Continuar() { if (fila.Any(i => !i.Feito)) CopiarFila(); else CompletarJogos(); }
    }

    void CopiarFila()
    {
        if (LerIp() is not { } ip) return;
        foreach (var i in fila.Where(i => i.Feito).ToList()) fila.Remove(i);
        // O jogo pausado vai primeiro: assim o índice já guardado do disco serve.
        rodando = [.. fila.OrderBy(i => i.Estado != "Pausado")];
        if (rodando.Count == 0) { AtualizarBotoes(); return; }
        var lista = new StringBuilder();
        foreach (var i in rodando) { i.Marcar("Na fila", Cores.Suave); lista.Append($"{i.Pasta}|{Sistema.ParaLinux(i.Caminho)}\n"); }
        File.WriteAllText(ArquivoFila, lista.ToString());
        pausada = pedeReparo = false;
        erros = 0;
        atual = null;
        RodarRede(Modo.Fila, AoTerminarFila, "fila", ip, Sistema.ParaLinux(ArquivoFila)!);
    }

    void AoTerminarFila(int codigo)
    {
        var prontos = rodando.Count(i => i.Estado == "Pronto");
        if (atual is not null) { atual.Marcar("Interrompido", Cores.Vermelha); atual = null; }
        var caiu = rodando.Any(i => i.Estado == "Interrompido");
        faltaCompletar = codigo is not (0 or 75) && completando;
        reparar = codigo != 75 && (caiu || pedeReparo || faltaCompletar);
        if (codigo == 75)
        {
            pausada = true;
            Situar("Pausado", "O PS2 já foi liberado e pode até ser desligado. Para continuar, abra o servidor NBD e clique em Retomar.", Cores.Amarela);
        }
        else if (codigo == 0) Concluir(0, prontos == 1 ? "1 jogo instalado" : $"{prontos} jogos instalados");
        else if (faltaCompletar)
            Situar("Jogos instalados, mas faltou completar", $"{ultimoErro} Os jogos já funcionam. Abra de novo o servidor NBD no PS2 e clique em Reparar e retomar para terminar as artes e a Coleção.", Cores.Amarela);
        else if (reparar)
            Situar("A cópia parou no meio", $"{ultimoErro} Abra de novo o servidor NBD no PS2 e clique em Reparar e retomar: a cópia continua de onde parou.", Cores.Vermelha);
        else
        {
            Concluir(codigo, "");
            if (prontos > 0) Etapa.Text = $"Instalados: {prontos}. Nem tudo deu certo";
            if (erros > 1) Detalhe.Text = $"{erros} jogos falharam. O motivo de cada um está no Registro.";
        }
    }

    // ----------------------------------------------------------------- lista de jogos

    void AoTrocarTipo(object? s, RoutedEventArgs e)
    {
        if (modo == Modo.Fila || (s as Control)?.DataContext is not Item i || i.Pasta == "EMBER") return;
        i.Pasta = i.Pasta == "DVD" ? "CD" : "DVD";
        SalvarConfig();
    }

    static bool EhJogo(string arquivo) => Path.GetExtension(arquivo).ToLowerInvariant() is ".iso" or ".zso" or ".cue";

    internal void AdicionarJogos(IEnumerable<string> caminhos)
    {
        var recusados = new List<string>();
        foreach (var c in caminhos)
        {
            IEnumerable<string> arquivos = [c];
            if (Directory.Exists(c))
            {
                var dentro = Directory.EnumerateFiles(c, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(EhJogo).Order().ToList();
                // Uma .iso ao lado de um .cue com o mesmo nome é a faixa de dados do PS1.
                var cues = dentro.Where(EhCue).Select(a => Path.ChangeExtension(a, null)).ToHashSet();
                arquivos = dentro.Where(a => EhCue(a) || !cues.Contains(Path.ChangeExtension(a, null)));
            }
            foreach (var a in arquivos)
            {
                if (!fila.Any(i => i.Caminho == a) && PorNaFila(a) is null) recusados.Add(Path.GetFileName(a));
            }
        }
        if (recusados.Count > 0)
            Avisar("Alguns arquivos ficaram de fora", $"Aceito .iso e .zso (PS2) e .cue (PS1), num disco deste computador.\n\n{string.Join('\n', recusados)}");
        AtualizarBotoes();
        SalvarConfig();
    }

    /// <summary>Null se o arquivo não serve ou não dá para ler.</summary>
    Item? PorNaFila(string a)
    {
        if (!EhJogo(a) || !File.Exists(a) || Sistema.ParaLinux(a) is null) return null;
        try
        {
            var bytes = EhCue(a) ? TamanhoPS1(a) : new FileInfo(a).Length;
            var item = new Item { Nome = Path.GetFileNameWithoutExtension(a), Caminho = a, Bytes = bytes, Pasta = EhCue(a) ? "EMBER" : PastaPS2(a, bytes) };
            item.Marcar("Aguardando", Cores.Suave);
            fila.Add(item);
            return item;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static bool EhCue(string a) => a.EndsWith(".cue", StringComparison.OrdinalIgnoreCase);

    /// <summary>DVD tem também um sistema de arquivos UDF, que os discos de CD não têm.</summary>
    internal static string PastaPS2(string caminho, long bytes)
    {
        if (bytes > 737L << 20 || !caminho.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return "DVD";
        using var f = File.OpenRead(caminho);
        var b = new byte[32768];
        f.Seek(32768, SeekOrigin.Begin);
        var lidos = f.ReadAtLeast(b, b.Length, false);
        return b.AsSpan(0, lidos).IndexOf("NSR0"u8) >= 0 ? "DVD" : "CD";
    }

    /// <summary>Soma das faixas do .cue. Uma faixa com o nome errado é procurada pelo nome do .cue, como faz o motor.</summary>
    internal static long TamanhoPS1(string cue)
    {
        long soma = 0;
        foreach (Match m in FaixaCue().Matches(File.ReadAllText(cue).Replace("\r", "")))
        {
            var opcoes = new[] { Path.Combine(Path.GetDirectoryName(cue)!, m.Groups[1].Value) }
                .Concat(new[] { ".bin", ".iso", ".img" }.Select(x => Path.ChangeExtension(cue, x)));
            if (opcoes.FirstOrDefault(File.Exists) is { } faixa) soma += new FileInfo(faixa).Length;
        }
        return soma;
    }
}
