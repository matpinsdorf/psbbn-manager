#!/bin/bash
# Does the packaged program really open? smoke.sh RID: opens it, waits 15 s and checks that it is still up.
set -uo pipefail
cd "$(dirname "$0")/../out/$1"
export PSBBN_DATA="$PWD/data"
case "$1" in
  win-*)   ./bin/PSBBN-Manager.exe & ;;
  linux-*) xvfb-run -a ./PSBBN-Manager/PSBBN-Manager & ;;
  osx-*)   "./dmg/PSBBN Manager.app/Contents/MacOS/PSBBN-Manager" & ;;
esac
P=$!; sleep 15
kill -0 $P || { echo "the program closed by itself"; exit 1; }
[ -f data/engine/ps2-nbd.sh ] || { echo "the window never opened"; kill $P; exit 1; }
kill $P; echo "it opened and stayed up"
