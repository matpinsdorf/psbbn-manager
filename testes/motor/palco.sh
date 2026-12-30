#!/bin/bash
# Um PS2 de mentira para testar o programa inteiro: palco.sh N
# Diz "pronto" quando o servidor esta no ar e desmonta tudo quando a entrada fecha.
NOME=palco; . "$(dirname "$0")/base.sh" "" "${1:-9}"
compilar rw; cria_disco; abre rw || exit 1
mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/Ember/games" "$W/m/ART" "$W/m/CFG"
printf '5.1.2\nAPA_SIZE = 4096\nLANG = por\n' > "$W/m/version.txt"
iso "$W/m/DVD/Antigo.iso" SLUS_200.01
umount "$W/m"; servidor; rede 8000
echo "pronto $PSBBN_NBD_DEV $PSBBN_NBD_LABEL $PSBBN_NBD_PORT"
while read -r pedido arquivo; do
  # confere ARQUIVO: o que o programa copiou e igual ao do PC?
  [ "$pedido" = confere ] || continue
  sync; abre ro; cmp -s "$arquivo" "$W/m/DVD/$(basename "$arquivo")" && echo "igual" || echo "diferente"; umount "$W/m"
done
