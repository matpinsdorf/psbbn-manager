#!/usr/bin/env bash
#
# Cria na Colecao de Jogos do PSBBN os atalhos dos jogos que ainda nao tem um.
# Parte do PSBBN Gerenciador (GPL-3.0-or-later).
#
# Usa as proprias funcoes do Game-Installer.sh, mas so para os jogos que faltam:
# o instalador original apaga e recria todos os atalhos, o que e lento pela rede.
#
# Uso (chamado pelo ps2-nbd.sh, com o disco ja conectado):
#   ps2-colecao.sh DISPOSITIVO PASTA_OPL_MONTADA PASTA_DE_BACKUP [ARQUIVO_NO_PS2...]
#   DISPOSITIVO e o nome sem o numero da particao, como nos scripts originais.

set -u
export LC_ALL=C.UTF-8
DEVICE="$1"; OPL_MOUNT="$2"; BACKUP_DIR="$3"; shift 3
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

# Caminhos e funcoes do instalador original, sem executar o resto dele.
. <(sed -n '/^TOOLKIT_PATH=/,/^LINUX_PARTITIONS=/p' scripts/Game-Installer.sh)
for name in create_info_sys create_icon_sys create_game_assets create_launcher_partitions \
            HDL_TOC APA_SIZE_CHECK PFS_COMMANDS CHECK_PARTITIONS normalize_roman_numerals; do
    . <(awk -v n="$name()" 'index($0, n) == 1 {p = 1} p; p && /^}/ {exit}' "$TOOLKIT/scripts/Game-Installer.sh")
    declare -F "$name" >/dev/null || die "O instalador original mudou: falta a funcao $name."
done

# Tudo o que e temporario fica nesta pasta, inclusive o que as funcoes originais
# criariam dentro do projeto. Nada fora dela e apagado.
WORK="/tmp/psbbn-colecao/$$"
mkdir -p /tmp/psbbn-colecao && mkdir "$WORK" || die "Nao consegui criar $WORK."
trap 'rm -rf "/tmp/psbbn-colecao/$$"' EXIT
export TMPDIR="$WORK"

