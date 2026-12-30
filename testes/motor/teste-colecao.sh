#!/bin/bash
# Atalhos na Colecao do PSBBN: teste-colecao.sh certo|cair N
NOME=colecao; . "$(dirname "$0")/base.sh"
export PSBBN_DETALHES=0 PSBBN_NBD_TIMEOUT=8
compilar rw; kit_separado; cria_disco
abre rw || exit 1; mkdir -p "$W/m/DVD" "$W/m/CD" "$W/m/Ember/games" "$W/m/ART"
printf '5.1.2\nAPA_SIZE = 4096\nLANG = por\n' > "$W/m/version.txt"
iso "$W/m/DVD/Antigo.iso" SLUS_200.01; iso "$W/m/DVD/Oculto.iso" SLUS_200.02; printf '#SECTION_ORDER=ps2\n\nOculto|SLUS_200.02||DVD|Oculto.iso||PP.SLUS-20002.01.OCULTO\n' > "$W/m/exclude.list"
umount "$W/m"; T0=$(toc); mkdir "$W/pc"; J="$W/pc/God of War II (USA).iso"; iso "$J" SCUS_974.81; cp "$W/run/hdd0" "$W/antes" --sparse=always

if [ "$PARTE" = certo ]; then
  servidor; PSBBN_EVENTOS=1 bash "$S" adicionar 127.0.0.1 "$J" 2>&1 | tee "$W/a.log" | grep -v '@@ progresso'; [ ${PIPESTATUS[0]} = 0 ]; t $? "adicionar com Colecao"
  parar; T1=$(toc); NOVO=$(comm -13 <(echo "$T0") <(echo "$T1")); echo "novo: $NOVO"; [ "$(echo "$NOVO" | wc -l)" = 1 ] && [[ "$NOVO" == PP.SCUS-97481.01.* ]] && [ -z "$(comm -23 <(echo "$T0") <(echo "$T1"))" ]; t $? "so um atalho novo, o oculto continua oculto"
  le "$NOVO" info.sys | tee "$W/i" | head -2; grep -q '^title = God of War' "$W/i" && grep -q '^title_id = SCUS-97481' "$W/i"; t $? "nome e codigo no atalho"
  le "$NOVO" jkt_001.png > "$W/capa.png"; identify "$W/capa.png" | cut -d' ' -f2,3 | grep -q "PNG 256x256"; t $? "capa valida"
  com _cab "$NOVO"; grep -q "arg = God of War II (USA).iso" "$W/system.cnf" && grep -q "titleid = SCUS_974.81" "$W/system.cnf"; t $? "atalho abre o jogo certo"
  servidor; bash "$S" colecao 127.0.0.1 | tee "$W/b.log"; grep -q "ja esta em dia" "$W/b.log"; t $? "rodar de novo nao duplica"; parar; [ "$(toc)" = "$T1" ]; t $? "tabela igual"
  l=$(losetup -f --show "$W/run/hdd0"); python3 -I "$MOTOR/ps2_rede.py" apa-restaurar "$(ls "$W"/bkp/particoes-*.gz | tail -1)" $l; t $? "backup da tabela restaura"; losetup -d $l; [ "$(toc)" = "$T0" ]; t $? "voltou a tabela de antes"
  [ -z "$(ls -A /tmp/psbbn-colecao 2>/dev/null)" ]; t $? "sem temporarios"
else
  abre rw; cp "$J" "$W/m/DVD/"; umount "$W/m"
  # cai em varios pontos diferentes da criacao do atalho
  for corte in 3000 9000 40000 300000; do
    cp --sparse=always "$W/antes" "$W/run/hdd0"; abre rw; cp "$J" "$W/m/DVD/"; umount "$W/m"; : > "$W/kit/logs/rede-atalho-em-andamento"
    servidor; bash "$S" reparar 127.0.0.1 >/dev/null 2>&1; rede 4000 $corte cair
    timeout 60 bash "$S" colecao 127.0.0.1 > "$W/c.log" 2>&1; r=$?; [ $r != 0 ] && grep -q provocada "$W/prx.log"; t $? "queda apos $corte bytes gravados foi percebida ($r: $(grep ERRO "$W/c.log" | head -1 | cut -c1-90))"
    bash "$S" desconectar >/dev/null 2>&1; parar; export PSBBN_NBD_PORT=$SPORT; servidor
    if ! bash "$S" colecao 127.0.0.1 > "$W/d.log" 2>&1; then bash "$S" reparar 127.0.0.1 > "$W/e.log" 2>&1; echo "   (precisou de reparar: $(grep -E 'OK|ERRO' "$W/e.log" | sed -n 2p | cut -c1-90))"; bash "$S" colecao 127.0.0.1 > "$W/d.log" 2>&1; fi
    grep -q "Na Colecao do PSBBN: God of War" "$W/d.log" || grep -q "em dia" "$W/d.log"; t $? "segunda tentativa conclui"; parar
    T1=$(toc); NOVO=$(comm -13 <(echo "$T0") <(echo "$T1")); [ "$(echo "$NOVO" | wc -l)" = 1 ] && [ -z "$(comm -23 <(echo "$T0") <(echo "$T1"))" ]; t $? "tabela certa: $NOVO"
    le "$NOVO" info.sys | grep -q "title = God of War"; t $? "atalho completo"
  done
fi
resultado
