#!/usr/bin/env bash
#
# Opens the internal drive of a PS2 over the network, through the NBD server of
# RiptOPL/OPL. Part of PSBBN Manager (GPL-3.0-or-later).
#
# Always opens the drive READ-ONLY, except in the commands test-write, add, queue,
# complete, collection, clean and repair.
#
# The server on the PS2 (lwNBD) only announces "read-only"; it does not refuse
# writes. That is why the lock is set and checked here, on the PC side.
#
# Usage:
#   ps2-nbd.sh test IP                 check the drive and measure the network
#   ps2-nbd.sh test-write IP           write, verify and delete a 1 MB file
#   ps2-nbd.sh add IP FILE [DVD|CD]    copy one game (resumes if the network drops)
#                                      .iso/.zso = PS2, .cue = PS1 (Ember)
#   ps2-nbd.sh queue IP LIST           copy several games in a single connection
#                                      LIST: one line "DVD|/path/game.iso" per game
#   ps2-nbd.sh complete IP             download the artwork, info and widescreen cheats that
#                                      are missing, and add the games to the PSBBN Game Collection
#   ps2-nbd.sh collection IP           only the Game Collection part
#   ps2-nbd.sh list IP                 show the games on the PS2
#   ps2-nbd.sh clean IP                delete partial copies left on the PS2
#   ps2-nbd.sh repair IP               fix the drive after a dropped connection
#   ps2-nbd.sh connect IP              stay connected (read-only)
#   ps2-nbd.sh status
#   ps2-nbd.sh disconnect
#
# Variables: PSBBN_COLLECTION=0   leave the PSBBN Game Collection alone
#            PSBBN_DETAILS=0      no artwork, info or widescreen when adding games
#            PSBBN_WIDESCREEN=0   no widescreen cheats
#            PSBBN_VMC=1          create virtual memory cards for PS2 games
#            PSBBN_PAUSE=FILE     pause the copy (exit code 75) once this file exists
#            PSBBN_NBD_BACKUP=DIR where to keep the backups of the drive index
#            PSBBN_COVERS=DIR     list also brings the cover of each game to this folder
#            PSBBN_EVENTS=1       "@@" lines with the progress, for the app

set -u
export LC_ALL=C.UTF-8
export PATH="$PATH:/sbin:/usr/sbin"

DEV="${PSBBN_NBD_DEV:-/dev/nbd0}"   # only changed by the tests
# The PSBBN scripts strip the digits at the end of "/dev/nbd0p3" and get
# "/dev/nbd0p". This link makes that name point to the whole drive.
ALIAS="${DEV}p"
MNT="/run/psbbn-net-${DEV##*/}"
HELPER="$(dirname "$(readlink -f "$0")")/ps2_disk.py"
TOOLKIT="${PSBBN_TOOLKIT:-/root/PSBBN-Definitive-Project}"
# Contains the names of the user's games: never inside the repository.
BACKUP_DIR="${PSBBN_NBD_BACKUP:-/var/lib/psbbn-manager/backups}"

# Only changed by the automated tests.
PORT="${PSBBN_NBD_PORT:-10809}"
EXPORT="${PSBBN_NBD_EXPORT:-hdd0}"
LABEL="${PSBBN_NBD_LABEL:-OPL}"

CONNECTED=0

ok()   { printf '  [ OK ] %s\n' "$*"; }
info() { printf '         %s\n' "$*"; }
die()  { printf '  [ERROR] %s\n' "$*" >&2; exit 1; }

event() { [[ -z "${PSBBN_EVENTS:-}" ]] || printf '@@ %s\n' "$*"; }

in_use() { [[ -e "/sys/block/${DEV##*/}/pid" ]]; }