art_cache="$ARTWORK_DIR"; ico_cache="$ICONS_DIR/ico"
mkdir -p "$WORK/tmp" "$WORK/icons/art/tmp" "$WORK/icons/ico/tmp" "$LOGS_DIR"
cp -s "$art_cache"/*.png "$WORK/icons/art/"      # capas ja baixadas, so atalhos
cp -s "$ico_cache"/*.ico "$WORK/icons/ico/"
SCRIPTS_DIR="$WORK"; TOOLKIT_PATH="$WORK"; ICONS_DIR="$WORK/icons"; ARTWORK_DIR="$WORK/icons/art"
SELECTED_LIST="$WORK/tmp/selected.list"
OPL="$OPL_MOUNT"
LOG_FILE="$LOGS_DIR/rede-colecao.log"
MISSING_ART="$WORK/sem-capa"; MISSING_ICON="$WORK/sem-icone"
hdl_output=""
declare -A UI_TEXT=()
{ echo "########"; date; } >> "$LOG_FILE"
set +u    # as funcoes originais contam com variaveis que podem nao existir

# No lugar das telas do instalador original.
SPLASH() { :; }
show_progress() { event progresso "$1" "$2"; }
error_msg() {
    [[ "$1" == Error ]] && die "Falha ao criar o atalho. Detalhes em $LOG_FILE"
    info "Aviso: ${2:-}"
}
only_events() { grep --line-buffered -oE '@@ .*|\[ERRO\].*' || true; }

HDL_TOC
CHECK_PARTITIONS
APA_SIZE=$(awk -F' *= *' '$1=="APA_SIZE"{print $2}' "$OPL/version.txt" | tr -d '\r')
lang=$(awk -F' *= *' '$1=="LANG"{print $2}' "$OPL/version.txt" | tr -d '\r')
[[ "$APA_SIZE" =~ ^[0-9]+$ ]] || die "O disco nao informa o tamanho da area do PSBBN (APA_SIZE)."

# Le o cabecalho do atalho no disco e deixa os arquivos em $header.
header_ok() {
    header=$(mktemp -d)
    ( cd "$header" && "$HDL_DUMP" dump_header "$DEVICE" "$1" ) >> "$LOG_FILE" 2>&1
    grep -qs "titleid" "$header/system.cnf"
}
backup="$BACKUP_DIR/particoes-$(date +%Y%m%d-%H%M%S).gz"
save_table() {
    mkdir -p "$BACKUP_DIR"
    python3 -I "$HELPER" apa-salvar "$DEVICE" "$backup" || die "Sem backup da tabela de particoes, nao gravo nada."
}

# Atalho pela metade (queda de rede): existe, mas sem o cabecalho. Refaz.
pending="$LOGS_DIR/rede-atalho-em-andamento"
if [[ -s "$pending" ]]; then
    while read -r label; do
        if awk -v l="$label" '$NF == l {f = 1} END {exit !f}' "$hdl_output" && ! header_ok "$label"; then
            info "Refazendo um atalho que ficou pela metade: $label"
            save_table
            COMMANDS="device ${DEVICE}\nrmpart ${label}\nexit\n"
            PFS_COMMANDS
        fi
    done < "$pending"
    : > "$pending"
    HDL_TOC
fi

python3 -I "$HELPER" jogos "$OPL" "$hdl_output" "$TOOLKIT" "$SELECTED_LIST" "$@" || exit 1
if [[ ! -s "$SELECTED_LIST" ]]; then
    ok "A Colecao do PSBBN ja esta em dia."
    exit 0
fi
python3 "$HELPER_DIR/list-sorter.py" "$SELECTED_LIST" >> "$LOG_FILE" 2>&1
collection_count=$(grep -c . "$SELECTED_LIST")
APA_SIZE_CHECK
(( available >= collection_count * 8 )) \
    || die "Nao ha espaco para $collection_count atalhos (livre: $available MB, cada um usa 8 MB)."
(( $(grep -c ' PP\.' "$hdl_output") + collection_count <= 801 )) \
    || die "A Colecao do PSBBN esta cheia (limite de 801 itens)."

event etapa "Baixando capas e icones"
mapfile -t labels < <(awk -F'|' '{print $7}' "$SELECTED_LIST")
( create_game_assets ) 2>> "$LOG_FILE" | only_events
[[ "${PIPESTATUS[0]}" == 0 ]] || die "Falha ao preparar os atalhos. Nada foi gravado. Detalhes em $LOG_FILE"
# Guarda as capas novas para as proximas vezes.
find "$ARTWORK_DIR" -maxdepth 1 -type f -name '*.png' -exec cp -n {} "$art_cache/" \;
find "$ICONS_DIR/ico" -maxdepth 1 -type f -name '*.ico' -exec cp -n {} "$ico_cache/" \;

wanted=(system.cnf icon.sys list.ico)
[[ "$OS" != PSBBN ]] || wanted+=(info.sys jkt_001.png)
for label in "${labels[@]}"; do
    for file in "${wanted[@]}"; do
        [[ -s "$WORK/tmp/$label/$file" ]] || die "Faltou preparar $file de $label. Nada foi gravado."
    done
done

event etapa "Criando atalhos na Colecao"
save_table
ok "Tabela de particoes guardada: $backup"
printf '%s\n' "${labels[@]}" > "$pending"
( create_launcher_partitions ) 2>> "$LOG_FILE" | only_events
created=${PIPESTATUS[0]}
blockdev --flushbufs "$DEVICE" 2>> "$LOG_FILE"

# Confere no disco: a tabela inteira e cada atalho lido de volta.
verify() {
    local label file back
    [[ "$created" == 0 ]] || { echo "a criacao parou no meio"; return; }
    python3 -I "$HELPER" apa-conferir "$DEVICE" "$backup" "${labels[@]}" 2>&1 || return
    for label in "${labels[@]}"; do
        header_ok "$label" && cmp -s "$header/system.cnf" "$WORK/tmp/$label/system.cnf" \
            || { echo "$label ficou incompleto"; return; }
        [[ "$OS" == PSBBN ]] || continue
        back=$(mktemp -d)
        COMMANDS="device ${DEVICE}\nmount ${label}\ncd res\nlcd ${back}\nget info.sys\nget jkt_001.png\numount\nexit\n"
        PFS_COMMANDS
        for file in info.sys jkt_001.png; do
            cmp -s "$back/$file" "$WORK/tmp/$label/$file" || { echo "$label: $file voltou diferente"; return; }
        done
    done
}
event etapa "Conferindo os atalhos"
problem=$(verify)
[[ -z "$problem" ]] || die "Falha ao criar atalhos: $problem. Rode de novo; o backup da tabela esta em $backup"
: > "$pending"
while IFS='|' read -r title _; do ok "Na Colecao do PSBBN: $title"; done < "$SELECTED_LIST"
[[ ! -s "$MISSING_ART" ]] || info "Sem capa no banco do PSBBN (usei a padrao): $(paste -sd, "$MISSING_ART")"
