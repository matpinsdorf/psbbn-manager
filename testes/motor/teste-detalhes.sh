#!/bin/bash
# Artes, ficha, widescreen e memory card, baixados de verdade: teste-detalhes.sh certo|cair N
NOME=detalhes; . "$(dirname "$0")/base.sh"
export PSBBN_NBD_TIMEOUT=8
compilar rw; kit_separado; cria_disco
G="$W/pc/God of War II (USA).iso"; P="$W/pc/Pepsiman (Japan).cue"; mkdir "$W/pc"; iso "$G" SCUS_974.81; iso "${P%.cue}.bin" SLPS_017.62 ps1
abre rw || exit 1; mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/Ember/games" "$W/m/ART" "$W/m/CFG"
printf '5.1.2\nAPA_SIZE = 4096\nLANG = por\n' > "$W/m/version.txt"
iso "$W/m/DVD/Antigo.iso" SLUS_200.01; printf 'Title=Meu nome\r\n$Compatibility=3\r\n' > "$W/m/CFG/SLUS_200.01.cfg"; cp "$W/m/CFG/SLUS_200.01.cfg" "$W/antigo.cfg"
umount "$W/m"
printf 'DVD|%s\nEMBER|%s\n' "$G" "$P" > "$W/fila"
detalhado() { abre ro; ls "$W/m/ART" "$W/m/CFG" "$W/m/CHT" 2>/dev/null | tr '\n' ' '; echo; }
if [ "$PARTE" = certo ]; then
  servidor; PSBBN_EVENTOS=1 bash "$S" fila 127.0.0.1 "$W/fila" 2>&1 | tee "$W/a.log" | grep -v '@@ progresso'; [ ${PIPESTATUS[0]} = 0 ]; t $? "fila com detalhes"
  detalhado
  for a in COV BG SCR; do for g in SCUS_974.81 SLPS_017.62; do ls "$W/m/ART/${g}_$a."* >/dev/null 2>&1; t $? "$g tem $a"; done; done
  for g in SCUS_974.81 SLPS_017.62; do cat "$W/m/CFG/$g.cfg" | cut -c1-110 | sed 's/^/     /'; grep -q '^Title=' "$W/m/CFG/$g.cfg" && { [ $g = SLPS_017.62 ] || grep -q '^Description=' "$W/m/CFG/$g.cfg"; }; t $? "$g tem ficha"; done
  [ -s "$W/m/CHT/SCUS_974.81.cht" ] && grep -q '^\$EnableCheat=1' "$W/m/CFG/SCUS_974.81.cfg"; t $? "widescreen baixado e ligado"
  [ ! -d "$W/m/VMC" ] || [ -z "$(ls "$W/m/VMC")" ]; t $? "sem memory card virtual (desligado)"
  cmp -s "$W/antigo.cfg" "$W/m/CFG/SLUS_200.01.cfg"; t $? "jogo antigo intacto"; [ -z "$(find "$W/m" -name '.psbbn*' -o -name '*.parte')" ]; t $? "sem sobras"; umount "$W/m"
  toc | grep -c "PP.SCUS-97481\|PP.SLPS-01762" | grep -qx 2; t $? "os dois na Colecao"
  PSBBN_VMC=1 bash "$S" completar 127.0.0.1 > "$W/b.log" 2>&1; t $? "completar com memory card"; grep -E "OK|AVISO" "$W/b.log"
  abre ro; ls -l "$W/m/VMC" | tail -n +2 | awk '{print "     "$5, $9}'; [ "$(stat -c %s "$W/m/VMC/SCUS_974.81_0.bin" 2>/dev/null || ls -l "$W/m/VMC" | awk 'NR==2{print $5}')" -gt 8000000 ]; t $? "memory card criado"
  grep -q '^\$VMC_0=' "$W/m/CFG/SCUS_974.81.cfg" && grep -q 'Compatibility=3' "$W/m/CFG/SLUS_200.01.cfg" && grep -q '^Title=Meu nome' "$W/m/CFG/SLUS_200.01.cfg"; t $? "ficha antiga so ganhou linhas"; umount "$W/m"
  tar -xzOf "$(ls "$W"/bkp/fichas-*.gz | tail -1)" ./CFG/SLUS_200.01.cfg | cmp -s - "$W/antigo.cfg"; t $? "ficha antiga guardada no PC"
  PSBBN_VMC=1 bash "$S" completar 127.0.0.1 > "$W/c.log" 2>&1; grep -q " 0 arquivos novos" "$W/c.log" && grep -q "em dia" "$W/c.log"; t $? "rodar de novo nao muda nada: $(grep 'arquivos novos' "$W/c.log")"
else
  servidor; rede 20000 1700000 cair
  export PSBBN_COLECAO=1; printf 'DVD|%s\n' "$G" > "$W/fila"
  PSBBN_EVENTOS=1 timeout 70 bash "$S" fila 127.0.0.1 "$W/fila" > "$W/a.log" 2>&1; r=$?; [ $r != 0 ] && grep -q provocada "$W/prx.log" && grep -q "ja aparecem no RiptOPL" "$W/a.log"; t $? "queda depois de copiar ($r: $(grep ERRO "$W/a.log" | head -1 | cut -c1-100))"; grep "@@ etapa" "$W/a.log" | tail -1 | grep -q "Enviando artes"; t $? "a queda foi no envio das artes"
  bash "$S" desconectar >/dev/null 2>&1; parar; [ "$(cat "$W/bkp/completar")" = "DVD/God of War II (USA).iso" ]; t $? "lembra o que falta completar"
  export PSBBN_NBD_PORT=$SPORT; servidor; bash "$S" reparar 127.0.0.1 > "$W/r.log" 2>&1; t $? "reparar"; bash "$S" completar 127.0.0.1 > "$W/b.log" 2>&1; t $? "completar depois da queda"; grep -E "OK|ERRO" "$W/b.log"
  detalhado; ls "$W/m/ART/SCUS_974.81_COV."* "$W/m/ART/SCUS_974.81_BG."* >/dev/null && [ -s "$W/m/CHT/SCUS_974.81.cht" ] && grep -q EnableCheat "$W/m/CFG/SCUS_974.81.cfg"; t $? "tudo no lugar"; for f in "$W"/m/ART/*; do identify "$f" >/dev/null 2>&1 || echo "imagem ruim $f"; done | grep -c ruim | grep -qx 0; t $? "imagens inteiras"
  [ -z "$(find "$W/m" -name '.psbbn*')" ]; t $? "sem sobras"; umount "$W/m"; [ ! -e "$W/bkp/completar" ]; t $? "nada mais pendente"; toc | grep -q PP.SCUS-97481; t $? "na Colecao"
fi
resultado
