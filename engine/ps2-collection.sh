#!/usr/bin/env bash
#
# Adds a shortcut to the PSBBN Game Collection for each game that does not have one.
# Part of PSBBN Manager (GPL-3.0-or-later).
#
# Uses the functions of the original Game-Installer.sh, but only for the missing games:
# the original installer deletes and recreates every shortcut, which is slow over the network.
#
# Usage (called by ps2-nbd.sh, with the drive already connected):
#   ps2-collection.sh DEVICE MOUNTED_OPL_FOLDER BACKUP_FOLDER [FILE_ON_PS2...]
#   DEVICE is the name without the partition number, as in the original scripts.

set -u
export LC_ALL=C.UTF-8
DEVICE="$1"; OPL_MOUNT="$2"; BACKUP_DIR="$3"; shift 3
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

# Paths and functions of the original installer, without running the rest of it.
. <(sed -n '/^TOOLKIT_PATH=/,/^LINUX_PARTITIONS=/p' scripts/Game-Installer.sh)
for name in create_info_sys create_icon_sys create_game_assets create_launcher_partitions \
            HDL_TOC APA_SIZE_CHECK PFS_COMMANDS CHECK_PARTITIONS normalize_roman_numerals; do
    . <(awk -v n="$name()" 'index($0, n) == 1 {p = 1} p; p && /^}/ {exit}' "$TOOLKIT/scripts/Game-Installer.sh")
    declare -F "$name" >/dev/null || die "The original installer changed: the function $name is missing."
done

# Everything temporary lives in this folder, including what the original functions
# would create inside the project. Nothing outside it is deleted.
WORK="/tmp/psbbn-collection/$$"
mkdir -p /tmp/psbbn-collection && mkdir "$WORK" || die "Could not create $WORK."
trap 'rm -rf "/tmp/psbbn-collection/$$"' EXIT
export TMPDIR="$WORK"

