#!/usr/bin/env bash
#
# Prepares on the PC what the original installer puts around each game: artwork for
# RiptOPL (cover, background, logo, screenshots), info (CFG), widescreen (CHT) and
# virtual memory card (VMC).
# Part of PSBBN Manager (GPL-3.0-or-later).
#
# Uses the functions of the original Game-Installer.sh, pointed at a folder on the PC.
# Only what is new or changed ends up in READY_FOLDER; ps2-nbd.sh takes it to the PS2.
#
# Usage (called by ps2-nbd.sh, with the games partition open for reading):
#   ps2-details.sh MOUNTED_OPL_FOLDER READY_FOLDER [FILE_ON_PS2...]
#   Without files, goes through every game.
#
# Variables: PSBBN_WIDESCREEN=0  do not download widescreen cheats
#            PSBBN_VMC=1         create virtual memory cards for PS2 games

set -u
export LC_ALL=C.UTF-8
PS2="$1"; READY="$2"; shift 2
HELPER="$(dirname "$(readlink -f "$0")")/ps2_disk.py"
TOOLKIT="${PSBBN_TOOLKIT:-/root/PSBBN-Definitive-Project}"

ok()    { printf '  [ OK ] %s\n' "$*"; }
info()  { printf '         %s\n' "$*"; }
die()   { printf '  [ERROR] %s\n' "$*" >&2; exit 1; }
event() { [[ -z "${PSBBN_EVENTS:-}" ]] || printf '@@ %s\n' "$*"; }

[[ -f "$TOOLKIT/scripts/Game-Installer.sh" && -f "$TOOLKIT/scripts/venv/bin/activate" ]] \
    || die "The PSBBN tools are not installed. Open PSBBN Manager and click Set up."
cd "$TOOLKIT" || exit 1
. scripts/venv/bin/activate

. <(sed -n '/^TOOLKIT_PATH=/,/^LINUX_PARTITIONS=/p' scripts/Game-Installer.sh)
for name in flatten_xml opl_manager_id opl_game_art create_cfg WIDESCREEN_CHEATS CREATE_PS2_VMC; do
    . <(awk -v n="$name()" 'index($0, n) == 1 {p = 1} p; p && /^}/ {exit}' "$TOOLKIT/scripts/Game-Installer.sh")
    declare -F "$name" >/dev/null || die "The original installer changed: the function $name is missing."
done

WORK="/tmp/psbbn-details-work/$$"
mkdir -p /tmp/psbbn-details-work "$LOGS_DIR" && mkdir "$WORK" || die "Could not create $WORK."
trap 'rm -rf "/tmp/psbbn-details-work/$$"' EXIT
export TMPDIR="$WORK"
LOG_FILE="$LOGS_DIR/network-details.log"
{ echo "########"; date; } >> "$LOG_FILE"

python3 -I "$HELPER" lists "$PS2" "$TOOLKIT" "$WORK" "$@" || exit 1
PS2_LIST="$WORK/ps2.list"; EMBER_LIST="$WORK/ember.list"; ALL_TITLES="$WORK/titles.list"
cat "$EMBER_LIST" "$PS2_LIST" > "$ALL_TITLES"
collection_count=$(grep -c . "$ALL_TITLES")
ps2_count=$(grep -c . "$PS2_LIST")
if (( collection_count == 0 )); then
    ok "No games to complete."
    exit 0
fi

# Stand-in for the partition: what does not change goes in as a link, what the
# functions may edit goes in as a copy (keeping the "before" to compare).
OPL="$WORK/opl"; BEFORE="$WORK/before"
mkdir -p "$OPL"/{ART,CFG,CHT,VMC,nhddl} "$BEFORE"/{ART,CFG,nhddl}
shopt -s nullglob
take() {    # take FOLDER FILE: editable copy
    [[ -f "$PS2/$1/$2" ]] || return 0
    cp "$PS2/$1/$2" "$OPL/$1/$2" && cp "$OPL/$1/$2" "$BEFORE/$1/$2" || die "Could not read $1/$2 from the PS2."
}
while IFS='|' read -r _ id _ _ file _; do
    for art in "$PS2/ART/${id}_"*; do
        [[ "$art" == *_ICO.* ]] && take ART "${art##*/}" || ln -sf "$art" "$OPL/ART/"
    done
    [[ ! -s "$PS2/CHT/$id.cht" ]] || ln -sf "$PS2/CHT/$id.cht" "$OPL/CHT/"
    take CFG "$id.cfg"
    take nhddl "${file%.*}.yaml"
