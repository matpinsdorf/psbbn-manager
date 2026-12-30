<div align="center">

<img src="app/Assets/icone.png" width="96" alt="">

# PSBBN Gerenciador

**Instale jogos no HD do PS2 sem tirar o HD do PS2.**

[![Baixar](https://img.shields.io/github/v/release/matpinsdorf/psbbn-gerenciador?label=baixar&color=3d7bf2)](https://github.com/matpinsdorf/psbbn-gerenciador/releases/latest)
[![Testes e release](https://github.com/matpinsdorf/psbbn-gerenciador/actions/workflows/release.yml/badge.svg)](https://github.com/matpinsdorf/psbbn-gerenciador/actions/workflows/release.yml)
[![Licença GPL-3.0](https://img.shields.io/badge/licen%C3%A7a-GPL--3.0-4cc38a)](LICENSE)

[English](#english)

<img src="docs/rede.png" width="820" alt="Fila de jogos sendo copiada para o PS2 pela rede, com progresso e botão de pausar">

</div>

Para quem usa o [PSBBN Definitive Project](https://github.com/CosmicScale/PSBBN-Definitive-Project), que põe o
PlayStation Broadband Navigator num HD moderno. Este programa conversa com o console pela rede de casa e copia os
jogos direto para o disco dele. Também abre as funções do instalador original, para quando o HD está ligado no computador.

## O que ele faz

- **Copia jogos de PS2 e PS1 pela rede**, em fila. É só arrastar os arquivos: `.iso` e `.zso` de PS2, `.cue` de PS1.
- **Pausa e retoma.** Dá para desligar tudo e continuar outro dia. Se a rede cair, a cópia segue de onde parou.
- **Completa cada jogo** com capa, fotos da tela, ficha e código de widescreen. Memory card virtual é opcional.
- **Põe o jogo na Coleção do PSBBN**, a lista bonita da tela inicial, e não só no OPL.
- **Cuida do disco.** Confere a rede antes de gravar, guarda no computador uma cópia do índice do disco, compara o que
  gravou e tem um botão para reparar depois de uma queda.

## Baixar

Pegue o arquivo do seu sistema na [**última versão**](https://github.com/matpinsdorf/psbbn-gerenciador/releases/latest). Não precisa instalar.

| Sistema | Arquivo | Como abrir |
| --- | --- | --- |
| Windows 10 e 11 | `windows-x64.exe` | Dois cliques. Se aparecer "O Windows protegeu o computador", clique em **Mais informações** e **Executar assim mesmo**. |
| Linux | `linux-x64.tar.gz` | Extraia e abra `PSBBN-Gerenciador`. Funciona em distribuições com `apt`, `dnf` ou `pacman`. |
| Mac, Apple Silicon | `macos-arm64.dmg` | Arraste para Aplicativos. Na primeira vez, o macOS bloqueia: libere em **Ajustes > Privacidade e Segurança > Abrir Mesmo Assim**. |
| Mac, Intel | `macos-x64.dmg` | Igual. |

Os avisos aparecem porque o programa não tem assinatura paga. Os arquivos são gerados pelo próprio GitHub a partir deste
código, e você pode conferir isso com `gh attestation verify ARQUIVO --repo matpinsdorf/psbbn-gerenciador`.

> [!NOTE]
> Num PS2 de verdade, a cópia pela rede só foi usada a partir do Windows até agora. As versões de Linux e Mac passam
> pelos testes automáticos, com um PS2 simulado. Se usar uma delas, [conte como foi](https://github.com/matpinsdorf/psbbn-gerenciador/issues).

## Primeiro uso

**Você precisa de** um PS2 com o PSBBN Definitive Project já instalado no HD, cabo de rede, e o console no mesmo roteador que o computador.

1. Abra o programa e clique em **Preparar**, se ele pedir. Ele monta o Linux em que as ferramentas rodam: WSL no Windows,
   [Lima](https://lima-vm.io) no Mac. É uma vez só e baixa cerca de 1 GB.
2. No PS2, abra o **RiptOPL** e escolha **Iniciar o Servidor NBD**. O endereço aparece na tela.
3. No programa, digite o endereço e clique em **Testar conexão**.
4. Arraste os jogos para a fila e clique em **Instalar**.

> [!TIP]
> O PS2 é lento na rede: por volta de 0,6 MB/s. Um jogo de 4 GB leva umas duas horas. Deixe a fila rodando à noite, ou pause quando quiser jogar.

Se já havia jogos no HD, **Completar jogos** baixa o que falta de capa, ficha e widescreen e põe todos na Coleção.

## HD ligado no computador

<img src="docs/disco.png" width="820" alt="Página que lista os discos do computador e as seis funções do instalador original">

A segunda página abre as funções do instalador original: instalar do zero, atualizar, copiar jogos, músicas, filmes e fotos.
No Windows e no Linux ele roda dentro do programa, com botões para as perguntas. No Mac ele abre no Terminal, e só em Apple Silicon.

Ao instalar jogos por aqui, responda **Adicionar**. A opção **Sincronizar** apaga do HD o que não está na pasta do computador, inclusive os jogos que foram pela rede.

## Seus dados

- Nada é enviado a lugar nenhum. O programa fala com o seu PS2 e baixa artes e ferramentas das mesmas fontes do projeto original.
- Configurações e cópias do índice ficam em `%LOCALAPPDATA%\PSBBN-Gerenciador` (Windows), `~/.local/share/PSBBN-Gerenciador` (Linux) ou `~/Library/Application Support/PSBBN-Gerenciador` (Mac).
- Gravar em disco sempre tem risco. Tenha outra cópia do que não quer perder.

## Como funciona

O programa é feito em [Avalonia](https://avaloniaui.net) (.NET) e cuida só da janela. Quem mexe no disco são os scripts da pasta
[`motor`](motor), que rodam num Linux: eles ligam o disco do PS2 como se estivesse no computador, pelo protocolo NBD, e usam
as ferramentas do projeto original para criar os atalhos da Coleção.

| Pasta | O que tem |
| --- | --- |
| [`app`](app) | A janela |
| [`motor`](motor) | Os scripts que falam com o PS2. Também funcionam sozinhos: `sudo motor/ps2-nbd.sh` |
| [`testes`](testes) | Testes da janela e do motor, com discos falsos e o mesmo servidor NBD do RiptOPL, inclusive derrubando a rede no meio da cópia |

```sh
dotnet run --project app                 # abrir
dotnet test testes/app                   # testar a janela
sudo testes/motor/rodar.sh               # testar o motor, num Linux preparado com motor/preparar.sh
```

Cada envio para a `main` roda todos os testes e monta os programas dos três sistemas. Se o `app` ou o `motor` mudaram, sai uma versão nova sozinha.

## Créditos

- [PSBBN Definitive Project](https://github.com/CosmicScale/PSBBN-Definitive-Project), de CosmicScale e colaboradores: o sistema, o instalador e as ferramentas de disco. Sem ele, isto aqui não existiria.
- [RiptOPL](https://github.com/NathanNeurotic/RiptOPL), o carregador de jogos que abre o servidor de rede no PS2, e [lwNBD](https://github.com/bignaux/lwNBD), o servidor em si.
- [Open PS2 Loader](https://github.com/ps2homebrew/Open-PS2-Loader) e a comunidade que mantém artes, fichas e códigos de widescreen.

Projeto não oficial, feito por fã, sem ligação com a Sony nem com os projetos acima. Não inclui jogos, BIOS nem arquivos da Sony.
Use só cópias dos jogos que são seus. "PlayStation" e "PS2" são marcas da Sony Interactive Entertainment.

Licença [GPL-3.0 ou posterior](LICENSE).

## English

PSBBN Gerenciador is a desktop app for Windows, Linux and macOS that installs PS2 and PS1 games on the hard drive of a
PlayStation 2 running the [PSBBN Definitive Project](https://github.com/CosmicScale/PSBBN-Definitive-Project), over the home
network and without removing the drive. Copies are queued, can be paused and resumed, and get cover art, metadata,
widescreen cheats and an entry in the PSBBN Game Collection. It also opens the original installer when the drive is connected to the computer.

Start the NBD server in RiptOPL on the console, type the address it shows, and drag your games in. The interface is in
Brazilian Portuguese for now. Downloads are on the [releases page](https://github.com/matpinsdorf/psbbn-gerenciador/releases/latest). Unofficial fan project, GPL-3.0-or-later.
