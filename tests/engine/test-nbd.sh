#!/bin/bash
# Connection and write protection, with writes off and on at the PS2: test-nbd.sh "" N
NAME=nbd; . "$(dirname "$0")/base.sh"
build ro rw
echo "== pretend drive"
truncate -s 220M "$W/p3"; mkfs.exfat -L TST$N "$W/p3" >/dev/null || exit 1
mount -o loop "$W/p3" "$W/m" || exit 1
mkdir "$W/m/DVD" "$W/m/CD"; echo 5.1.2 > "$W/m/version.txt"
for i in 1 2 3; do head -c 1M /dev/urandom > "$W/m/DVD/game$i.iso"; done; echo x > "$W/m/CD/a.ISO"
umount "$W/m"
truncate -s 300M "$W/run/hdd0"
printf 'label: dos\nstart=2048,size=65536,type=83\nstart=67584,size=65536,type=83\nstart=133120,type=7\n' | sfdisk -q "$W/run/hdd0" || exit 1
dd if="$W/p3" of="$W/run/hdd0" bs=1M seek=65 conv=notrunc status=none
H=$(sha256sum < "$W/run/hdd0")

echo "== 1. server off"
timeout 60 bash "$S" test 127.0.0.1; [ $? = 1 ]; t $? "clear error without a server"
clean; t $? "nothing stayed connected"

for v in ro rw; do
  echo "== 2. full test (server $v)"
  server $v || exit 1
  timeout 60 bash "$S" test 127.0.0.1; t $? "test"
  clean; t $? "disconnected and cleaned up"
  echo "== 3. trying to write (server $v)"
  timeout 60 bash "$S" connect 127.0.0.1; t $? "connect"
  [ "$(readlink -f /dev/nbd${N}p)" = /dev/nbd$N ]; t $? "link with the short name"
  D=$(blkid -t TYPE=exfat | grep "TST$N" | awk -F: '{print $1}' | sed 's/[0-9]*$//'); [ "$D" = /dev/nbd${N}p ] && [ -b "${D}3" ]; t $? "the detection of the original project finds $D"
  # Linux recreates the partitions every time the drive is opened; wait for the drive
  # to exist and use nocreat, so that dd never creates a regular file in /dev.
  present() { udevadm settle -t 5; for i in 1 2 3 4 5 6; do [ -b "$1" ] && return 0; sleep 0.5; done; return 1; }
  for d in /dev/nbd${N}p3 /dev/nbd$N; do
    present $d; t $? "$d is a real drive"
    e=$(dd if=/dev/zero of=$d bs=4k count=1 oflag=direct conv=notrunc,nocreat status=none 2>&1); [ $? != 0 ]; t $? "write refused on $d (${e##*: })"
  done
  present /dev/nbd${N}p3; t $? "partition present before mounting"
  if mount -t exfat -o rw /dev/nbd${N}p3 "$W/m" 2>/dev/null; then
    ! touch "$W/m/x" 2>/dev/null; t $? "mounted, but refused a new file"; umount "$W/m"
  else
    t 0 "mounting with write access refused"
  fi
  timeout 20 bash "$S" connect 127.0.0.1 2>/dev/null; [ $? = 1 ]; t $? "second connection refused"
  [ -e /sys/block/nbd$N/pid ]; t $? "and the first one stayed up"
  bash "$S" status; bash "$S" disconnect; t $? "disconnect"
  stop
  [ "$(sha256sum < "$W/run/hdd0")" = "$H" ]; t $? "pretend drive intact, byte by byte"
done

echo "== 4. wrong label"
server ro; PSBBN_NBD_LABEL=OTHER timeout 60 bash "$S" test 127.0.0.1; [ $? = 1 ] && clean; t $? "refuses a drive that is not from PSBBN"
result