disconnect() {
    local i
    # After an interruption, the last write may take a few seconds.
    for ((i = 0; i < 20; i++)); do
        mountpoint -q "$MNT" || break
        umount "$MNT" 2>/dev/null || sleep 0.5
    done
    ! mountpoint -q "$MNT" || return 1
    rmdir "$MNT" 2>/dev/null
    if [[ -L "$ALIAS" ]]; then
        rm -f "$ALIAS"
    fi
    if in_use; then
        nbd-client -d "$DEV" >/dev/null 2>&1 || return 1
        # Linux lets go of the drive a moment later.
        for ((i = 0; i < 40; i++)); do
            in_use || break
            sleep 0.25
        done
        ! in_use || return 1
    fi
    CONNECTED=0
}

cleanup() {
    if [[ "$CONNECTED" == 1 ]]; then
        disconnect || printf '  [ERROR] %s\n' "Could not disconnect $DEV." >&2
    fi
    # On Linux the engine runs as root: give the files back to whoever opened the app.
    local owner="${PKEXEC_UID:-${SUDO_UID:-}}" folder
    for folder in "$BACKUP_DIR" "${PSBBN_COVERS:-}"; do
        [[ -z "$owner" || ! -d "$folder" ]] || chown -R "$owner" "$folder"
    done
}

