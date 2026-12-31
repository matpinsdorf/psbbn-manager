# Shared by the engine tests. Each test uses a pretend drive in /tmp, a real lwNBD
# server (the same as RiptOPL) and a /dev/nbdN of its own. No physical drive is
# touched. At the start of a test:
#   NAME=test; . "$(dirname "$0")/base.sh"     with $1 = PART and $2 = N
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ENGINE="$(cd "$HERE/../../engine" && pwd)"; S="$ENGINE/ps2-nbd.sh"
KIT=/root/PSBBN-Definitive-Project; HLP="$KIT/scripts/helper"
LWNBD="${LWNBD:-/var/cache/psbbn-tests/lwnbd}"
PART="${1:-}"; N="${2:-9}"
SPORT=$((10820+N)); PPORT=$((10840+N)); SRV=; PRX=; fail=0
W=$(mktemp -d /tmp/psbbn-test.XXXXXX)
export PSBBN_NBD_DEV=/dev/nbd$N PSBBN_NBD_LABEL=TST$N PSBBN_NBD_BACKUP="$W/bkp" PSBBN_NBD_PORT=$SPORT

t() { if [ "$1" = 0 ]; then echo "PASS  $2"; else echo "FAIL  $2"; fail=1; fi; }
result() { echo "== $NAME $PART: $([ $fail = 0 ] && echo ALL PASSED || echo THERE WERE FAILURES)"; exit $fail; }
stop() { local p; for p in $PRX $SRV; do kill "$p" 2>/dev/null; wait "$p" 2>/dev/null; done; SRV=; PRX=; }
finish() { bash "$S" disconnect >/dev/null 2>&1; stop; umount "$W/m" 2>/dev/null; rm -rf "/tmp/${W##*/}"; }
trap finish EXIT
clean() { [ ! -e /sys/block/nbd$N/pid ] && [ ! -L /dev/nbd${N}p ] && ! mountpoint -q /run/psbbn-net-nbd$N; }

[ "$(id -u)" = 0 ] || { echo "run as root"; exit 1; }
modprobe nbd; [ -b $PSBBN_NBD_DEV ] && clean || { echo "nbd$N is not available"; exit 1; }
[ -f "$LWNBD/Makefile" ] || { echo "lwNBD is missing: use tests/engine/run.sh"; exit 1; }

# build ro|rw...: the PS2 server, with writes turned off or on
build() {
  local v
  mkdir -p "$W/m" "$W/run"
  for v in "$@"; do
    cp -r "$LWNBD/." "$W/$v/"; sed -i "s/\.port = 10809/.port = $SPORT/" "$W/$v/servers/nbd/nbd.c"
    [ $v = ro ] || sed -i 's/int gEnableWrite = 0/int gEnableWrite = 1/' "$W/$v/ports/unix/lwnbd-server.c"
    make -C "$W/$v" TARGET=unix lwnbd-server >"$W/$v.log" 2>&1
    [ -x "$W/$v/lwnbd-server" ] || { tail -15 "$W/$v.log"; exit 1; }
  done
}
# Without SIGPIPE, which the PS2 does not have: a client that leaves in the middle of an answer would end the server.
server() { ( trap '' PIPE; cd "$W/run" && exec "$W/${1:-rw}/lwnbd-server" hdd0 ) >"$W/srv.log" 2>&1 & SRV=$!; sleep 1; kill -0 $SRV; }
# bad_network KB_per_s [bytes_until_failure drop|hang|notify]
bad_network() { python3 -I "$HERE/proxy.py" $PPORT $SPORT "$@" >"$W/prx.log" 2>&1 & PRX=$!; sleep 1; export PSBBN_NBD_PORT=$PPORT; }
good_network() { kill $PRX; wait $PRX 2>/dev/null; PRX=; export PSBBN_NBD_PORT=$SPORT; }

# make_drive: the same structure as PSBBN (APA + exFAT), in $W/run/hdd0
OFF=$(((1+4096+32)*1048576)); SZ=$((400*1048576))
make_drive() {
  local d="$W/run/hdd0" l n
  truncate -s $((OFF+SZ)) "$d"; l=$(losetup -f --show "$d")
  { printf 'device %s\ninitialize yes\n' $l; for n in 1 4 5 6 7 8 9; do printf 'mkpart __linux.%s 128M EXT2\n' $n; done
    printf 'mkpart __contents 128M PFS\nmkpart PP.SLUS-20001.01.OLD 8M PFS\nmkpart PP.LAUNCHER 8M PFS\nexit\n'; } | "$HLP/PFS Shell.elf" >"$W/drive.log" 2>&1
  printf '\x41\x50\x41\x4a\x2d\x41\x32\x00' | dd of=$l bs=8 count=1 seek=28 conv=notrunc status=none
  printf ',4096MiB,17\n,32MiB,17\n,,07\n' | sfdisk -q $l >>"$W/drive.log" 2>&1
  dd if=$l of="$W/header" bs=512 count=2 status=none
  "$HLP/PS2 APA Header Checksum Fixer.elf" "$W/header" | sed -n 8p | awk '{print $6}' | xxd -r -p | dd of=$l conv=notrunc status=none
  sync; losetup -d $l
  l=$(losetup -f --show -o $OFF --sizelimit $SZ "$d"); mkfs.exfat -c 32K -L TST$N $l >/dev/null; losetup -d $l
}
# Linux lets go of the previous loop device a little late; insist before giving up.
open_drive() {
  local i
  for i in 1 2 3 4 5 6 7 8 9 10; do
    mount -t exfat -o "loop,offset=$OFF,sizelimit=$SZ,$1" "$W/run/hdd0" "$W/m" 2>"$W/mount.log" && return 0
    sleep 0.5
  done
  cat "$W/mount.log"; return 1
}
iso() { python3 -I "$HERE/iso.py" "$@"; }

# A toolkit of its own: the same tools, with logs and covers apart from the user's.
own_toolkit() {
  mkdir -p "$W/kit/logs" "$W/kit/icons"; ln -s "$KIT/scripts" "$W/kit/scripts"
  cp -r "$KIT/icons/." "$W/kit/icons/"; export PSBBN_TOOLKIT="$W/kit"
}
on_drive() { local l r; l=$(losetup -f --show "$W/run/hdd0"); "$@" $l; r=$?; sync; losetup -d $l; return $r; }
_toc() { "$HLP/HDL Dump.elf" toc $1 | awk '/^0x/{print $NF}' | sort; }
toc() { on_drive _toc; }
_get() { printf 'device %s\nmount %s\ncd res\nlcd %s\nget %s\numount\nexit\n' "$3" "$1" "$W" "$2" | "$HLP/PFS Shell.elf" >/dev/null 2>&1; }
get() { rm -f "$W/info.sys" "$W/jkt_001.png"; on_drive _get "$1" "$2"; cat "$W/$2"; }
_header() { ( cd "$W" && "$HLP/HDL Dump.elf" dump_header $2 "$1" >/dev/null 2>&1; cat system.cnf ); }
