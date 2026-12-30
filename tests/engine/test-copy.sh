#!/bin/bash
# Copying games: test-copy.sh normal|drop|hang|ctrlc|slow N
NAME=copy; . "$(dirname "$0")/base.sh"
export PSBBN_COLLECTION=0 PSBBN_DETAILS=0
if [ "$PART" = normal ]; then build ro rw; else build rw; fi
make_drive; open_drive rw || exit 1
mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/APPS/A/B" "$W/m/Ember/games"; echo 5.1.2 > "$W/m/version.txt"; echo list > "$W/m/DVD/games.bin"
for i in 1 2 3 4 5 6; do head -c 5M /dev/urandom > "$W/m/DVD/game$i.iso"; done
rm "$W/m/DVD/game2.iso"; head -c 9M /dev/urandom > "$W/m/DVD/fragmented.iso"; echo x > "$W/m/APPS/A/B/x.elf"
umount "$W/m"
sums() { open_drive ro && ( cd "$W/m" && find . -type f ! -name games.bin ! -name '*New*' -exec sha256sum {} + | sort -k2 ); umount "$W/m"; }
front() { python3 -I "$HERE/extents.py" "$W/run/hdd0" $OFF; }
healthy() { local l; l=$(losetup -r -f --show -o $OFF --sizelimit $SZ "$W/run/hdd0"); fsck.exfat -n $l >"$W/fsck.log" 2>&1; local r=$?; losetup -d $l; [ $r = 0 ] || tail -5 "$W/fsck.log"; return $r; }
game() { head -c "$2" /dev/urandom > "$1"; printf CD001 | dd of="$1" bs=1 seek=32769 conv=notrunc status=none; }
A=$(sums); F=$(front); J="$W/New Game (Brasil) - Edição.iso"
unchanged() { [ "$(sums)" = "$A" ]; t $? "old games intact ($1)"; [ "$(front)" = "$F" ]; t $? "PSBBN area untouched ($1)"; healthy; t $? "no errors on the drive ($1)"; }
arrived() { open_drive ro; cmp -s "$J" "$W/m/DVD/$(basename "$J")"; t $? "new game identical to the PC"; [ ! -e "$W/m/DVD/games.bin" ]; t $? "old OPL list removed"; [ -z "$(ls -A "$W/m/DVD" | grep '\.part$')" ]; t $? "no leftovers"; umount "$W/m"; }

