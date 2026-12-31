#!/bin/bash
# A pretend PS2 to test the whole program: fake-ps2.sh N
# Says "ready" when the server is up, and takes everything down when its input closes.
NAME=fake-ps2; . "$(dirname "$0")/base.sh" "" "${1:-9}"
build rw; make_drive; open_drive rw || exit 1
mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/Ember/games" "$W/m/ART" "$W/m/CFG"
printf '5.1.2\nAPA_SIZE = 4096\nLANG = por\n' > "$W/m/version.txt"
iso "$W/m/DVD/Old.iso" SLUS_200.01
umount "$W/m"; server; bad_network 8000; own_toolkit
echo "ready $PSBBN_NBD_DEV $PSBBN_NBD_LABEL $PSBBN_NBD_PORT $PSBBN_TOOLKIT"
while read -r request file; do
  # compare FILE: is what the program copied the same as on the PC?
  [ "$request" = compare ] || continue
  sync; open_drive ro; cmp -s "$file" "$W/m/DVD/$(basename "$file")" && echo "same" || echo "different"; umount "$W/m"
done
