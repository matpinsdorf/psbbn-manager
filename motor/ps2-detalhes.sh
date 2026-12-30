#!/usr/bin/env bash
#
# Prepara no PC o que o instalador original poe em volta de cada jogo: artes do
# RiptOPL (capa, fundo, logo, fotos da tela), ficha (CFG), widescreen (CHT) e
# memory card virtual (VMC).
# Parte do PSBBN Gerenciador (GPL-3.0-or-later).
#
# Usa as proprias funcoes do Game-Installer.sh, apontadas para uma pasta do PC.
# So o que e novo ou mudou fica em PASTA_PRONTA; o ps2-nbd.sh leva para o PS2.
#
# Uso (chamado pelo ps2-nbd.sh, com a particao de jogos aberta para leitura):
#   ps2-detalhes.sh PASTA_OPL_MONTADA PASTA_PRONTA [ARQUIVO_NO_PS2...]
#   Sem arquivos, confere todos os jogos.
#
# Variaveis: PSBBN_WIDESCREEN=0  nao baixa os cheats de widescreen
#            PSBBN_VMC=1         cria memory cards virtuais para os jogos de PS2

set -u
export LC_ALL=C.UTF-8
PS2="$1"; READY="$2"; shift 2
HELPER="$(dirname "$(readlink -f "$0")")/ps2_rede.py"
TOOLKIT="${PSBBN_TOOLKIT:-/root/PSBBN-Definitive-Project}"

ok()    { printf '  [ OK ] %s\n' "$*"; }
info()  { printf '         %s\n' "$*"; }
die()   { printf '  [ERRO] %s\n' "$*" >&2; exit 1; }
event() { [[ -z "${PSBBN_EVENTOS:-}" ]] || printf '@@ %s\n' "$*"; }

[[ -f "$TOOLKIT/scripts/Game-Installer.sh" && -f "$TOOLKIT/scripts/venv/bin/activate" ]] \
    || die "As ferramentas do PSBBN nao estao instaladas. Abra o PSBBN Gerenciador e clique em Preparar."
cd "$TOOLKIT" || exit 1
. scripts/venv/bin/activate

. <(sed -n '/^TOOLKIT_PATH=/,/^LINUX_PARTITIONS=/p' scripts/Game-Installer.sh)
for name in flatten_xml opl_manager_id opl_game_art create_cfg WIDESCREEN_CHEATS CREATE_PS2_VMC; do
    . <(awk -v n="$name()" 'index($0, n) == 1 {p = 1} p; p && /^}/ {exit}' "$TOOLKIT/scripts/Game-Installer.sh")
    declare -F "$name" >/dev/null || die "O instalador original mudou: falta a funcao $name."
done

WORK="/tmp/psbbn-detalhes-trabalho/$$"
mkdir -p /tmp/psbbn-detalhes-trabalho "$LOGS_DIR" && mkdir "$WORK" || die "Nao consegui criar $WORK."
trap 'rm -rf "/tmp/psbbn-detalhes-trabalho/$$"' EXIT
export TMPDIR="$WORK"
LOG_FILE="$LOGS_DIR/rede-detalhes.log"
{ echo "########"; date; } >> "$LOG_FILE"

python3 -I "$HELPER" listas "$PS2" "$TOOLKIT" "$WORK" "$@" || exit 1
PS2_LIST="$WORK/ps2.list"; EMBER_LIST="$WORK/ember.list"; ALL_TITLES="$WORK/titles.list"
cat "$EMBER_LIST" "$PS2_LIST" > "$ALL_TITLES"
collection_count=$(grep -c . "$ALL_TITLES")
ps2_count=$(grep -c . "$PS2_LIST")
if (( collection_count == 0 )); then
    ok "Nenhum jogo para completar."
    exit 0
fi

# Copia de mentira da particao: o que nao muda entra como atalho, o que as
# funcoes podem editar entra como copia (e guarda o "antes" para comparar).
OPL="$WORK/opl"; BEFORE="$WORK/antes"
mkdir -p "$OPL"/{ART,CFG,CHT,VMC,nhddl} "$BEFORE"/{ART,CFG,nhddl}
shopt -s nullglob
take() {    # take PASTA ARQUIVO: copia editavel
    [[ -f "$PS2/$1/$2" ]] || return 0
    cp "$PS2/$1/$2" "$OPL/$1/$2" && cp "$OPL/$1/$2" "$BEFORE/$1/$2" || die "Nao consegui ler $1/$2 do PS2."
}
while IFS='|' read -r _ id _ _ file _; do
    for art in "$PS2/ART/${id}_"*; do
        [[ "$art" == *_ICO.* ]] && take ART "${art##*/}" || ln -sf "$art" "$OPL/ART/"
    done
    [[ ! -s "$PS2/CHT/$id.cht" ]] || ln -sf "$PS2/CHT/$id.cht" "$OPL/CHT/"
    take CFG "$id.cfg"
    take nhddl "${file%.*}.yaml"
