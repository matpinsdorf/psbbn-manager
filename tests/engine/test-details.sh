#!/bin/bash
# Artwork, info, widescreen and memory card, really downloaded: test-details.sh normal|drop N
NAME=details; . "$(dirname "$0")/base.sh"
export PSBBN_NBD_TIMEOUT=8
build rw; own_toolkit; make_drive
G="$W/pc/God of War II (USA).iso"; P="$W/pc/Pepsiman (Japan).cue"; mkdir "$W/pc"; iso "$G" SCUS_974.81; iso "${P%.cue}.bin" SLPS_017.62 ps1
open_drive rw || exit 1; mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/Ember/games" "$W/m/ART" "$W/m/CFG"
printf '5.1.2\nAPA_SIZE = 4096\nLANG = por\n' > "$W/m/version.txt"
iso "$W/m/DVD/Old.iso" SLUS_200.01; printf 'Title=My name\r\n$Compatibility=3\r\n' > "$W/m/CFG/SLUS_200.01.cfg"; cp "$W/m/CFG/SLUS_200.01.cfg" "$W/old.cfg"
umount "$W/m"
printf 'DVD|%s\nEMBER|%s\n' "$G" "$P" > "$W/queue"
show() { open_drive ro; ls "$W/m/ART" "$W/m/CFG" "$W/m/CHT" 2>/dev/null | tr '\n' ' '; echo; }
if [ "$PART" = normal ]; then
  server; PSBBN_EVENTS=1 bash "$S" queue 127.0.0.1 "$W/queue" 2>&1 | tee "$W/a.log" | grep -v '@@ progress'; [ ${PIPESTATUS[0]} = 0 ]; t $? "queue with details"
  show
  for a in COV BG SCR; do for g in SCUS_974.81 SLPS_017.62; do ls "$W/m/ART/${g}_$a."* >/dev/null 2>&1; t $? "$g has $a"; done; done
  for g in SCUS_974.81 SLPS_017.62; do cut -c1-110 "$W/m/CFG/$g.cfg" | sed 's/^/     /'; grep -q '^Title=' "$W/m/CFG/$g.cfg" && { [ $g = SLPS_017.62 ] || grep -q '^Description=' "$W/m/CFG/$g.cfg"; }; t $? "$g has info"; done
  [ -s "$W/m/CHT/SCUS_974.81.cht" ] && grep -q '^\$EnableCheat=1' "$W/m/CFG/SCUS_974.81.cfg"; t $? "widescreen downloaded and turned on"
  [ ! -d "$W/m/VMC" ] || [ -z "$(ls "$W/m/VMC")" ]; t $? "no virtual memory card (turned off)"
  cmp -s "$W/old.cfg" "$W/m/CFG/SLUS_200.01.cfg"; t $? "old game intact"; [ -z "$(find "$W/m" -name '.psbbn*' -o -name '*.part')" ]; t $? "no leftovers"; umount "$W/m"
  toc | grep -c "PP.SCUS-97481\|PP.SLPS-01762" | grep -qx 2; t $? "both in the Game Collection"
  PSBBN_VMC=1 bash "$S" complete 127.0.0.1 > "$W/b.log" 2>&1; t $? "complete with a memory card"; grep -E "OK|WARNING" "$W/b.log"
  open_drive ro; ls -l "$W/m/VMC" | tail -n +2 | awk '{print "     "$5, $9}'; [ "$(stat -c %s "$W/m/VMC/SCUS_974.81_0.bin" 2>/dev/null || ls -l "$W/m/VMC" | awk 'NR==2{print $5}')" -gt 8000000 ]; t $? "memory card created"
  grep -q '^\$VMC_0=' "$W/m/CFG/SCUS_974.81.cfg" && grep -q 'Compatibility=3' "$W/m/CFG/SLUS_200.01.cfg" && grep -q '^Title=My name' "$W/m/CFG/SLUS_200.01.cfg"; t $? "the old info only gained lines"; umount "$W/m"
  tar -xzOf "$(ls "$W"/bkp/configs-*.gz | tail -1)" ./CFG/SLUS_200.01.cfg | cmp -s - "$W/old.cfg"; t $? "the old info is kept on the PC"
  covers() { PSBBN_EVENTS=1 PSBBN_COVERS="$W/covers" bash "$S" list 127.0.0.1 > "$W/$1.log" 2>&1; }
  touch "$W/pause"; PSBBN_PAUSE="$W/pause" covers v1; [ $? = 75 ] && [ "$(grep -c '^@@ item' "$W/v1.log")" = 3 ]; t $? "list stops at the covers when asked to"; clean; t $? "stopped = disconnected"
  covers v2; t $? "list brings the covers"; grep '^@@ cover' "$W/v2.log"; grep -q '^@@ cover DVD|SCUS_974.81_COV\.[a-z]*|God of War II (USA).iso$' "$W/v2.log" && grep -q '^@@ cover EMBER|SLPS_017.62_COV\.[a-z]*|Pepsiman (Japan)$' "$W/v2.log" && grep -q '^@@ stage Loading' "$W/v2.log"; t $? "each cover goes with its game"
  open_drive ro; for f in "$W"/covers/*; do cmp -s "$f" "$W/m/ART/${f##*/}" || echo "different $f"; done | grep -c different | grep -qx 0 && ls "$W"/covers/*_COV.* >/dev/null; t $? "covers identical to the PS2"; umount "$W/m"
  covers v3; grep -q '^@@ cover' "$W/v3.log" && ! grep -q '^@@ stage Loading' "$W/v3.log"; t $? "the second time nothing is read again"
  PSBBN_VMC=1 bash "$S" complete 127.0.0.1 > "$W/c.log" 2>&1; grep -q " 0 new files" "$W/c.log" && grep -q "up to date" "$W/c.log"; t $? "running again changes nothing: $(grep 'new files' "$W/c.log")"