check_ip() {
    local ip="$1" o octets
    [[ "$ip" =~ ^[0-9]{1,3}(\.[0-9]{1,3}){3}$ ]] || die "Invalid IP address: '$ip'"
    IFS=. read -ra octets <<< "$ip"
    for o in "${octets[@]}"; do
        (( 10#$o <= 255 )) || die "Invalid IP address: '$ip'"
    done
    case "$ip" in
        10.*|192.168.*|127.*) ;;
        172.*) (( 10#${octets[1]} >= 16 && 10#${octets[1]} <= 31 )) \
                   || die "$ip is not a local network address." ;;
        *) die "$ip is not a local network address." ;;
    esac
}

need_client() {
    command -v nbd-client >/dev/null \
        || die "nbd-client is missing. Open PSBBN Manager and click Set up."
}

# The PS2 writes slowly. With the default Linux queue (256 requests of 4 MB), the
# last request would wait for minutes and the connection would time out.
limit_queue() {
    local q="/sys/block/${DEV##*/}"
    echo none > "$q/queue/scheduler"
    echo 256 > "$q/queue/max_sectors_kb"
    echo 4 > "$q/queue/nr_requests"
    echo 1 > "$q/bdi/strict_limit"
    echo $((8 * 1048576)) > "$q/bdi/max_bytes"
    (( $(cat "$q/queue/max_sectors_kb") <= 256 && $(cat "$q/queue/nr_requests") <= 8 ))
}

# connect IP [rw]
connect() {
    local ip="$1" mode="${2:-ro}" out i other
    local -a opts=(-timeout 30 -readonly)
    [[ "$mode" == rw ]] && opts=(-timeout "${PSBBN_NBD_TIMEOUT:-90}")

    need_client
    modprobe nbd 2>/dev/null
    [[ -b "$DEV" ]] || die "This Linux has no NBD support (nbd module)."
    in_use && die "$DEV is already in use. Run: $0 disconnect"

    # Two drives with the same label would confuse the installers.
    # Only looks at drives attached to the PC: a stalled nbd would hang the search.
    other=$(lsblk -lnpo NAME | grep -v '^/dev/nbd' | while read -r i; do
        [[ "$(blkid -s LABEL -o value "$i" 2>/dev/null)" == "$LABEL" ]] && echo "$i"
    done | head -n1)
    [[ -z "$other" ]] || die "A drive named $LABEL is already attached to the PC ($other). Remove it first."

    if [[ "$mode" == rw ]]; then
        info "Connecting to $ip:$PORT (read and write)..."
    else
        info "Connecting to $ip:$PORT (read-only)..."
    fi
    CONNECTED=1
    if ! out=$(timeout 25 nbd-client -name "$EXPORT" -block-size 512 "${opts[@]}" \
                   "$ip" "$PORT" "$DEV" 2>&1); then
        printf '%s\n' "$out" | sed 's/^/         /' >&2
        die "No connection. RiptOPL on the PS2 must be showing 'NBD Server running...'."
    fi

    if [[ "$mode" == rw ]]; then
        # Clears the lock that an earlier read-only connection left in Linux. If the
        # PS2 itself announces "read-only", the drive stays locked.
        blockdev --setrw "$DEV"
        [[ "$(blockdev --getro "$DEV")" == 0 ]] \
            || die "The PS2 is refusing writes. In RiptOPL, turn on 'Write Operations' and start the server again."
        limit_queue 2>/dev/null || die "Could not limit the write queue. Connection cancelled."
    else
        # Our own lock: if the drive is not write-protected, give up.
        blockdev --setro "$DEV"
        [[ "$(blockdev --getro "$DEV")" == 1 ]] || die "The drive did not become read-only. Connection cancelled."
    fi

    for ((i = 0; i < 20; i++)); do
        [[ -b "${DEV}p3" ]] && break
        blockdev --rereadpt "$DEV" 2>/dev/null
        sleep 0.5
    done
    [[ -b "${DEV}p3" ]] || die "Connected, but the games partition (3) did not show up."
    [[ "$(blkid -s LABEL -o value "${DEV}p3")" == "$LABEL" ]] \
        || die "Partition 3 is not named $LABEL. This does not look like a PSBBN drive."

    ln -sfn "$DEV" "$ALIAS"
    if [[ "$mode" == rw ]]; then
        ok "Connected: $(( $(blockdev --getsize64 "$DEV") / 1000000000 )) GB, writing allowed"
    else
        ok "Connected: $(( $(blockdev --getsize64 "$DEV") / 1000000000 )) GB, write-protected"
    fi
}

mount_ro() {
    mkdir -p "$MNT"
    mount -t exfat -o ro "${DEV}p3" "$MNT" 2>/dev/null \
        || mount.exfat-fuse -o ro "${DEV}p3" "$MNT" >/dev/null 2>&1 \
        || die "Could not open the games partition."
}

mount_rw() {
    mkdir -p "$MNT"
    mount -t exfat -o rw,noatime "${DEV}p3" "$MNT" 2>/dev/null \
        || die "Could not open the games partition for writing."
}

# Closes the drive and makes sure everything reached the PS2.
close_disk() {
    sync -f "$MNT" && umount "$MNT" && blockdev --flushbufs "${DEV}p3" \
        || die "The last data did not reach the PS2. Run: $0 repair IP"
}

# Linux recreates the partitions for a moment every time the drive is opened.
wait_partition() {
    local i
    for ((i = 0; i < 20; i++)); do
        [[ -b "${DEV}p3" ]] && return
        sleep 0.25
    done
    die "The games partition disappeared. Did the connection drop?"
}

healthy() {
    wait_partition
    fsck.exfat -n "${DEV}p3" >/dev/null 2>&1
}

save_index() {
    local file
    mkdir -p "$BACKUP_DIR" || die "Could not create $BACKUP_DIR."
    file="$BACKUP_DIR/index-$(date +%Y%m%d-%H%M%S).gz"
    event stage "Saving the drive index (about 1 min)"
    info "Saving a copy of the drive index on the PC (about 1 min)..."
    wait_partition
    python3 -I "$HELPER" index-save "${DEV}p3" "$file" || die "Without a backup of the index, nothing will be written."
    ok "Index saved: $file"
}

test_write() {
    local before after sum name=".psbbn-write-test" file
    healthy || die "The drive has errors. Nothing was written. Run: $0 repair IP"
    ok "No errors on the drive"
    save_index
    file=$(mktemp) || die "No temporary space on the PC."
    head -c 1048576 /dev/urandom > "$file"
    sum=$(sha256sum < "$file")

    mount_rw
    [[ ! -e "$MNT/$name" ]] || rm -f "$MNT/$name"
    before=$(python3 -I "$HELPER" sample "$MNT/DVD") || die "Could not read the games."
    cp "$file" "$MNT/$name" || { rm -f "$file"; die "The PS2 did not accept the test file."; }
    rm -f "$file"
    close_disk

    wait_partition
    mount_ro
    [[ "$(sha256sum < "$MNT/$name")" == "$sum" ]] || die "The test file came back different. Do not write over this network."
    ok "1 MB test file written and read back, identical"
    umount "$MNT"

    wait_partition
    mount_rw
    rm -f "$MNT/$name"
    after=$(python3 -I "$HELPER" sample "$MNT/DVD") || die "Could not read the games again."
    close_disk
    [[ "$before" == "$after" ]] || die "The list of games changed during the test. Stop and do not write anything else."
    ok "Test file deleted. The games are the same as before"
    healthy || die "The drive has errors after the test. Run: $0 repair IP"
    ok "Still no errors on the drive"
}

# When resuming a paused copy, the index saved before it is still good.
PAUSED="$BACKUP_DIR/paused"
# Games already copied but still without artwork and info (survives pauses and drops).
TO_COMPLETE="$BACKUP_DIR/to-complete"
index_for_queue() {
    local file game
    if { read -r file && read -r game; } 2>/dev/null < "$PAUSED" \
            && [[ "$game" == "${QUEUE[0]#*|}" && -s "$file" && -z "$(find "$file" -mtime +0)" ]]; then
        ok "Continuing a paused copy (index already saved)"
        INDEX="$file"
        return
    fi
    save_index
    INDEX=$(ls -1 "$BACKUP_DIR"/index-*.gz | tail -n1)
}

# Copies the games in QUEUE ("DVD|/path/game.iso") in a single connection.
run_queue() {
    local n item source folder code failed=0 copied=0
    event stage "Checking the drive"
    healthy || die "The drive has errors, maybe from an earlier drop. Run first: $0 repair IP"
    index_for_queue
    mount_rw
    for n in "${!QUEUE[@]}"; do
        folder="${QUEUE[n]%%|*}"; source="${QUEUE[n]#*|}"
        event game "$n" copying
        event stage "Copying $(basename "$source")"
        if [[ ! -f "$source" ]]; then
            printf '  [ERROR] %s\n' "Game not found on the PC: $source" >&2
            code=1
        elif [[ "${source,,}" == *.cue ]]; then
            mkdir -p "$MNT/Ember/games"
            python3 -I "$HELPER" copy-ps1 "$source" "$MNT/Ember/games"; code=$?
        elif [[ ! "$folder" =~ ^(DVD|CD)$ ]]; then
            printf '  [ERROR] %s\n' "Unknown folder for $source: $folder" >&2
            code=1
        else
            python3 -I "$HELPER" copy "$source" "$MNT/$folder"; code=$?
        fi
        case "$code" in
            0)  event game "$n" done; copied=1; rm -f "$PAUSED"
                if [[ "${source,,}" == *.cue ]]; then folder="Ember/games"; source="${source%.*}"; fi
                printf '%s\n' "$folder/$(basename "$source")" >> "$TO_COMPLETE" ;;
            4)  event game "$n" duplicate; failed=1 ;;
            75) event game "$n" paused
                printf '%s\n%s\n' "$INDEX" "$source" > "$PAUSED"
                rm -f "$MNT/DVD/games.bin" "$MNT/CD/games.bin"
                close_disk
                return 75 ;;
            1)  event game "$n" error; failed=1 ;;
            *)  event game "$n" interrupted; exit "$code" ;;
        esac
    done
    # List cached by OPL; without it, OPL scans for the games again.
    rm -f "$MNT/DVD/games.bin" "$MNT/CD/games.bin"
    event stage "Closing the drive"
    close_disk
    healthy || die "The games were copied, but the drive has errors. Run: $0 repair IP"
    [[ "$copied" == 0 ]] || ok "No errors on the drive. The games already show up in RiptOPL."
    if [[ -s "$TO_COMPLETE" ]]; then
        local -a paths
        mapfile -t paths < "$TO_COMPLETE"
        complete_games "${paths[@]}" || return 1
    fi
    return "$failed"
}