done < "$ALL_TITLES"
for card in "$PS2/VMC/"*.bin; do ln -sf "$card" "$OPL/VMC/"; done
shopt -u nullglob

declare -A UI_TEXT=()
SPLASH() { :; }
show_progress() { event progresso "$1" "$2"; }
error_msg() {
    [[ "$1" == Error ]] && die "Falha ao preparar os detalhes dos jogos. Veja $LOG_FILE"
    return 0
}
only_events() { grep --line-buffered -oE '@@ .*|\[ERRO\].*' || true; }
lang=$(awk -F' *= *' '$1=="LANG"{print $2}' "$PS2/version.txt" 2>/dev/null | tr -d '\r')
lang="${lang:-por}"
set +u    # as funcoes originais contam com variaveis que podem nao existir

event etapa "Baixando artes para o RiptOPL"
if opl_manager_id 2>> "$LOG_FILE"; then
    ART_TOTAL=$collection_count
    { i=0; opl_game_art "$EMBER_LIST"; opl_game_art "$PS2_LIST"; } 2>> "$LOG_FILE" | only_events
else
    printf '  [AVISO] %s\n' "O servidor de artes nao respondeu. Clique em Completar jogos mais tarde."
fi

if (( ps2_count > 0 )); then
    if [[ "${PSBBN_WIDESCREEN:-1}" == 1 ]]; then
        event etapa "Procurando widescreen"
        WIDESCREEN_CHEATS 2>> "$LOG_FILE" | only_events
    fi
    if [[ "${PSBBN_VMC:-0}" == 1 ]]; then
        event etapa "Criando memory cards virtuais"
        CREATE_PS2_VMC 2>> "$LOG_FILE" | only_events
        [[ "${PIPESTATUS[0]}" == 0 ]] || die "Falha ao criar os memory cards virtuais. Veja $LOG_FILE"
    fi
fi

event etapa "Criando as fichas dos jogos"
create_cfg 2>> "$LOG_FILE" | only_events

# Jogos compactados precisam do carregador do OPL (igual ao instalador original).
while IFS='|' read -r _ id _ _ file _; do
    [[ "${file,,}" == *.zso ]] || continue
    cfg="$OPL/CFG/$id.cfg"
    grep -q '^\$Compatibility=' "$cfg" 2>/dev/null || printf '$Compatibility=1\n' >> "$cfg"
    if ! tr -d '\r' < "$cfg" | grep -qx '\$CoreLoader=0'; then
        sed -i '/^\$CoreLoader/d' "$cfg"
        printf '$CoreLoader=0\n' >> "$cfg"
    fi
done < "$PS2_LIST"

# Separa so o que e novo ou mudou. Download quebrado (pagina de erro) nao vai.
event etapa "Separando o que falta no PS2"
mkdir -p "$READY/novo" "$READY/antes"
while IFS= read -r -d '' path; do
    name="${path#"$OPL"/}"
    [[ -s "$path" ]] || continue
    if [[ "$name" == ART/* ]] && ! identify "$path" >/dev/null 2>&1; then
        echo "Imagem invalida, ignorada: $name" >> "$LOG_FILE"
        continue
    fi
    if [[ -f "$BEFORE/$name" ]]; then
        cmp -s "$path" "$BEFORE/$name" && continue
        mkdir -p "$READY/antes/${name%/*}"; cp "$BEFORE/$name" "$READY/antes/$name"
    fi
    mkdir -p "$READY/novo/${name%/*}"
    cp "$path" "$READY/novo/$name" || die "Falta espaco no PC para preparar os arquivos."
done < <(find "$OPL" -type f -print0)

# Resumo por jogo, do que ele tem agora (o que ja havia mais o que chegou).
while IFS='|' read -r title id _ kind _; do
    has=(); lacks=()
    check() { if compgen -G "$2" >/dev/null; then has+=("$1"); else lacks+=("$1"); fi; }
    check capa "$OPL/ART/${id}_COV.*"
    check "fotos da tela" "$OPL/ART/${id}_SCR*"
    check fundo "$OPL/ART/${id}_BG.*"
    if grep -qsE '^(Description|Developer|Release)=' "$OPL/CFG/$id.cfg"; then has+=(ficha); else lacks+=(ficha); fi
    [[ "$kind" == EMBER ]] || check widescreen "$OPL/CHT/$id.cht"
    printf -v has_text '%s, ' "${has[@]}"; printf -v lacks_text '%s, ' "${lacks[@]}"
    echo "$title: tem ${has_text%, }. Falta ${lacks_text%, }." >> "$LOG_FILE"
    if (( $# > 0 )); then
        (( ${#has[@]} == 0 )) || ok "$title: ${has_text%, }"
        (( ${#lacks[@]} == 0 )) || info "$title: nao encontrei ${lacks_text%, }"
    fi
done < "$ALL_TITLES"
ok "$(find "$READY/novo" -type f | wc -l) arquivos novos para $collection_count jogos"