art_cache="$ARTWORK_DIR"; ico_cache="$ICONS_DIR/ico"
mkdir -p "$WORK/tmp" "$WORK/icons/art/tmp" "$WORK/icons/ico/tmp" "$LOGS_DIR"
cp -s "$art_cache"/*.png "$WORK/icons/art/"      # covers already downloaded, links only
cp -s "$ico_cache"/*.ico "$WORK/icons/ico/"
SCRIPTS_DIR="$WORK"; TOOLKIT_PATH="$WORK"; ICONS_DIR="$WORK/icons"; ARTWORK_DIR="$WORK/icons/art"
SELECTED_LIST="$WORK/tmp/selected.list"
OPL="$OPL_MOUNT"
LOG_FILE="$LOGS_DIR/network-collection.log"
MISSING_ART="$WORK/no-cover"; MISSING_ICON="$WORK/no-icon"
hdl_output=""
declare -A UI_TEXT=()
{ echo "########"; date; } >> "$LOG_FILE"
set +u    # the original functions rely on variables that may not exist

# In place of the screens of the original installer.
SPLASH() { :; }
show_progress() { event progress "$1" "$2"; }
error_msg() {
    [[ "$1" == Error ]] && die "Could not create the shortcut. Details in $LOG_FILE"
    info "Warning: ${2:-}"
}
only_events() { grep --line-buffered -oE '@@ .*|\[ERROR\].*' || true; }

HDL_TOC
CHECK_PARTITIONS
APA_SIZE=$(awk -F' *= *' '$1=="APA_SIZE"{print $2}' "$OPL/version.txt" | tr -d '\r')
lang=$(awk -F' *= *' '$1=="LANG"{print $2}' "$OPL/version.txt" | tr -d '\r')
[[ "$APA_SIZE" =~ ^[0-9]+$ ]] || die "The drive does not say how big the PSBBN area is (APA_SIZE)."

# Reads the shortcut header from the drive and leaves its files in $header.
header_ok() {
    header=$(mktemp -d)
    ( cd "$header" && "$HDL_DUMP" dump_header "$DEVICE" "$1" ) >> "$LOG_FILE" 2>&1
    grep -qs "titleid" "$header/system.cnf"
}
backup="$BACKUP_DIR/partitions-$(date +%Y%m%d-%H%M%S).gz"
save_table() {
    mkdir -p "$BACKUP_DIR"
    python3 -I "$HELPER" apa-save "$DEVICE" "$backup" || die "Without a backup of the partition table, nothing will be written."
}

# Half-made shortcut (dropped connection): it exists, but has no header. Redo it.
pending="$LOGS_DIR/network-shortcut-in-progress"
if [[ -s "$pending" ]]; then
    while read -r label; do
        if awk -v l="$label" '$NF == l {f = 1} END {exit !f}' "$hdl_output" && ! header_ok "$label"; then
            info "Redoing a shortcut that was left half done: $label"
            save_table
            COMMANDS="device ${DEVICE}\nrmpart ${label}\nexit\n"
            PFS_COMMANDS
        fi
    done < "$pending"
    : > "$pending"
    HDL_TOC
fi

python3 -I "$HELPER" missing "$OPL" "$hdl_output" "$TOOLKIT" "$SELECTED_LIST" "$@" || exit 1
if [[ ! -s "$SELECTED_LIST" ]]; then
    ok "The PSBBN Game Collection is already up to date."
    exit 0
fi
python3 "$HELPER_DIR/list-sorter.py" "$SELECTED_LIST" >> "$LOG_FILE" 2>&1
collection_count=$(grep -c . "$SELECTED_LIST")
APA_SIZE_CHECK
(( available >= collection_count * 8 )) \
    || die "No room for $collection_count shortcuts (free: $available MB, each one takes 8 MB)."
(( $(grep -c ' PP\.' "$hdl_output") + collection_count <= 801 )) \
    || die "The PSBBN Game Collection is full (limit of 801 items)."

event stage "Downloading covers and icons"
mapfile -t labels < <(awk -F'|' '{print $7}' "$SELECTED_LIST")
( create_game_assets ) 2>> "$LOG_FILE" | only_events
[[ "${PIPESTATUS[0]}" == 0 ]] || die "Could not prepare the shortcuts. Nothing was written. Details in $LOG_FILE"
# Keep the new covers for next time.
find "$ARTWORK_DIR" -maxdepth 1 -type f -name '*.png' -exec cp -n {} "$art_cache/" \;
find "$ICONS_DIR/ico" -maxdepth 1 -type f -name '*.ico' -exec cp -n {} "$ico_cache/" \;

wanted=(system.cnf icon.sys list.ico)
[[ "$OS" != PSBBN ]] || wanted+=(info.sys jkt_001.png)
for label in "${labels[@]}"; do
    for file in "${wanted[@]}"; do
        [[ -s "$WORK/tmp/$label/$file" ]] || die "Could not prepare $file for $label. Nothing was written."
    done
done

event stage "Creating shortcuts in the Game Collection"
save_table
ok "Partition table saved: $backup"
printf '%s\n' "${labels[@]}" > "$pending"
( create_launcher_partitions ) 2>> "$LOG_FILE" | only_events
created=${PIPESTATUS[0]}
blockdev --flushbufs "$DEVICE" 2>> "$LOG_FILE"

# Check on the drive: the whole table, and each shortcut read back.
verify() {
    local label file back
    [[ "$created" == 0 ]] || { echo "the creation stopped halfway"; return; }
    python3 -I "$HELPER" apa-check "$DEVICE" "$backup" "${labels[@]}" 2>&1 || return
    for label in "${labels[@]}"; do
        header_ok "$label" && cmp -s "$header/system.cnf" "$WORK/tmp/$label/system.cnf" \
            || { echo "$label is incomplete"; return; }
        [[ "$OS" == PSBBN ]] || continue
        back=$(mktemp -d)
        COMMANDS="device ${DEVICE}\nmount ${label}\ncd res\nlcd ${back}\nget info.sys\nget jkt_001.png\numount\nexit\n"
        PFS_COMMANDS
        for file in info.sys jkt_001.png; do
            cmp -s "$back/$file" "$WORK/tmp/$label/$file" || { echo "$label: $file came back different"; return; }
        done
    done
}
event stage "Checking the shortcuts"
problem=$(verify)
[[ -z "$problem" ]] || die "Could not create the shortcuts: $problem. Try again; the backup of the table is in $backup"
: > "$pending"
while IFS='|' read -r title _; do ok "In the PSBBN Game Collection: $title"; done < "$SELECTED_LIST"
[[ ! -s "$MISSING_ART" ]] || info "No cover in the PSBBN database (used the default one): $(paste -sd, "$MISSING_ART")"
