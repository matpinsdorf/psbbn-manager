#!/bin/bash
# Engine tests, as root on a Linux that is already set up (engine/prepare.sh).
#   run.sh                       all of them, some at the same time
#   run.sh "copy drop" nbd       only these
#   ALL=1 run.sh ...             show the whole output
#   FIRST=8 run.sh ...           use /dev/nbd9 onwards
cd "$(dirname "$0")" || exit 1
export LWNBD="${LWNBD:-/var/cache/psbbn-tests/lwnbd}"
VERSION=15f1c14536d662e2e00d38d0aa91ef24149e8b96      # the one that comes with RiptOPL
if [ ! -f "$LWNBD/Makefile" ]; then
  mkdir -p "$LWNBD"
  curl -fsSL --retry 3 "https://github.com/bignaux/lwNBD/archive/$VERSION.tar.gz" | tar xz -C "$LWNBD" --strip-components=1 || exit 1
fi
for p in make gcc xxd identify; do command -v $p >/dev/null || { echo "the program $p is missing"; exit 1; }; done

[ $# -gt 0 ] || set -- nbd "copy normal" "copy drop" "copy hang" "copy ctrlc" "copy slow" \
                       "collection normal" "collection drop" "details normal" "details drop"
OUT=$(mktemp -d /tmp/psbbn-test-output.XXXXXX); trap 'rm -rf "/tmp/${OUT##*/}"' EXIT
TOGETHER=$(( $(nproc) / 2 )); [ $TOGETHER -ge 2 ] || TOGETHER=2; [ $TOGETHER -le 6 ] || TOGETHER=6
n=0
for test in "$@"; do
  n=$((n+1)); while [ "$(jobs -rp | wc -l)" -ge $TOGETHER ]; do wait -n; done
  ( i=$(date +%s); read -r name part <<< "$test"
    timeout 240 bash "test-$name.sh" "$part" $((n+${FIRST:-3})) >"$OUT/$n" 2>&1; r=$?
    echo $r >"$OUT/$n.code"; echo $(($(date +%s)-i)) >"$OUT/$n.time" ) &
done
wait
n=0; bad=0
for test in "$@"; do
  n=$((n+1)); r=$(cat "$OUT/$n.code")
  printf '%-18s %3d passed, %d failed, exit code %s, %ss\n' "$test" "$(grep -c '^PASS' "$OUT/$n")" "$(grep -c '^FAIL' "$OUT/$n")" "$r" "$(cat "$OUT/$n.time")"
  if [ -n "${ALL:-}" ]; then grep -v '@@ progress' "$OUT/$n"; elif [ "$r" != 0 ]; then { grep -B8 '^FAIL' "$OUT/$n"; tail -5 "$OUT/$n"; } | grep -v '@@ progress'; fi
  [ "$r" = 0 ] || bad=$((bad+1))
done
[ $bad = 0 ] && echo "ALL TESTS PASSED" || { echo "$bad FAILED"; exit 1; }