done < "$ALL_TITLES"
for card in "$PS2/VMC/"*.bin; do ln -sf "$card" "$OPL/VMC/"; done
shopt -u nullglob

declare -A UI_TEXT=()
SPLASH() { :; }
show_progress() { event progress "$1" "$2"; }
error_msg() {
    [[ "$1" == Error ]] && die "Could not prepare the game details. See $LOG_FILE"
    return 0
}
only_events() { grep --line-buffered -oE '@@ .*|\[ERROR\].*' || true; }
lang=$(awk -F' *= *' '$1=="LANG"{print $2}' "$PS2/version.txt" 2>/dev/null | tr -d '\r')
lang="${lang:-eng}"
set +u    # the original functions rely on variables that may not exist

event stage "Downloading artwork for RiptOPL"
if opl_manager_id 2>> "$LOG_FILE"; then
    ART_TOTAL=$collection_count
    { i=0; opl_game_art "$EMBER_LIST"; opl_game_art "$PS2_LIST"; } 2>> "$LOG_FILE" | only_events
else
    printf '  [WARNING] %s\n' "The artwork server did not answer. Click Complete games later."
fi

if (( ps2_count > 0 )); then
    if [[ "${PSBBN_WIDESCREEN:-1}" == 1 ]]; then
        event stage "Looking for widescreen cheats"
        WIDESCREEN_CHEATS 2>> "$LOG_FILE" | only_events
    fi
    if [[ "${PSBBN_VMC:-0}" == 1 ]]; then
        event stage "Creating virtual memory cards"
        CREATE_PS2_VMC 2>> "$LOG_FILE" | only_events
        [[ "${PIPESTATUS[0]}" == 0 ]] || die "Could not create the virtual memory cards. See $LOG_FILE"
    fi
fi

event stage "Creating the game info"
create_cfg 2>> "$LOG_FILE" | only_events

# Compressed games need the OPL loader (same as the original installer).
while IFS='|' read -r _ id _ _ file _; do
    [[ "${file,,}" == *.zso ]] || continue
    cfg="$OPL/CFG/$id.cfg"
    grep -q '^\$Compatibility=' "$cfg" 2>/dev/null || printf '$Compatibility=1\n' >> "$cfg"
    if ! tr -d '\r' < "$cfg" | grep -qx '\$CoreLoader=0'; then
        sed -i '/^\$CoreLoader/d' "$cfg"
        printf '$CoreLoader=0\n' >> "$cfg"
    fi
done < "$PS2_LIST"

# Pick only what is new or changed. Broken downloads (error pages) stay out.
event stage "Picking what the PS2 is missing"
mkdir -p "$READY/new" "$READY/before"
while IFS= read -r -d '' path; do
    name="${path#"$OPL"/}"
    [[ -s "$path" ]] || continue
    if [[ "$name" == ART/* ]] && ! identify "$path" >/dev/null 2>&1; then
        echo "Invalid image, ignored: $name" >> "$LOG_FILE"
        continue
    fi
    if [[ -f "$BEFORE/$name" ]]; then
        cmp -s "$path" "$BEFORE/$name" && continue
        mkdir -p "$READY/before/${name%/*}"; cp "$BEFORE/$name" "$READY/before/$name"
    fi
    mkdir -p "$READY/new/${name%/*}"
    cp "$path" "$READY/new/$name" || die "Not enough space on the PC to prepare the files."
done < <(find "$OPL" -type f -print0)

# Summary of what each game has now (what was there plus what arrived).
while IFS='|' read -r title id _ kind _; do
    has=(); lacks=()
    check() { if compgen -G "$2" >/dev/null; then has+=("$1"); else lacks+=("$1"); fi; }
    check cover "$OPL/ART/${id}_COV.*"
    check screenshots "$OPL/ART/${id}_SCR*"
    check background "$OPL/ART/${id}_BG.*"
    if grep -qsE '^(Description|Developer|Release)=' "$OPL/CFG/$id.cfg"; then has+=(info); else lacks+=(info); fi
    [[ "$kind" == EMBER ]] || check widescreen "$OPL/CHT/$id.cht"
    printf -v has_text '%s, ' "${has[@]}"; printf -v lacks_text '%s, ' "${lacks[@]}"
    echo "$title: has ${has_text%, }. Missing ${lacks_text%, }." >> "$LOG_FILE"
    if (( $# > 0 )); then
        (( ${#has[@]} == 0 )) || ok "$title: ${has_text%, }"
        (( ${#lacks[@]} == 0 )) || info "$title: could not find ${lacks_text%, }"
    fi
done < "$ALL_TITLES"
ok "$(find "$READY/new" -type f | wc -l) new files for $collection_count games"
