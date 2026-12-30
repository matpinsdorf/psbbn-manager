# Comum aos testes do motor. Cada teste usa um disco falso em /tmp, um servidor
# lwNBD de verdade (o mesmo do RiptOPL) e um /dev/nbdN so dele. Nenhum disco
# fisico e tocado. Uso, no inicio do teste:
#   NOME=teste; . "$(dirname "$0")/base.sh"     com $1 = PARTE e $2 = N
AQUI="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MOTOR="$(cd "$AQUI/../../motor" && pwd)"; S="$MOTOR/ps2-nbd.sh"
KIT=/root/PSBBN-Definitive-Project; HLP="$KIT/scripts/helper"
LWNBD="${LWNBD:-/var/cache/psbbn-testes/lwnbd}"
PARTE="${1:-}"; N="${2:-9}"
SPORT=$((10820+N)); PPORT=$((10840+N)); SRV=; PRX=; fail=0
W=$(mktemp -d /tmp/psbbn-teste.XXXXXX)
export PSBBN_NBD_DEV=/dev/nbd$N PSBBN_NBD_LABEL=TST$N PSBBN_NBD_BACKUP="$W/bkp" PSBBN_NBD_PORT=$SPORT

t() { if [ "$1" = 0 ]; then echo "PASSOU  $2"; else echo "FALHOU  $2"; fail=1; fi; }
resultado() { echo "== $NOME $PARTE: $([ $fail = 0 ] && echo TUDO PASSOU || echo HOUVE FALHAS)"; exit $fail; }
parar() { local p; for p in $PRX $SRV; do kill "$p" 2>/dev/null; wait "$p" 2>/dev/null; done; SRV=; PRX=; }
fim() { bash "$S" desconectar >/dev/null 2>&1; parar; umount "$W/m" 2>/dev/null; rm -rf "/tmp/${W##*/}"; }
trap fim EXIT
limpo() { [ ! -e /sys/block/nbd$N/pid ] && [ ! -L /dev/nbd${N}p ] && ! mountpoint -q /run/psbbn-rede-nbd$N; }

[ "$(id -u)" = 0 ] || { echo "rode como root"; exit 1; }
modprobe nbd; [ -b $PSBBN_NBD_DEV ] && limpo || { echo "nbd$N indisponivel"; exit 1; }
[ -f "$LWNBD/Makefile" ] || { echo "falta o lwNBD: rode testes/motor/rodar.sh"; exit 1; }

# compilar ro|rw...: o servidor do PS2, sem ou com a gravacao ligada
compilar() {
  local v
  mkdir -p "$W/m" "$W/run"
  for v in "$@"; do
    cp -r "$LWNBD/." "$W/$v/"; sed -i "s/\.port = 10809/.port = $SPORT/" "$W/$v/servers/nbd/nbd.c"
    [ $v = ro ] || sed -i 's/int gEnableWrite = 0/int gEnableWrite = 1/' "$W/$v/ports/unix/lwnbd-server.c"
    make -C "$W/$v" TARGET=unix lwnbd-server >"$W/$v.log" 2>&1
    [ -x "$W/$v/lwnbd-server" ] || { tail -15 "$W/$v.log"; exit 1; }
  done
}
servidor() { ( cd "$W/run" && exec "$W/${1:-rw}/lwnbd-server" hdd0 ) >"$W/srv.log" 2>&1 & SRV=$!; sleep 1; kill -0 $SRV; }
# rede KB_por_s [bytes_ate_falhar cair|travar|avisar]: passa a conexao por uma rede ruim
rede() { python3 -I "$AQUI/proxy.py" $PPORT $SPORT "$@" >"$W/prx.log" 2>&1 & PRX=$!; sleep 1; export PSBBN_NBD_PORT=$PPORT; }
rede_boa() { kill $PRX; wait $PRX 2>/dev/null; PRX=; export PSBBN_NBD_PORT=$SPORT; }

# cria_disco: a mesma estrutura do PSBBN (APA + exFAT), em $W/run/hdd0
OFF=$(((1+4096+32)*1048576)); SZ=$((400*1048576))
cria_disco() {
  local d="$W/run/hdd0" l n
  truncate -s $((OFF+SZ)) "$d"; l=$(losetup -f --show "$d")
  { printf 'device %s\ninitialize yes\n' $l; for n in 1 4 5 6 7 8 9; do printf 'mkpart __linux.%s 128M EXT2\n' $n; done
    printf 'mkpart __contents 128M PFS\nmkpart PP.SLUS-20001.01.ANTIGO 8M PFS\nmkpart PP.LAUNCHER 8M PFS\nexit\n'; } | "$HLP/PFS Shell.elf" >"$W/disco.log" 2>&1
  printf '\x41\x50\x41\x4a\x2d\x41\x32\x00' | dd of=$l bs=8 count=1 seek=28 conv=notrunc status=none
  printf ',4096MiB,17\n,32MiB,17\n,,07\n' | sfdisk -q $l >>"$W/disco.log" 2>&1
  dd if=$l of="$W/cab" bs=512 count=2 status=none
  "$HLP/PS2 APA Header Checksum Fixer.elf" "$W/cab" | sed -n 8p | awk '{print $6}' | xxd -r -p | dd of=$l conv=notrunc status=none
  sync; losetup -d $l
  l=$(losetup -f --show -o $OFF --sizelimit $SZ "$d"); mkfs.exfat -c 32K -L TST$N $l >/dev/null; losetup -d $l
}
# O Linux solta o "loop" anterior com atraso; insiste um pouco antes de desistir.
abre() {
  local i
  for i in 1 2 3 4 5 6 7 8 9 10; do
    mount -t exfat -o "loop,offset=$OFF,sizelimit=$SZ,$1" "$W/run/hdd0" "$W/m" 2>"$W/mount.log" && return 0
    sleep 0.5
  done
  cat "$W/mount.log"; return 1
}
iso() { python3 -I "$AQUI/iso.py" "$@"; }

# Kit proprio: as mesmas ferramentas, com registros e capas separados dos da pessoa.
kit_separado() {
  mkdir -p "$W/kit/logs" "$W/kit/icons"; ln -s "$KIT/scripts" "$W/kit/scripts"
  cp -r "$KIT/icons/." "$W/kit/icons/"; export PSBBN_TOOLKIT="$W/kit"
}
com() { local l r; l=$(losetup -f --show "$W/run/hdd0"); "$@" $l; r=$?; sync; losetup -d $l; return $r; }
_toc() { "$HLP/HDL Dump.elf" toc $1 | awk '/^0x/{print $NF}' | sort; }
toc() { com _toc; }
_le() { printf 'device %s\nmount %s\ncd res\nlcd %s\nget %s\numount\nexit\n' "$3" "$1" "$W" "$2" | "$HLP/PFS Shell.elf" >/dev/null 2>&1; }
le() { rm -f "$W/info.sys" "$W/jkt_001.png"; com _le "$1" "$2"; cat "$W/$2"; }
_cab() { ( cd "$W" && "$HLP/HDL Dump.elf" dump_header $2 "$1" >/dev/null 2>&1; cat system.cnf ); }
