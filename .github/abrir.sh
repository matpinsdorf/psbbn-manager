#!/bin/bash
# O programa empacotado abre mesmo? abrir.sh RID: abre, espera 15 s e confere se continua de pe.
set -uo pipefail
cd "$(dirname "$0")/../saida/$1"
export PSBBN_DADOS="$PWD/dados"
case "$1" in
  win-*)   ./bin/PSBBN-Gerenciador.exe & ;;
  linux-*) xvfb-run -a ./PSBBN-Gerenciador/PSBBN-Gerenciador & ;;
  osx-*)   "./dmg/PSBBN Gerenciador.app/Contents/MacOS/PSBBN-Gerenciador" & ;;
esac
P=$!; sleep 15
kill -0 $P || { echo "o programa fechou sozinho"; exit 1; }
[ -f dados/motor/ps2-nbd.sh ] || { echo "a janela nao chegou a abrir"; kill $P; exit 1; }
kill $P; echo "abriu e ficou de pe"
