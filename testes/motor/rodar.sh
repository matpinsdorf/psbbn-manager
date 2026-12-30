#!/bin/bash
# Testes do motor, como root num Linux ja preparado (motor/preparar.sh).
#   rodar.sh                      todos, alguns ao mesmo tempo
#   rodar.sh "gravar cair" nbd    so estes
#   TUDO=1 rodar.sh ...           mostra a saida inteira
#   PRIMEIRO=8 rodar.sh ...       usa de /dev/nbd9 em diante
cd "$(dirname "$0")" || exit 1
export LWNBD="${LWNBD:-/var/cache/psbbn-testes/lwnbd}"
VERSAO=15f1c14536d662e2e00d38d0aa91ef24149e8b96      # a que vem no RiptOPL
if [ ! -f "$LWNBD/Makefile" ]; then
  mkdir -p "$LWNBD"
  curl -fsSL --retry 3 "https://github.com/bignaux/lwNBD/archive/$VERSAO.tar.gz" | tar xz -C "$LWNBD" --strip-components=1 || exit 1
fi
for p in make gcc xxd identify; do command -v $p >/dev/null || { echo "falta o programa $p"; exit 1; }; done

[ $# -gt 0 ] || set -- nbd "gravar normal" "gravar cair" "gravar travar" "gravar ctrlc" "gravar lento" \
                       "colecao certo" "colecao cair" "detalhes certo" "detalhes cair"
SAIDAS=$(mktemp -d /tmp/psbbn-teste-saidas.XXXXXX); trap 'rm -rf "/tmp/${SAIDAS##*/}"' EXIT
JUNTOS=$(( $(nproc) / 2 )); [ $JUNTOS -ge 2 ] || JUNTOS=2; [ $JUNTOS -le 6 ] || JUNTOS=6
n=0
for teste in "$@"; do
  n=$((n+1)); while [ "$(jobs -rp | wc -l)" -ge $JUNTOS ]; do wait -n; done
  ( i=$(date +%s); read -r nome parte <<< "$teste"
    timeout 240 bash "teste-$nome.sh" "$parte" $((n+${PRIMEIRO:-3})) >"$SAIDAS/$n" 2>&1; r=$?
    echo $r >"$SAIDAS/$n.codigo"; echo $(($(date +%s)-i)) >"$SAIDAS/$n.tempo" ) &
done
wait
n=0; ruins=0
for teste in "$@"; do
  n=$((n+1)); r=$(cat "$SAIDAS/$n.codigo")
  printf '%-16s %3d passaram, %d falharam, saida %s, %ss\n' "$teste" "$(grep -c '^PASSOU' "$SAIDAS/$n")" "$(grep -c '^FALHOU' "$SAIDAS/$n")" "$r" "$(cat "$SAIDAS/$n.tempo")"
  if [ -n "${TUDO:-}" ]; then grep -v '@@ progresso' "$SAIDAS/$n"; elif [ "$r" != 0 ]; then { grep -B8 '^FALHOU' "$SAIDAS/$n"; tail -5 "$SAIDAS/$n"; } | grep -v '@@ progresso'; fi
  [ "$r" = 0 ] || ruins=$((ruins+1))
done
[ $ruins = 0 ] && echo "TODOS OS TESTES PASSARAM" || { echo "$ruins COM FALHA"; exit 1; }
