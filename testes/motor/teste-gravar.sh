#!/bin/bash
# Copiar jogos: teste-gravar.sh normal|cair|travar|ctrlc|lento N
NOME=gravar; . "$(dirname "$0")/base.sh"
export PSBBN_COLECAO=0 PSBBN_DETALHES=0
if [ "$PARTE" = normal ]; then compilar ro rw; else compilar rw; fi
cria_disco; abre rw || exit 1
mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/APPS/A/B" "$W/m/Ember/games"; echo 5.1.2 > "$W/m/version.txt"; echo lista > "$W/m/DVD/games.bin"
for i in 1 2 3 4 5 6; do head -c 5M /dev/urandom > "$W/m/DVD/jogo$i.iso"; done
rm "$W/m/DVD/jogo2.iso"; head -c 9M /dev/urandom > "$W/m/DVD/fragmentado.iso"; echo x > "$W/m/APPS/A/B/x.elf"
umount "$W/m"
soma() { abre ro && ( cd "$W/m" && find . -type f ! -name games.bin ! -name '*Novo*' -exec sha256sum {} + | sort -k2 ); umount "$W/m"; }
frente() { python3 -I "$AQUI/extensoes.py" "$W/run/hdd0" $OFF; }
saudavel() { local l; l=$(losetup -r -f --show -o $OFF --sizelimit $SZ "$W/run/hdd0"); fsck.exfat -n $l >"$W/fsck.log" 2>&1; local r=$?; losetup -d $l; [ $r = 0 ] || tail -5 "$W/fsck.log"; return $r; }
jogo() { head -c "$2" /dev/urandom > "$1"; printf CD001 | dd of="$1" bs=1 seek=32769 conv=notrunc status=none; }
A=$(soma); F=$(frente); J="$W/Jogo Novo (Brasil) - Edição.iso"
igual() { [ "$(soma)" = "$A" ]; t $? "jogos antigos intactos ($1)"; [ "$(frente)" = "$F" ]; t $? "area do PSBBN intocada ($1)"; saudavel; t $? "disco sem erros ($1)"; }
chegou() { abre ro; cmp -s "$J" "$W/m/DVD/$(basename "$J")"; t $? "jogo novo identico ao do PC"; [ ! -e "$W/m/DVD/games.bin" ]; t $? "lista antiga do OPL removida"; [ -z "$(ls -A "$W/m/DVD" | grep parte)" ]; t $? "sem sobras"; umount "$W/m"; }

