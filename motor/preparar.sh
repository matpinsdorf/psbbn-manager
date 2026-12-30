#!/usr/bin/env bash
#
# Deixa o Linux pronto para o motor: instala os programas que faltam e baixa o
# projeto original (PSBBN Definitive Project), que traz as ferramentas do disco.
# Parte do PSBBN Gerenciador (GPL-3.0-or-later).
#
# Uso (como root):
#   preparar.sh            instala o que falta
#   preparar.sh conferir   so diz se esta tudo pronto (saida 0)

set -u
export LC_ALL=C.UTF-8 DEBIAN_FRONTEND=noninteractive
export PATH="$PATH:/sbin:/usr/sbin"
TOOLKIT="${PSBBN_TOOLKIT:-/root/PSBBN-Definitive-Project}"
SOURCE="https://github.com/CosmicScale/PSBBN-Definitive-Project.git"

ok()    { printf '  [ OK ] %s\n' "$*"; }
die()   { printf '  [ERRO] %s\n' "$*" >&2; exit 1; }
event() { [[ -z "${PSBBN_EVENTOS:-}" ]] || printf '@@ %s\n' "$*"; }

has_nbd()     { [[ -b /dev/nbd0 ]] || { modprobe nbd 2>/dev/null && sleep 1 && [[ -b /dev/nbd0 ]]; }; }
has_exfat()   { grep -qw exfat /proc/filesystems || modprobe exfat 2>/dev/null || command -v mount.exfat-fuse >/dev/null; }
has_python()  { python3 -c 'import pyte' 2>/dev/null; }
has_toolkit() { [[ -f "$TOOLKIT/scripts/Game-Installer.sh" && -f "$TOOLKIT/scripts/venv/bin/activate" ]]; }

missing() {
    local name
    for name in git nbd-client fsck.exfat blkid sudo script; do
        command -v "$name" >/dev/null || echo "$name"
    done
    has_python  || echo "python3-pyte"
    has_nbd     || echo "modulo nbd do Linux"
    has_exfat   || echo "exfat"
    has_toolkit || echo "ferramentas do PSBBN"
}

if [[ "${1:-}" == conferir ]]; then
    list=$(missing | paste -sd, | sed 's/,/, /g')
    [[ -z "$list" ]] || { printf '         Falta: %s\n' "$list"; exit 1; }
    ok "Linux pronto"
    exit 0
fi

[[ $EUID -eq 0 ]] || die "Precisa rodar como root."

event etapa "Instalando programas do Linux"
if command -v apt-get >/dev/null; then
    apt-get -q update || die "Nao consegui atualizar a lista de programas. Confira a internet."
    apt-get -q -y install ca-certificates git sudo kmod python3 python3-pyte nbd-client exfatprogs util-linux bsdutils \
        || die "O apt nao conseguiu instalar os programas."
    # Ubuntu em maquina virtual traz os modulos menos comuns num pacote a parte.
    if ! has_nbd || ! has_exfat; then
        apt-get -q -y install "linux-modules-extra-$(uname -r)" || true
    fi
elif command -v dnf >/dev/null; then
    dnf install -y git sudo kmod python3 python3-pyte nbd exfatprogs util-linux util-linux-script \
        || dnf install -y git sudo kmod python3 python3-pyte nbd exfatprogs util-linux \
        || die "O dnf nao conseguiu instalar os programas."
elif command -v pacman >/dev/null; then
    pacman -S --needed --noconfirm git sudo kmod python python-pyte nbd exfatprogs util-linux \
        || die "O pacman nao conseguiu instalar os programas."
else
    die "Nao conheco esta distribuicao. Use uma com apt, dnf ou pacman."
fi
has_nbd || die "O kernel deste Linux nao tem o modulo nbd, que liga o PC ao disco do PS2."

if [[ ! -f "$TOOLKIT/scripts/Game-Installer.sh" ]]; then
    event etapa "Baixando o PSBBN Definitive Project"
    [[ ! -e "$TOOLKIT" ]] || die "$TOOLKIT existe, mas esta incompleta. Renomeie a pasta e tente de novo."
    git clone -q --depth 1 --branch main "$SOURCE" "$TOOLKIT.baixando" \
        && mv "$TOOLKIT.baixando" "$TOOLKIT" \
        || { rm -rf "${TOOLKIT:?}.baixando"; die "Nao consegui baixar o PSBBN Definitive Project. Confira a internet."; }
    ok "PSBBN Definitive Project baixado"
fi

if ! has_toolkit; then
    event etapa "Instalando as ferramentas do PSBBN (alguns minutos)"
    mkdir -p "$TOOLKIT/logs"
    # O instalador original so roda num terminal; o "script" faz esse papel.
    ( cd "$TOOLKIT" && TERM=xterm LAUNCHED_BY_MAIN=1 script -qec "bash scripts/Setup.sh por" /dev/null < /dev/null ) \
        | tr '\r' '\n' | grep --line-buffered -E '^(Setting up|\[X\]|E:)|✓' || true
fi

event etapa "Conferindo"
list=$(missing | paste -sd, | sed 's/,/, /g')
[[ -z "$list" ]] || die "Ainda falta: $list. Veja $TOOLKIT/logs/setup.log"
ok "Linux pronto"
