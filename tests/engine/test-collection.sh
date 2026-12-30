#!/bin/bash
# Shortcuts in the PSBBN Game Collection: test-collection.sh normal|drop N
NAME=collection; . "$(dirname "$0")/base.sh"
export PSBBN_DETAILS=0 PSBBN_NBD_TIMEOUT=8
build rw; own_toolkit; make_drive
open_drive rw || exit 1; mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/Ember/games" "$W/m/ART"
printf '5.1.2\nAPA_SIZE = 4096\nLANG = por\n' > "$W/m/version.txt"
iso "$W/m/DVD/Old.iso" SLUS_200.01; iso "$W/m/DVD/Hidden.iso" SLUS_200.02; printf '#SECTION_ORDER=ps2\n\nHidden|SLUS_200.02||DVD|Hidden.iso||PP.SLUS-20002.01.HIDDEN\n' > "$W/m/exclude.list"
umount "$W/m"; T0=$(toc); mkdir "$W/pc"; J="$W/pc/God of War II (USA).iso"; iso "$J" SCUS_974.81; cp "$W/run/hdd0" "$W/before" --sparse=always

if [ "$PART" = normal ]; then
  server; PSBBN_EVENTS=1 bash "$S" add 127.0.0.1 "$J" 2>&1 | tee "$W/a.log" | grep -v '@@ progress'; [ ${PIPESTATUS[0]} = 0 ]; t $? "add with the Game Collection"
  stop; T1=$(toc); NEW=$(comm -13 <(echo "$T0") <(echo "$T1")); echo "new: $NEW"; [ "$(echo "$NEW" | wc -l)" = 1 ] && [[ "$NEW" == PP.SCUS-97481.01.* ]] && [ -z "$(comm -23 <(echo "$T0") <(echo "$T1"))" ]; t $? "only one new shortcut, the hidden one stays hidden"
  get "$NEW" info.sys | tee "$W/i" | head -2; grep -q '^title = God of War' "$W/i" && grep -q '^title_id = SCUS-97481' "$W/i"; t $? "name and code in the shortcut"
  get "$NEW" jkt_001.png > "$W/cover.png"; identify "$W/cover.png" | cut -d' ' -f2,3 | grep -q "PNG 256x256"; t $? "valid cover"
  on_drive _header "$NEW"; grep -q "arg = God of War II (USA).iso" "$W/system.cnf" && grep -q "titleid = SCUS_974.81" "$W/system.cnf"; t $? "the shortcut opens the right game"
  server; bash "$S" collection 127.0.0.1 | tee "$W/b.log"; grep -q "already up to date" "$W/b.log"; t $? "running again does not duplicate"; stop; [ "$(toc)" = "$T1" ]; t $? "same table"
  l=$(losetup -f --show "$W/run/hdd0"); python3 -I "$ENGINE/ps2_disk.py" apa-restore "$(ls "$W"/bkp/partitions-*.gz | tail -1)" $l; t $? "the backup of the table restores"; losetup -d $l; [ "$(toc)" = "$T0" ]; t $? "back to the earlier table"
  # The other tests share this folder: only what a finished process left behind counts.
  left=; for d in /tmp/psbbn-collection/*; do [ ! -d "$d" ] || [ -d "/proc/${d##*/}" ] || left="$left $d"; done; [ -z "$left" ]; t $? "no temporary files$left"
else
  # drops at several different points of the creation of the shortcut
  for cut in 3000 9000 40000 300000; do
    cp --sparse=always "$W/before" "$W/run/hdd0"; open_drive rw; cp "$J" "$W/m/DVD/"; umount "$W/m"; : > "$W/kit/logs/network-shortcut-in-progress"
    server; bash "$S" repair 127.0.0.1 >/dev/null 2>&1; bad_network 4000 $cut drop
    timeout 60 bash "$S" collection 127.0.0.1 > "$W/c.log" 2>&1; r=$?; [ $r != 0 ] && grep -q triggered "$W/prx.log"; t $? "drop after $cut bytes written was noticed ($r: $(grep ERROR "$W/c.log" | head -1 | cut -c1-90))"
    bash "$S" disconnect >/dev/null 2>&1; stop; export PSBBN_NBD_PORT=$SPORT; server
    if ! bash "$S" collection 127.0.0.1 > "$W/d.log" 2>&1; then bash "$S" repair 127.0.0.1 > "$W/e.log" 2>&1; echo "   (needed a repair: $(grep -E 'OK|ERROR' "$W/e.log" | sed -n 2p | cut -c1-90))"; bash "$S" collection 127.0.0.1 > "$W/d.log" 2>&1; fi
    grep -q "In the PSBBN Game Collection: God of War" "$W/d.log" || grep -q "up to date" "$W/d.log"; t $? "second attempt finishes"; stop
    T1=$(toc); NEW=$(comm -13 <(echo "$T0") <(echo "$T1")); [ "$(echo "$NEW" | wc -l)" = 1 ] && [ -z "$(comm -23 <(echo "$T0") <(echo "$T1"))" ]; t $? "right table: $NEW"
    get "$NEW" info.sys | grep -q "title = God of War"; t $? "complete shortcut"
  done
fi
result