if [ "$PART" = normal ]; then
  H=$(python3 -I "$HERE/extents.py" "$W/run/hdd0"); server ro
  bash "$S" test-write 127.0.0.1; [ $? = 1 ] && clean; t $? "PS2 with writes off: refuses and says so"
  [ "$(python3 -I "$HERE/extents.py" "$W/run/hdd0")" = "$H" ]; t $? "drive identical byte by byte"; stop
  server rw
  bash "$S" test 127.0.0.1; t $? "test (read-only) first, as in real use"
  bash "$S" test-write 127.0.0.1; t $? "test-write"; clean; t $? "disconnected"; unchanged "after the 1 MB test"
  game "$J" 40000000
  bash "$S" add 127.0.0.1 "$J"; t $? "add"; clean; t $? "disconnected"; unchanged "after adding"; arrived
  bash "$S" add 127.0.0.1 "$J"; [ $? = 1 ]; t $? "refuses a duplicate game"
  L=$(losetup -r -f --show -o $OFF --sizelimit $SZ "$W/run/hdd0"); bash "$S" test 127.0.0.1; [ $? = 1 ]; t $? "refuses when another PSBBN drive is already on the PC"; losetup -d $L
  echo text > "$W/New bad.iso"; bash "$S" add 127.0.0.1 "$W/New bad.iso"; [ $? = 1 ]; t $? "refuses a file that is not a game"
  game "$W/New big.iso" 40000; truncate -s 3G "$W/New big.iso"; bash "$S" add 127.0.0.1 "$W/New big.iso"; [ $? = 1 ]; t $? "refuses a game that does not fit"
  echo "-- queue with a pause"
  game "$W/New A.iso" 9000000; game "$W/New B.iso" 30000000; echo x > "$W/New bad2.iso"; printf 'DVD|%s\nDVD|%s\nCD|%s\n' "$W/New A.iso" "$W/New bad2.iso" "$W/New B.iso" > "$W/queue"
  bad_network 8000      # slow, so that the pause lands in the middle of the copy
  ( while ! grep -q "game 2 copying" "$W/f1.log" 2>/dev/null; do sleep 0.05; done; touch "$W/pause" ) &
  PSBBN_EVENTS=1 PSBBN_PAUSE="$W/pause" bash "$S" queue 127.0.0.1 "$W/queue" > "$W/f1.log" 2>&1; [ $? = 75 ]; t $? "paused in the middle of the queue"; clean; t $? "paused = disconnected"
  grep -q "game 0 done" "$W/f1.log" && grep -q "game 1 error" "$W/f1.log" && grep -q "game 2 paused" "$W/f1.log"; t $? "state of each game"; unchanged "with the copy paused"; good_network
  rm "$W/pause"; printf 'CD|%s\n' "$W/New B.iso" > "$W/queue"; I=$(ls "$W"/bkp/index-* | wc -l)
  PSBBN_EVENTS=1 PSBBN_PAUSE="$W/pause" bash "$S" queue 127.0.0.1 "$W/queue" > "$W/f2.log" 2>&1; t $? "resumed the queue"; [ "$(ls "$W"/bkp/index-* | wc -l)" = "$I" ] && grep -q "index already saved" "$W/f2.log"; t $? "resumed without saving the index again"
  grep -cE '^@@ progress [0-9]+ [0-9]+ [0-9]+$' "$W/f2.log" | grep -qv '^0$'; t $? "progress for the app"
  open_drive ro; cmp -s "$W/New A.iso" "$W/m/DVD/New A.iso" && cmp -s "$W/New B.iso" "$W/m/CD/New B.iso"; t $? "both games identical"; [ -z "$(find "$W/m" -name '*.part')" ]; t $? "no leftovers from the pause"; umount "$W/m"
  PSBBN_EVENTS=1 bash "$S" list 127.0.0.1 | grep -c '^@@ item' | grep -qx 9; t $? "list shows the 9 games"
  echo "-- deleting partial copies"
  game "$W/New C.iso" 40000000; printf 'DVD|%s\n' "$W/New C.iso" > "$W/queue"
  bad_network 8000
  ( while ! grep -q "progress [1-9]" "$W/f3.log" 2>/dev/null; do sleep 0.02; done; touch "$W/pause" ) &
  PSBBN_EVENTS=1 PSBBN_PAUSE="$W/pause" bash "$S" queue 127.0.0.1 "$W/queue" > "$W/f3.log" 2>&1; [ $? = 75 ]; t $? "paused the third one"; rm "$W/pause"; good_network
  open_drive ro; [ "$(find "$W/m" -name '*.part' | wc -l)" = 1 ]; t $? "there is one partial copy"; ls -lR "$W/m" | grep -v '\.part$' | grep -c '\.iso' > "$W/n1"; umount "$W/m"
  bash "$S" clean 127.0.0.1 | grep "1 partial copies"; t $? "clean deleted one"
  open_drive ro; [ -z "$(find "$W/m" -name '*.part')" ] && [ "$(ls -lR "$W/m" | grep -c '\.iso')" = "$(cat "$W/n1")" ]; t $? "only the partial one is gone"; umount "$W/m"; unchanged "after cleaning"
  echo "-- PS1"
  psx() { python3 -I -c 'import os,sys;b=bytearray(os.urandom(2352*int(sys.argv[2])));b[:12]=b"\0"+b"\xff"*10+b"\0";b[37657:37662]=b"CD001";open(sys.argv[1],"wb").write(b)' "$1" $2; }
  Q="$W/New PS1 (Brasil).cue"; psx "$W/New PS1 (Track 1).bin" 4000; head -c 2352000 /dev/urandom > "$W/New PS1 (Track 2).bin"
  printf 'FILE "New PS1 (Track 1).bin" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\nFILE "New PS1 (Track 2).bin" BINARY\r\n  TRACK 02 AUDIO\r\n    INDEX 01 00:00:00\r\n' > "$Q"
  bash "$S" add 127.0.0.1 "$Q"; t $? "add PS1"; open_drive ro; D="$W/m/Ember/games/New PS1 (Brasil)"
  for f in "$Q" "$W/New PS1 (Track 1).bin" "$W/New PS1 (Track 2).bin"; do cmp -s "$f" "$D/$(basename "$f")"; t $? "PS1 identical: $(basename "$f")"; done; [ "$(ls -A "$D" | wc -l)" = 3 ]; t $? "PS1 without leftovers"; umount "$W/m"
  bash "$S" add 127.0.0.1 "$Q"; [ $? = 1 ]; t $? "refuses a duplicate PS1 game"
  psx "$W/New One.iso" 3000; printf 'FILE "Other Name.iso" BINARY\r\n    TRACK 01 MODE2/2352\r\n      INDEX 01 00:00:00\r\n' > "$W/New One.cue"; C0=$(sha256sum < "$W/New One.cue")
  bash "$S" add 127.0.0.1 "$W/New One.cue"; t $? "add PS1 with an .iso under another name"; open_drive ro; D="$W/m/Ember/games/New One"
  cmp -s "$W/New One.iso" "$D/New One.bin"; t $? "became an identical .bin"; [ "$(head -1 "$D/New One.cue" | tr -d '\r')" = 'FILE "New One.bin" BINARY' ] && [ "$(tail -n +2 "$D/New One.cue" | sha256sum)" = "$(tail -n +2 "$W/New One.cue" | sha256sum)" ]; t $? "only the name in the .cue was fixed"; [ "$(sha256sum < "$W/New One.cue")" = "$C0" ]; t $? "the file on the PC did not change"; umount "$W/m"
  printf 'FILE "New missing.bin" BINARY\n' > "$W/New b.cue"; bash "$S" add 127.0.0.1 "$W/New b.cue"; [ $? = 1 ]; t $? "refuses PS1 without the .bin"
  unchanged "after the refusals"; clean; t $? "nothing connected"; stop
  echo "-- undoing with the index backup"
  B=$(ls "$W"/bkp/*.gz | sed -n 2p); L=$(losetup -f --show -o $OFF --sizelimit $SZ "$W/run/hdd0")
  python3 -I "$ENGINE/ps2_disk.py" index-restore "$B" $L; t $? "index restored"; losetup -d $L
  unchanged "after restoring"; open_drive ro; [ ! -e "$W/m/DVD/$(basename "$J")" ] && [ -e "$W/m/DVD/game1.iso" ]; t $? "back to the state before the new game"; umount "$W/m"
  echo "-- drive with an error"
  python3 -I - "$W/run/hdd0" $OFF <<'PY'
import struct,sys
f=open(sys.argv[1],"r+b"); o=int(sys.argv[2]); f.seek(o+88); heap=struct.unpack("<I",f.read(4))[0]*512
f.seek(o+heap+40); f.write(b"\0"*8)
PY
  if healthy >/dev/null; then t 1 "the planted error should show up"; fi
  server rw; bash "$S" test-write 127.0.0.1; [ $? = 1 ]; t $? "refuses to write on a drive with errors"
  bash "$S" repair 127.0.0.1; t $? "repair"; stop; unchanged "after the repair"
elif [ "$PART" = slow ]; then
  J="$W/New Slow.iso"; game "$J" 4000000; server rw; bad_network 200
  bash "$S" add 127.0.0.1 "$J"; t $? "a 0.2 MB/s network does not break the connection"; stop; clean; t $? "disconnected"; unchanged "after the slow network"; arrived
else
  server rw; game "$J" 30000000
  export PSBBN_NBD_TIMEOUT=10
  if [ "$PART" = ctrlc ]; then bad_network 4000 20000000 notify; else bad_network 6000 27500000 $PART; fi
  if [ "$PART" = ctrlc ]; then
    python3 -I "$HERE/ctrlc.py" "$W/prx.log" bash "$S" add 127.0.0.1 "$J" 2>&1 | tee "$W/int.log"; grep -q "Interrupted" "$W/int.log"; t $? "Ctrl+C in the middle of the copy"
  else
    timeout 80 bash "$S" add 127.0.0.1 "$J"; r=$?; [ $r = 3 ]; t $? "failure halfway was noticed (exit code $r)"
    grep -q "failure triggered" "$W/prx.log"; t $? "the failure really was in the middle of the copy"
  fi
  clean; t $? "nothing got stuck"
  stop; [ "$(sums)" = "$A" ]; t $? "old games intact right after the failure"; [ "$(front)" = "$F" ]; t $? "PSBBN area untouched"
  open_drive ro; ls -lA "$W/m/DVD" | grep New; [ ! -e "$W/m/DVD/$(basename "$J")" ]; t $? "the half-copied game does not show up as done"; umount "$W/m"
  unset PSBBN_NBD_TIMEOUT; server rw; bad_network 6000
  if healthy; then echo "(healthy drive after the failure)"; else echo "(the drive needs a repair)"; bash "$S" repair 127.0.0.1; t $? "repair"; fi
  bash "$S" add 127.0.0.1 "$J" | tee "$W/ret.log"; [ ${PIPESTATUS[0]} = 0 ]; t $? "second attempt finishes"
  grep -q Resuming "$W/ret.log"; t $? "resumed instead of starting over"
  stop; clean; t $? "disconnected"; unchanged "at the end"; arrived
fi
result