else
  server; bad_network 20000 1700000 drop
  export PSBBN_COLLECTION=1; printf 'DVD|%s\n' "$G" > "$W/queue"
  PSBBN_EVENTS=1 timeout 70 bash "$S" queue 127.0.0.1 "$W/queue" > "$W/a.log" 2>&1; r=$?; [ $r != 0 ] && grep -q triggered "$W/prx.log" && grep -q "already show up in RiptOPL" "$W/a.log"; t $? "drop after copying ($r: $(grep ERROR "$W/a.log" | head -1 | cut -c1-100))"; grep "@@ stage" "$W/a.log" | tail -1 | grep -q "Sending artwork"; t $? "the drop was while sending the artwork"
  bash "$S" disconnect >/dev/null 2>&1; stop; [ "$(cat "$W/bkp/to-complete")" = "DVD/God of War II (USA).iso" ]; t $? "remembers what is left to complete"
  export PSBBN_NBD_PORT=$SPORT; server; bash "$S" repair 127.0.0.1 > "$W/r.log" 2>&1; t $? "repair"; bash "$S" complete 127.0.0.1 > "$W/b.log" 2>&1; t $? "complete after the drop"; grep -E "OK|ERROR" "$W/b.log"
  show; ls "$W/m/ART/SCUS_974.81_COV."* "$W/m/ART/SCUS_974.81_BG."* >/dev/null && [ -s "$W/m/CHT/SCUS_974.81.cht" ] && grep -q EnableCheat "$W/m/CFG/SCUS_974.81.cfg"; t $? "everything in place"; for f in "$W"/m/ART/*; do identify "$f" >/dev/null 2>&1 || echo "bad image $f"; done | grep -c bad | grep -qx 0; t $? "whole images"
  [ -z "$(find "$W/m" -name '.psbbn*')" ]; t $? "no leftovers"; umount "$W/m"; [ ! -e "$W/bkp/to-complete" ]; t $? "nothing else pending"; toc | grep -q PP.SCUS-97481; t $? "in the Game Collection"
fi
result