# Artwork, info and widescreen, and then the Game Collection, which reuses that artwork.
complete_games() {
    event completing 1
    [[ "${PSBBN_DETAILS:-1}" == 0 ]] || details "$@" || return 1
    [[ "${PSBBN_COLLECTION:-1}" == 0 ]] || collection || return 1
    rm -f "$TO_COMPLETE"
    event completing 0
}

details() {
    local ready="/tmp/psbbn-details-${DEV##*/}" code
    rm -rf "/tmp/psbbn-details-${DEV##*/}"
    wait_partition
    echo 16 > "/sys/block/${DEV##*/}/queue/read_ahead_kb"
    mount_ro
    bash "${HELPER%/*}/ps2-details.sh" "$MNT" "$ready" "$@"; code=$?
    umount "$MNT"
    if [[ "$code" == 0 && -n "$(find "$ready/new" -type f -print -quit 2>/dev/null)" ]]; then
        if [[ -n "$(find "$ready/before" -type f -print -quit)" ]]; then
            tar -C "$ready/before" -czf "$BACKUP_DIR/configs-$(date +%Y%m%d-%H%M%S).tar.gz" . \
                || die "Without a copy of the current game info on the PC, nothing will be changed."
        fi
        event stage "Sending artwork and info to the PS2"
        mount_rw
        python3 -I "$HELPER" merge "$ready" "$MNT" || exit $?
        close_disk
        healthy || die "The drive has errors. Run: $0 repair IP"
        event stage "Checking artwork and info"
        mount_ro
        python3 -I "$HELPER" check "$ready" "$MNT"; code=$?
        umount "$MNT"
    fi
    rm -rf "/tmp/psbbn-details-${DEV##*/}"
    return "$code"
}

