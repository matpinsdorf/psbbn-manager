#!/usr/bin/env bash
#
# Gets a Linux ready for the engine: installs the missing programs and downloads the
# original project (PSBBN Definitive Project), which brings the drive tools.
# Part of PSBBN Manager (GPL-3.0-or-later).
#
# Usage (as root):
#   prepare.sh         install what is missing
#   prepare.sh check   only say whether everything is ready (exit code 0)

set -u
export LC_ALL=C.UTF-8 DEBIAN_FRONTEND=noninteractive
export PATH="$PATH:/sbin:/usr/sbin"
TOOLKIT="${PSBBN_TOOLKIT:-/root/PSBBN-Definitive-Project}"
SOURCE="https://github.com/CosmicScale/PSBBN-Definitive-Project.git"

ok()    { printf '  [ OK ] %s\n' "$*"; }
die()   { printf '  [ERROR] %s\n' "$*" >&2; exit 1; }
event() { [[ -z "${PSBBN_EVENTS:-}" ]] || printf '@@ %s\n' "$*"; }

has_nbd()     { [[ -b /dev/nbd0 ]] || { modprobe nbd 2>/dev/null && sleep 1 && [[ -b /dev/nbd0 ]]; }; }
has_exfat()   { grep -qw exfat /proc/filesystems || modprobe exfat 2>/dev/null || command -v mount.exfat-fuse >/dev/null; }
has_python()  { python3 -c 'import pyte' 2>/dev/null; }
has_toolkit() {
    [[ -f "$TOOLKIT/scripts/Game-Installer.sh" && -f "$TOOLKIT/scripts/venv/bin/activate" ]] || return 1
    # The folder is there even if the installation of the Python packages failed halfway.
    "$TOOLKIT/scripts/venv/bin/python3" -c 'import sys, importlib.util as u
sys.exit(any(u.find_spec(m) is None for m in ("lz4", "natsort", "mutagen", "tqdm", "icu", "pykakasi", "PIL", "unidecode", "textual")))' 2>/dev/null
}

missing() {
    local name
    for name in git nbd-client fsck.exfat blkid sudo script; do
        command -v "$name" >/dev/null || echo "$name"
    done
    has_python  || echo "python3-pyte"
    has_nbd     || echo "nbd module for Linux"
    has_exfat   || echo "exfat"
    has_toolkit || echo "PSBBN tools"
}

if [[ "${1:-}" == check ]]; then
    list=$(missing | paste -sd, | sed 's/,/, /g')
    [[ -z "$list" ]] || { printf '         Missing: %s\n' "$list"; exit 1; }
    ok "Linux is ready"
    exit 0
fi

[[ $EUID -eq 0 ]] || die "This must run as root."

event stage "Installing Linux programs"
if command -v apt-get >/dev/null; then
    apt-get -q update || die "Could not update the list of programs. Check your internet connection."
    apt-get -q -y install ca-certificates git sudo kmod python3 python3-pyte nbd-client exfatprogs util-linux bsdutils \
        || die "apt could not install the programs."
    # Ubuntu in a virtual machine ships the less common modules in a separate package.
    if ! has_nbd || ! has_exfat; then
        apt-get -q -y install "linux-modules-extra-$(uname -r)" || true
    fi
elif command -v dnf >/dev/null; then
    dnf install -y git sudo kmod python3 python3-pyte nbd exfatprogs util-linux util-linux-script \
        || dnf install -y git sudo kmod python3 python3-pyte nbd exfatprogs util-linux \
        || die "dnf could not install the programs."
elif command -v pacman >/dev/null; then
    pacman -S --needed --noconfirm git sudo kmod python python-pyte nbd exfatprogs util-linux \
        || die "pacman could not install the programs."
else
    die "Unknown Linux distribution. Use one with apt, dnf or pacman."
fi
has_nbd || die "The kernel of this Linux has no nbd module, which connects the PC to the PS2 drive."

if [[ ! -f "$TOOLKIT/scripts/Game-Installer.sh" ]]; then
    event stage "Downloading the PSBBN Definitive Project"
    [[ ! -e "$TOOLKIT" ]] || die "$TOOLKIT exists but is incomplete. Rename that folder and try again."
    git clone -q --depth 1 --branch main "$SOURCE" "$TOOLKIT.download" \
        && mv "$TOOLKIT.download" "$TOOLKIT" \
        || { rm -rf "${TOOLKIT:?}.download"; die "Could not download the PSBBN Definitive Project. Check your internet connection."; }
    ok "PSBBN Definitive Project downloaded"
fi

if ! has_toolkit; then
    event stage "Installing the PSBBN tools (a few minutes)"
    mkdir -p "$TOOLKIT/logs"
    # Nobody is there to answer: "press any key" counts as pressed, and "sudo" (this is
    # already root) keeps the variables that stop apt from asking questions.
    read() { [[ " $* " == *" -n 1 "* ]] || builtin read "$@"; }
    sudo() { "$@"; }
    export -f read sudo
    export NEEDRESTART_SUSPEND=1
    # The original installer only runs in a terminal; "script" plays that part.
    ( cd "$TOOLKIT" && SHELL=/bin/bash TERM=xterm LAUNCHED_BY_MAIN=1 script -qec "bash scripts/Setup.sh eng" /dev/null < /dev/null ) \
        | sed -u 's/\r/\n/g' | grep --line-buffered -E '^(Setting up|\[X\]|E:)|✓' || true
    unset -f read sudo
fi

event stage "Checking"
list=$(missing | paste -sd, | sed 's/,/, /g')
[[ -z "$list" ]] || has_toolkit || tail -n 25 "$TOOLKIT/logs/setup.log" 2>/dev/null
[[ -z "$list" ]] || die "Still missing: $list. See $TOOLKIT/logs/setup.log"
ok "Linux is ready"