if [ "$PARTE" = normal ]; then
  H=$(python3 -I "$AQUI/extensoes.py" "$W/run/hdd0"); servidor ro
  bash "$S" testar-gravacao 127.0.0.1; [ $? = 1 ] && limpo; t $? "PS2 com gravacao desligada: recusa e avisa"
  [ "$(python3 -I "$AQUI/extensoes.py" "$W/run/hdd0")" = "$H" ]; t $? "disco identico byte a byte"; parar
  servidor rw
  bash "$S" testar 127.0.0.1; t $? "testar (so leitura) antes, como no uso real"
  bash "$S" testar-gravacao 127.0.0.1; t $? "testar-gravacao"; limpo; t $? "desconectou"; igual "apos teste de 1 MB"
  jogo "$J" 40000000
  bash "$S" adicionar 127.0.0.1 "$J"; t $? "adicionar"; limpo; t $? "desconectou"; igual "apos adicionar"; chegou
  bash "$S" adicionar 127.0.0.1 "$J"; [ $? = 1 ]; t $? "recusa jogo repetido"
  L=$(losetup -r -f --show -o $OFF --sizelimit $SZ "$W/run/hdd0"); bash "$S" testar 127.0.0.1; [ $? = 1 ]; t $? "recusa quando ja ha outro disco do PSBBN no PC"; losetup -d $L
  echo texto > "$W/Novo ruim.iso"; bash "$S" adicionar 127.0.0.1 "$W/Novo ruim.iso"; [ $? = 1 ]; t $? "recusa arquivo que nao e jogo"
  jogo "$W/Novo grande.iso" 40000; truncate -s 3G "$W/Novo grande.iso"; bash "$S" adicionar 127.0.0.1 "$W/Novo grande.iso"; [ $? = 1 ]; t $? "recusa jogo que nao cabe"
  echo "-- fila com pausa"
  jogo "$W/Novo A.iso" 9000000; jogo "$W/Novo B.iso" 30000000; echo x > "$W/Novo ruim2.iso"; printf 'DVD|%s\nDVD|%s\nCD|%s\n' "$W/Novo A.iso" "$W/Novo ruim2.iso" "$W/Novo B.iso" > "$W/fila"
  rede 8000      # devagar, para a pausa cair no meio da copia
  ( while ! grep -q "jogo 2 copiando" "$W/f1.log" 2>/dev/null; do sleep 0.05; done; touch "$W/pausar" ) &
  PSBBN_EVENTOS=1 PSBBN_PAUSA="$W/pausar" bash "$S" fila 127.0.0.1 "$W/fila" > "$W/f1.log" 2>&1; [ $? = 75 ]; t $? "pausou no meio da fila"; limpo; t $? "pausado = desconectado"
  grep -q "jogo 0 pronto" "$W/f1.log" && grep -q "jogo 1 erro" "$W/f1.log" && grep -q "jogo 2 pausado" "$W/f1.log"; t $? "situacao de cada jogo"; igual "com a copia pausada"; rede_boa
  rm "$W/pausar"; printf 'CD|%s\n' "$W/Novo B.iso" > "$W/fila"; I=$(ls "$W"/bkp/indice-* | wc -l)
  PSBBN_EVENTOS=1 PSBBN_PAUSA="$W/pausar" bash "$S" fila 127.0.0.1 "$W/fila" > "$W/f2.log" 2>&1; t $? "retomou a fila"; [ "$(ls "$W"/bkp/indice-* | wc -l)" = "$I" ] && grep -q "indice ja guardado" "$W/f2.log"; t $? "retomada sem refazer o indice"
  grep -cE '^@@ progresso [0-9]+ [0-9]+ [0-9]+$' "$W/f2.log" | grep -qv '^0$'; t $? "progresso para a interface"
  abre ro; cmp -s "$W/Novo A.iso" "$W/m/DVD/Novo A.iso" && cmp -s "$W/Novo B.iso" "$W/m/CD/Novo B.iso"; t $? "os dois jogos identicos"; [ -z "$(find "$W/m" -name '*.parte')" ]; t $? "sem sobras da pausa"; umount "$W/m"
  PSBBN_EVENTOS=1 bash "$S" listar 127.0.0.1 | grep -c '^@@ item' | grep -qx 9; t $? "listar mostra os 9 jogos"
  echo "-- apagar copias incompletas"
  jogo "$W/Novo C.iso" 40000000; printf 'DVD|%s\n' "$W/Novo C.iso" > "$W/fila"
  rede 8000
  ( while ! grep -q "progresso [1-9]" "$W/f3.log" 2>/dev/null; do sleep 0.02; done; touch "$W/pausar" ) &
  PSBBN_EVENTOS=1 PSBBN_PAUSA="$W/pausar" bash "$S" fila 127.0.0.1 "$W/fila" > "$W/f3.log" 2>&1; [ $? = 75 ]; t $? "pausou o terceiro"; rm "$W/pausar"; rede_boa
  abre ro; [ "$(find "$W/m" -name '*.parte' | wc -l)" = 1 ]; t $? "ha uma copia incompleta"; ls -lR "$W/m" | grep -v parte | grep -c '\.iso' > "$W/n1"; umount "$W/m"
  bash "$S" limpar 127.0.0.1 | grep "1 copias incompletas"; t $? "limpar apagou uma"
  abre ro; [ -z "$(find "$W/m" -name '*.parte')" ] && [ "$(ls -lR "$W/m" | grep -c '\.iso')" = "$(cat "$W/n1")" ]; t $? "so a incompleta saiu"; umount "$W/m"; igual "depois de limpar"
  echo "-- PS1"
  psx() { python3 -I -c 'import os,sys;b=bytearray(os.urandom(2352*int(sys.argv[2])));b[:12]=b"\0"+b"\xff"*10+b"\0";b[37657:37662]=b"CD001";open(sys.argv[1],"wb").write(b)' "$1" $2; }
  Q="$W/Novo PS1 (Brasil).cue"; psx "$W/Novo PS1 (Track 1).bin" 4000; head -c 2352000 /dev/urandom > "$W/Novo PS1 (Track 2).bin"
  printf 'FILE "Novo PS1 (Track 1).bin" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\nFILE "Novo PS1 (Track 2).bin" BINARY\r\n  TRACK 02 AUDIO\r\n    INDEX 01 00:00:00\r\n' > "$Q"
  bash "$S" adicionar 127.0.0.1 "$Q"; t $? "adicionar PS1"; abre ro; D="$W/m/Ember/games/Novo PS1 (Brasil)"
  for f in "$Q" "$W/Novo PS1 (Track 1).bin" "$W/Novo PS1 (Track 2).bin"; do cmp -s "$f" "$D/$(basename "$f")"; t $? "PS1 identico: $(basename "$f")"; done; [ "$(ls -A "$D" | wc -l)" = 3 ]; t $? "PS1 sem sobras"; umount "$W/m"
  bash "$S" adicionar 127.0.0.1 "$Q" | grep -v x; [ ${PIPESTATUS[0]} = 1 ]; t $? "recusa PS1 repetido"
  psx "$W/Novo Uno.iso" 3000; printf 'FILE "Outro Nome.iso" BINARY\r\n    TRACK 01 MODE2/2352\r\n      INDEX 01 00:00:00\r\n' > "$W/Novo Uno.cue"; C0=$(sha256sum < "$W/Novo Uno.cue")
  bash "$S" adicionar 127.0.0.1 "$W/Novo Uno.cue"; t $? "adicionar PS1 com .iso e nome trocado"; abre ro; D="$W/m/Ember/games/Novo Uno"
  cmp -s "$W/Novo Uno.iso" "$D/Novo Uno.bin"; t $? "virou .bin identico"; [ "$(head -1 "$D/Novo Uno.cue" | tr -d '\r')" = 'FILE "Novo Uno.bin" BINARY' ] && [ "$(tail -n +2 "$D/Novo Uno.cue" | sha256sum)" = "$(tail -n +2 "$W/Novo Uno.cue" | sha256sum)" ]; t $? ".cue corrigido so no nome"; [ "$(sha256sum < "$W/Novo Uno.cue")" = "$C0" ]; t $? "arquivo do PC nao mudou"; umount "$W/m"
  printf 'FILE "Novo sumido.bin" BINARY\n' > "$W/Novo b.cue"; bash "$S" adicionar 127.0.0.1 "$W/Novo b.cue"; [ $? = 1 ]; t $? "recusa PS1 sem o .bin"
  igual "apos recusas"; limpo; t $? "nada conectado"; parar
  echo "-- desfazendo pelo backup do indice"
  B=$(ls "$W"/bkp/*.gz | sed -n 2p); L=$(losetup -f --show -o $OFF --sizelimit $SZ "$W/run/hdd0")
  python3 -I "$MOTOR/ps2_rede.py" indice-restaurar "$B" $L; t $? "indice restaurado"; losetup -d $L
  igual "apos restaurar"; abre ro; [ ! -e "$W/m/DVD/$(basename "$J")" ] && [ -e "$W/m/DVD/jogo1.iso" ]; t $? "voltou ao estado de antes do jogo novo"; umount "$W/m"
  echo "-- disco com erro"
  python3 -I - "$W/run/hdd0" $OFF <<'PY'
import struct,sys
f=open(sys.argv[1],"r+b"); o=int(sys.argv[2]); f.seek(o+88); heap=struct.unpack("<I",f.read(4))[0]*512
f.seek(o+heap+40); f.write(b"\0"*8)
PY
  if saudavel >/dev/null; then t 1 "o erro plantado deveria aparecer"; fi
  servidor rw; bash "$S" testar-gravacao 127.0.0.1; [ $? = 1 ]; t $? "recusa gravar em disco com erro"
  bash "$S" reparar 127.0.0.1; t $? "reparar"; parar; igual "apos reparo"
elif [ "$PARTE" = lento ]; then
  J="$W/Novo Lento.iso"; jogo "$J" 4000000; servidor rw; rede 200
  bash "$S" adicionar 127.0.0.1 "$J"; t $? "rede de 0,2 MB/s nao derruba a conexao"; parar; limpo; t $? "desconectou"; igual "apos rede lenta"; chegou
else
  servidor rw; jogo "$J" 30000000
  export PSBBN_NBD_TIMEOUT=10
  if [ "$PARTE" = ctrlc ]; then rede 4000 20000000 avisar; else rede 6000 27500000 $PARTE; fi
  if [ "$PARTE" = ctrlc ]; then
    python3 -I "$AQUI/ctrlc.py" "$W/prx.log" bash "$S" adicionar 127.0.0.1 "$J" 2>&1 | tee "$W/int.log"; grep -q "Interrompido" "$W/int.log"; t $? "Ctrl+C no meio da copia"
  else
    timeout 80 bash "$S" adicionar 127.0.0.1 "$J"; r=$?; [ $r = 3 ]; t $? "falha no meio foi percebida (codigo $r)"
    grep -q "falha provocada" "$W/prx.log"; t $? "a falha aconteceu mesmo no meio da copia"
  fi
  limpo; t $? "nada ficou preso"
  parar; [ "$(soma)" = "$A" ]; t $? "jogos antigos intactos logo apos a falha"; [ "$(frente)" = "$F" ]; t $? "area do PSBBN intocada"
  abre ro; ls -lA "$W/m/DVD" | grep -i novo; [ ! -e "$W/m/DVD/$(basename "$J")" ]; t $? "jogo pela metade nao aparece como pronto"; umount "$W/m"
  unset PSBBN_NBD_TIMEOUT; servidor rw; rede 6000
  if saudavel; then echo "(disco saudavel apos a falha)"; else echo "(disco precisa de reparo)"; bash "$S" reparar 127.0.0.1; t $? "reparar"; fi
  bash "$S" adicionar 127.0.0.1 "$J" | tee "$W/ret.log"; [ ${PIPESTATUS[0]} = 0 ]; t $? "segunda tentativa conclui"
  grep -q Retomando "$W/ret.log"; t $? "retomou em vez de recomecar"
  parar; limpo; t $? "desconectou"; igual "no fim"; chegou
fi
resultado