collection() {
    wait_partition
    # This reads a little of each game: reading ahead would only waste network.
    echo 16 > "/sys/block/${DEV##*/}/queue/read_ahead_kb"
    mount_ro
    bash "${HELPER%/*}/ps2-collection.sh" "$ALIAS" "$MNT" "$BACKUP_DIR"
    local code=$?
    umount "$MNT"
    return "$code"
}

repair() {
    local table
    if ! python3 -I "$HELPER" apa-check "$DEV"; then
        # Only undoes what this program itself left half done.
        table=$(ls -1 "$BACKUP_DIR"/partitions-*.gz 2>/dev/null | tail -n1)
        [[ -s "$TOOLKIT/logs/network-shortcut-in-progress" && -n "$table" ]] \
            || die "The partition table of the PS2 has errors. Do not write anything; the backups are in $BACKUP_DIR."
        python3 -I "$HELPER" apa-restore "$table" "$DEV" || die "Could not restore the partition table."
        blockdev --flushbufs "$DEV"
        ok "Partition table restored: $table"
    fi
    if healthy; then
        ok "The drive has no errors. Nothing to repair."
        return
    fi
    save_index
    event stage "Repairing the drive"
    wait_partition
    fsck.exfat -p "${DEV}p3" 2>&1 | sed 's/^/         /'
    blockdev --flushbufs "${DEV}p3"
    healthy || die "There are still errors. Do not write anything else; the index backup is in $BACKUP_DIR."
    ok "Drive repaired."
}

count_games() {
    find "$MNT/$1" -maxdepth 1 -type f \( -iname '*.iso' -o -iname '*.zso' \) 2>/dev/null | wc -l
}

inspect() {
    local version mib=16 ms file

    event stage "Looking for the games"
    mount_ro
    version=$(head -n1 "$MNT/version.txt" 2>/dev/null | tr -d '\r')
    ok "Games partition open. PSBBN ${version:-without version.txt}"
    ok "Games found: $(count_games DVD) in DVD, $(count_games CD) in CD"
    [[ -z "${PSBBN_EVENTS:-}" ]] || python3 -I "$HELPER" list "$MNT" || exit 1

    event stage "Checking if the network is reliable"
    file=$(mktemp) || die "No temporary space on the PC."
    # The time comes out on stderr; the progress lines, on stdout.
    if ! python3 -I "$HELPER" measure "${DEV}p3" "$mib" 2> "$file"; then
        cat "$file" >&2
        rm -f "$file"
        exit 1
    fi
    ms=$(cat "$file")
    rm -f "$file"
    ok "Reliable reads: $mib MB read twice, identical"
    ok "Speed: $(( mib * 10000 / ms / 10 )).$(( mib * 10000 / ms % 10 )) MB/s"
    info "At this rate, a 4 GB game takes about $(( 4096 * ms / mib / 60000 + 1 )) min."
    umount "$MNT"
}

