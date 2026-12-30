#!/bin/bash
# Conexao e protecao contra gravacao, sem e com a gravacao ligada no PS2: teste-nbd.sh "" N
NOME=nbd; . "$(dirname "$0")/base.sh"
compilar ro rw
echo "== disco falso"
truncate -s 220M "$W/p3"; mkfs.exfat -L TST$N "$W/p3" >/dev/null || exit 1
mount -o loop "$W/p3" "$W/m" || exit 1
mkdir "$W/m/DVD" "$W/m/CD"; echo 5.1.2 > "$W/m/version.txt"
for i in 1 2 3; do head -c 1M /dev/urandom > "$W/m/DVD/jogo$i.iso"; done; echo x > "$W/m/CD/a.ISO"
umount "$W/m"
truncate -s 300M "$W/run/hdd0"
printf 'label: dos\nstart=2048,size=65536,type=83\nstart=67584,size=65536,type=83\nstart=133120,type=7\n' | sfdisk -q "$W/run/hdd0" || exit 1
dd if="$W/p3" of="$W/run/hdd0" bs=1M seek=65 conv=notrunc status=none
H=$(sha256sum < "$W/run/hdd0")

echo "== 1. servidor desligado"
timeout 60 bash "$S" testar 127.0.0.1; [ $? = 1 ]; t $? "erro claro sem servidor"
limpo; t $? "nada ficou conectado"

for v in ro rw; do
  echo "== 2. teste completo (servidor $v)"
  servidor $v || exit 1
  timeout 60 bash "$S" testar 127.0.0.1; t $? "testar"
  limpo; t $? "desconectou e limpou"
  echo "== 3. tentativa de gravar (servidor $v)"
  timeout 60 bash "$S" conectar 127.0.0.1; t $? "conectar"
  [ "$(readlink -f /dev/nbd${N}p)" = /dev/nbd$N ]; t $? "atalho do nome"
  D=$(blkid -t TYPE=exfat | grep "TST$N" | awk -F: '{print $1}' | sed 's/[0-9]*$//'); [ "$D" = /dev/nbd${N}p ] && [ -b "${D}3" ]; t $? "deteccao original do projeto acha $D"
  # O Linux recria as particoes depois de cada abertura; espera o disco existir
  # e usa nocreat, para o dd nunca criar um arquivo comum em /dev.
  existe() { udevadm settle -t 5; for i in 1 2 3 4 5 6; do [ -b "$1" ] && return 0; sleep 0.5; done; return 1; }
  for d in /dev/nbd${N}p3 /dev/nbd$N; do
    existe $d; t $? "$d e um disco de verdade"
    e=$(dd if=/dev/zero of=$d bs=4k count=1 oflag=direct conv=notrunc,nocreat status=none 2>&1); [ $? != 0 ]; t $? "gravacao recusada em $d (${e##*: })"
  done
  existe /dev/nbd${N}p3; t $? "particao presente antes de montar"
  if mount -t exfat -o rw /dev/nbd${N}p3 "$W/m" 2>/dev/null; then
    ! touch "$W/m/x" 2>/dev/null; t $? "montou, mas recusou arquivo novo"; umount "$W/m"
  else
    t 0 "montagem com gravacao recusada"
  fi
  timeout 20 bash "$S" conectar 127.0.0.1 2>/dev/null; [ $? = 1 ]; t $? "segunda conexao recusada"
  [ -e /sys/block/nbd$N/pid ]; t $? "e a primeira continuou de pe"
  bash "$S" estado; bash "$S" desconectar; t $? "desconectar"
  parar
  [ "$(sha256sum < "$W/run/hdd0")" = "$H" ]; t $? "disco falso intacto, byte a byte"
done

echo "== 4. etiqueta errada"
servidor ro; PSBBN_NBD_LABEL=OUTRO timeout 60 bash "$S" testar 127.0.0.1; [ $? = 1 ] && limpo; t $? "recusa disco que nao e do PSBBN"
resultado
