<div align="center">

<img src="app/Assets/icon.png" width="96" alt="">

# PSBBN Manager

**Install games on the hard drive of your PS2 without taking the drive out of the PS2.**

[![Download](https://img.shields.io/github/v/release/matpinsdorf/psbbn-manager?include_prereleases&label=download&color=3d7bf2)](https://github.com/matpinsdorf/psbbn-manager/releases)
[![Tests and release](https://github.com/matpinsdorf/psbbn-manager/actions/workflows/release.yml/badge.svg)](https://github.com/matpinsdorf/psbbn-manager/actions/workflows/release.yml)
![Status: alpha](https://img.shields.io/badge/status-alpha-e5b454)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-4cc38a)](LICENSE)

<img src="docs/screenshot.png" width="820" alt="PSBBN Manager connected to a PS2: a PS1 game in the queue and the games on the drive, with their covers">

</div>

A desktop app for people who use the [PSBBN Definitive Project](https://github.com/CosmicScale/PSBBN-Definitive-Project),
which puts the PlayStation Broadband Navigator on a modern drive. It talks to the console over your home network and copies
games straight to its drive. It also opens the original installer, for when the drive is attached to the computer.

> [!WARNING]
> **This is an alpha.** It writes to the drive of your PS2. Keep another copy of anything you do not want to lose, and
> [open an issue](https://github.com/matpinsdorf/psbbn-manager/issues) if something goes wrong.

## Standing on the shoulders of

This app would not exist without two projects. If you like it, go give them a star first.

- **[PSBBN Definitive Project](https://github.com/CosmicScale/PSBBN-Definitive-Project)**, by **[CosmicScale](https://github.com/CosmicScale)** and contributors.
  The system on the drive, the installer, the drive tools, the artwork databases. PSBBN Manager downloads it from the original repository and runs its scripts.
- **[RiptOPL](https://github.com/NathanNeurotic/RiptOPL)**, by **[NathanNeurotic](https://github.com/NathanNeurotic)**.
  The game loader that opens the drive to the network on the PS2, and that runs the games.

[Everyone else who made this possible](#credits) is at the end of the page.

## What it does

- **Finds the PS2 by itself** and shows the games that are already on the drive, with their covers.
- **Copies PS2 and PS1 games over the network**, in a queue. Just drag the files in: `.iso` and `.zso` for PS2, `.cue` for PS1.
- **Pauses and resumes.** Turn everything off and go on another day. If the network drops, the copy continues from where it stopped.
- **Completes each game** with cover, screenshots, info and widescreen cheat. A virtual memory card is optional.
- **Adds the game to the PSBBN Game Collection**, and not only to OPL.
- **Takes care of the drive.** It checks the network before writing, keeps a copy of the drive index on the computer, compares
  what it wrote, and has a button to repair the drive after a dropped connection.
- **Speaks English and Portuguese** ([screenshot](docs/screenshot-pt.png)). Pick the language in the sidebar.

## Download

Get the file for your system on the [**releases page**](https://github.com/matpinsdorf/psbbn-manager/releases). There is nothing to install.

| System | File | How to open |
| --- | --- | --- |
| Windows 10 and 11 | `windows-x64.exe` | Double-click. If "Windows protected your PC" shows up, click **More info** and **Run anyway**. |
| Linux | `linux-x64.tar.gz` | Extract and open `PSBBN-Manager`. Works on distributions with `apt`, `dnf` or `pacman`. |
| Mac, Apple Silicon | `macos-arm64.dmg` | Drag to Applications. macOS blocks it the first time: allow it in **Settings > Privacy & Security > Open Anyway**. |
| Mac, Intel | `macos-x64.dmg` | Same as above. |

The warnings show up because the app has no paid signature. The files are built by GitHub itself from this code, and you can
check that with `gh attestation verify FILE --repo matpinsdorf/psbbn-manager`.

> [!NOTE]
> On a real PS2, copying over the network has only been used from Windows so far. The Linux and Mac versions go through
> the automated tests, with a simulated PS2. If you use one of them, [tell us how it went](https://github.com/matpinsdorf/psbbn-manager/issues).

## First use

**You need** a PS2 with the PSBBN Definitive Project already installed on the drive, a network cable, and the console on the same router as the computer.

1. Open the app and click **Set up**, if it asks. It prepares the Linux in which the tools run: WSL on Windows,
   [Lima](https://lima-vm.io) on the Mac. It is done once, and downloads about 1 GB.
   On an Intel Mac it can take more than half an hour, because Homebrew no longer has Lima ready for it and builds it there.
2. On the PS2, open **RiptOPL**, turn on **Write Operations** in the settings and choose **Start NBD Server**.
3. In a few seconds the app finds the console and lists its games. If it does not, open **Advanced options** and type the address that shows up on the TV. On Linux, click **Refresh** to see the games, because reading the drive asks for your password.
4. Drag your games into the queue and click **Install**.

> [!TIP]
> The PS2 is slow on the network: around 0.6 MB/s. A 4 GB game takes about two hours. Leave the queue running overnight, or pause it when you want to play.

If there were already games on the drive, **Complete games** downloads the missing covers, info and widescreen cheats and adds all of them to the Game Collection.

## Drive attached to the computer

The second page opens the original installer: install from scratch, update, copy games, music, movies and photos.
On Windows and Linux it runs inside the app, with buttons for its questions. On the Mac it opens in Terminal, and only on Apple Silicon.

When you install games this way, answer **Add**. The option **Synchronize** deletes from the drive whatever is not in the folder on the computer, including the games that went over the network.

## Your data

- Nothing is sent anywhere. The app talks to your PS2 and downloads artwork and tools from the same sources as the original project.
- Settings and copies of the drive index are in `%LOCALAPPDATA%\PSBBN-Manager` (Windows), `~/.local/share/PSBBN-Manager` (Linux) or `~/Library/Application Support/PSBBN-Manager` (Mac).

## How it works

The app is made with [Avalonia](https://avaloniaui.net) (.NET) and only takes care of the window. The drive is handled by the
scripts in [`engine`](engine), which run on Linux: they attach the drive of the PS2 as if it were in the computer, through the
NBD protocol, and use the tools of the original project to create the shortcuts of the Game Collection.

| Folder | What is in it |
| --- | --- |
| [`app`](app) | The window |
| [`engine`](engine) | The scripts that talk to the PS2. They also work on their own: `sudo engine/ps2-nbd.sh` |
| [`tests`](tests) | Tests of the window and of the engine, with pretend drives and the same NBD server as RiptOPL, including network drops in the middle of a copy |

```sh
dotnet run --project app                 # open
dotnet test tests/app                    # test the window
sudo tests/engine/run.sh                 # test the engine, on a Linux prepared with engine/prepare.sh
```

Every push to `main` runs all the tests and builds the programs for the three systems. If `app` or `engine` changed, a new release comes out by itself.

**To add a language**, copy [`app/Languages/pt.json`](app/Languages/pt.json), translate the right-hand side and add the language to the list in [`app/Lang.cs`](app/Lang.cs). The tests point out any text that was left behind.

## Credits

| Project | By | What it does here |
| --- | --- | --- |
| [PSBBN Definitive Project](https://github.com/CosmicScale/PSBBN-Definitive-Project) | [CosmicScale](https://github.com/CosmicScale) and contributors | The system, the installer and the tools that write to the drive |
| [PSBBN Art Database](https://github.com/CosmicScale/psbbn-art-database) and [HDD-OSD Icon Database](https://github.com/CosmicScale/HDD-OSD-Icon-Database) | [CosmicScale](https://github.com/CosmicScale) | Covers and icons of the Game Collection |
| [RiptOPL](https://github.com/NathanNeurotic/RiptOPL) | [NathanNeurotic](https://github.com/NathanNeurotic) | Loads the games and opens the NBD server on the PS2 |
| [Open PS2 Loader](https://github.com/ps2homebrew/Open-PS2-Loader) | [PS2 Homebrew Projects](https://github.com/ps2homebrew) | What RiptOPL is based on |
| [lwNBD](https://github.com/bignaux/lwNBD) | [bignaux](https://github.com/bignaux) | The NBD server itself |
| [Ember](https://github.com/Gageformer/Ember) | [Gageformer](https://github.com/Gageformer) | Runs the PS1 games |
| [OPL Manager](https://oplmanager.com) | | Artwork for RiptOPL |
| [OPL Widescreen Cheats](https://github.com/PS2-Widescreen/OPL-Widescreen-Cheats) | [PS2-Widescreen](https://github.com/PS2-Widescreen) | The 16:9 cheats |

The PSBBN Definitive Project has [a longer list](https://github.com/CosmicScale/PSBBN-Definitive-Project#credits) of the people behind the tools it brings together.

Unofficial fan project, with no connection to Sony or to the projects above. It does not include games, BIOS or files from Sony.
Use only copies of games you own. "PlayStation" and "PS2" are trademarks of Sony Interactive Entertainment.

Licensed under the [GPL-3.0 or later](LICENSE).