[[ $EUID -eq 0 ]] || exec sudo -- "$0" "$@"
trap cleanup EXIT
trap 'exit 130' INT TERM

case "${1:-}" in
    test)
        check_ip "${2:-}"
        event stage "Connecting to the PS2"
        connect "$2"
        inspect
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected. Nothing was written to the PS2."
        ;;
    test-write)
        check_ip "${2:-}"
        connect "$2" rw
        test_write
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected."
        ;;
    add|queue)
        check_ip "${2:-}"
        if [[ "$1" == queue ]]; then
            [[ -f "${3:-}" ]] || die "Game list not found: '${3:-}'"
            mapfile -t QUEUE < <(tr -d '\r' < "$3" | grep .)
        else
            [[ -f "${3:-}" ]] || die "Game not found on the PC: '${3:-}'"
            [[ "${4:-DVD}" =~ ^(DVD|CD)$ ]] || die "The folder must be DVD or CD."
            QUEUE=("${4:-DVD}|$(readlink -f "$3")")
        fi
        (( ${#QUEUE[@]} )) || die "The game list is empty."
        event stage "Connecting to the PS2"
        connect "$2" rw
        run_queue; code=$?
        disconnect || die "Could not disconnect $DEV."
        if [[ "$code" == 75 ]]; then
            ok "Paused and disconnected. You can even turn the PS2 off."
        else
            ok "Disconnected."
        fi
        exit "$code"
        ;;
    clean)
        check_ip "${2:-}"
        event stage "Looking for partial copies"
        connect "$2" rw
        healthy || die "The drive has errors. Run first: $0 repair IP"
        mount_rw
        python3 -I "$HELPER" clean "$MNT" || exit 1
        rm -f "$PAUSED"
        close_disk
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected."
        ;;
    collection|complete)
        check_ip "${2:-}"
        event stage "Connecting to the PS2"
        connect "$2" rw
        event stage "Checking the drive"
        healthy || die "The drive has errors. Run first: $0 repair IP"
        mkdir -p "$BACKUP_DIR"
        if [[ "$1" == complete ]]; then complete_games; else collection; fi; code=$?
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected."
        exit "$code"
        ;;
    list)
        check_ip "${2:-}"
        event stage "Reading the list of games"
        connect "$2"
        mount_ro
        python3 -I "$HELPER" list "$MNT" || exit 1
        code=0
        if [[ -n "${PSBBN_COVERS:-}" ]]; then
            # Reads a little of many files: reading ahead would only waste network.
            echo 16 > "/sys/block/${DEV##*/}/queue/read_ahead_kb"
            python3 -I "$HELPER" covers "$MNT" "$TOOLKIT" "$PSBBN_COVERS"; code=$?
        fi
        umount "$MNT"
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected."
        exit "$code"
        ;;
    repair)
        check_ip "${2:-}"
        event stage "Connecting to the PS2"
        connect "$2" rw
        event stage "Checking the drive"
        repair
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected."
        ;;
    connect)
        check_ip "${2:-}"
        connect "$2"
        CONNECTED=0   # success: stay connected after leaving
        ;;
    disconnect)
        disconnect || die "Could not disconnect $DEV."
        ok "Disconnected."
        ;;
    status)
        if in_use; then
            ok "Connected on $DEV (read-only: $(blockdev --getro "$DEV"))"
        else
            info "Disconnected."
        fi
        ;;
    *)
        sed -n '/^# Usage:/,/^$/s/^# \{0,1\}//p' "$0"
        exit 2
        ;;
esac
