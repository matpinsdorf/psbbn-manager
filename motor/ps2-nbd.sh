#!/usr/bin/env bash
#
# Acessa o HD interno do PS2 pela rede, usando o servidor NBD do RiptOPL/OPL.
# Parte do PSBBN Gerenciador (GPL-3.0-or-later).
#
# Abre sempre em SOMENTE LEITURA, menos nos comandos testar-gravacao, adicionar
# e reparar, que so mexem na particao de jogos (OPL).
#
# O servidor do PS2 (lwNBD) apenas anuncia "somente leitura"; ele nao recusa
# gravacoes. Por isso a trava e feita e conferida aqui, no lado do PC.
#
# Uso:
#   ps2-nbd.sh testar IP                     confere o disco e mede a rede
#   ps2-nbd.sh testar-gravacao IP            grava, confere e apaga um arquivo de 1 MB
#   ps2-nbd.sh adicionar IP ARQUIVO [DVD|CD] copia um jogo (retoma se a rede cair)
#                                            .iso/.zso = PS2, .cue = PS1 (Ember)
#   ps2-nbd.sh fila IP LISTA                 copia varios jogos numa conexao so
#                                            LISTA: uma linha "DVD|/caminho/jogo.iso" por jogo
#   ps2-nbd.sh completar IP                  baixa artes, ficha e widescreen que faltam em todos
#                                            os jogos e os poe na Colecao do PSBBN
#   ps2-nbd.sh colecao IP                    so a parte da Colecao
#   ps2-nbd.sh listar IP                     mostra os jogos que estao no PS2
#   ps2-nbd.sh limpar IP                     apaga copias incompletas que ficaram no PS2
#   ps2-nbd.sh reparar IP                    corrige o disco depois de uma queda
#   ps2-nbd.sh conectar IP                   deixa conectado (somente leitura)
#   ps2-nbd.sh estado
#   ps2-nbd.sh desconectar
#
# Variaveis: PSBBN_COLECAO=0      nao mexe na Colecao do PSBBN
#            PSBBN_DETALHES=0     nao baixa artes, ficha nem widescreen ao adicionar
#            PSBBN_WIDESCREEN=0   sem os cheats de widescreen
#            PSBBN_VMC=1          cria memory cards virtuais para os jogos de PS2
#            PSBBN_PAUSA=ARQUIVO  pausa a copia (saida 75) quando o arquivo existir
#            PSBBN_NBD_BACKUP=PASTA  onde guardar as copias do indice do disco
#            PSBBN_EVENTOS=1      linhas "@@" com o progresso, para a interface grafica

set -u
export LC_ALL=C.UTF-8
export PATH="$PATH:/sbin:/usr/sbin"

DEV="${PSBBN_NBD_DEV:-/dev/nbd0}"   # alteravel apenas para os testes
# Os scripts do projeto tiram os digitos do fim de "/dev/nbd0p3" e obtem
# "/dev/nbd0p". Este atalho faz esse nome apontar para o disco inteiro.
ALIAS="${DEV}p"
MNT="/run/psbbn-rede-${DEV##*/}"
HELPER="$(dirname "$(readlink -f "$0")")/ps2_rede.py"
# Contem os nomes dos jogos da pessoa: nunca dentro do repositorio.
BACKUP_DIR="${PSBBN_NBD_BACKUP:-/var/lib/psbbn-gerenciador/backups}"

# Alteraveis apenas para os testes automaticos.
PORT="${PSBBN_NBD_PORT:-10809}"
EXPORT="${PSBBN_NBD_EXPORT:-hdd0}"
LABEL="${PSBBN_NBD_LABEL:-OPL}"

CONNECTED=0

ok()   { printf '  [ OK ] %s\n' "$*"; }
info() { printf '         %s\n' "$*"; }
die()  { printf '  [ERRO] %s\n' "$*" >&2; exit 1; }

event() { [[ -z "${PSBBN_EVENTOS:-}" ]] || printf '@@ %s\n' "$*"; }

in_use() { [[ -e "/sys/block/${DEV##*/}/pid" ]]; }

disconnect() {
    local i
    # Depois de uma interrupcao, a ultima gravacao pode levar uns segundos.
    for ((i = 0; i < 20; i++)); do
        mountpoint -q "$MNT" || break
        umount "$MNT" 2>/dev/null || sleep 0.5
    done
    ! mountpoint -q "$MNT" || return 1
    rmdir "$MNT" 2>/dev/null
    if [[ -L "$ALIAS" ]]; then
        rm -f "$ALIAS"
    fi
    if in_use; then
        nbd-client -d "$DEV" >/dev/null 2>&1 || return 1
        # O Linux solta o disco um instante depois.
        for ((i = 0; i < 40; i++)); do
            in_use || break
            sleep 0.25
        done
        ! in_use || return 1
    fi
    CONNECTED=0
}

cleanup() {
    if [[ "$CONNECTED" == 1 ]]; then
        disconnect || printf '  [ERRO] %s\n' "Nao consegui desconectar $DEV." >&2
    fi
    # No Linux o motor roda como root: devolve os backups a quem abriu o programa.
    local owner="${PKEXEC_UID:-${SUDO_UID:-}}"
    [[ -z "$owner" || ! -d "$BACKUP_DIR" ]] || chown -R "$owner" "$BACKUP_DIR"
}

check_ip() {
    local ip="$1" o octets
    [[ "$ip" =~ ^[0-9]{1,3}(\.[0-9]{1,3}){3}$ ]] || die "Endereco IP invalido: '$ip'"
    IFS=. read -ra octets <<< "$ip"
    for o in "${octets[@]}"; do
        (( 10#$o <= 255 )) || die "Endereco IP invalido: '$ip'"
    done
    case "$ip" in
        10.*|192.168.*|127.*) ;;
        172.*) (( 10#${octets[1]} >= 16 && 10#${octets[1]} <= 31 )) \
                   || die "$ip nao e um endereco de rede local." ;;
        *) die "$ip nao e um endereco de rede local." ;;
    esac
}

need_client() {
    command -v nbd-client >/dev/null \
        || die "Falta o nbd-client. Abra o PSBBN Gerenciador e clique em Preparar."
}

# O PS2 grava devagar. Com a fila normal do Linux (256 pedidos de 4 MB), o
# ultimo pedido esperaria minutos e a conexao cairia por tempo esgotado.
limit_queue() {
    local q="/sys/block/${DEV##*/}"
    echo none > "$q/queue/scheduler"
    echo 256 > "$q/queue/max_sectors_kb"
    echo 4 > "$q/queue/nr_requests"
    echo 1 > "$q/bdi/strict_limit"
    echo $((8 * 1048576)) > "$q/bdi/max_bytes"
    (( $(cat "$q/queue/max_sectors_kb") <= 256 && $(cat "$q/queue/nr_requests") <= 8 ))
}

# connect IP [rw]
connect() {
    local ip="$1" mode="${2:-ro}" out i other
    local -a opts=(-timeout 30 -readonly)
    [[ "$mode" == rw ]] && opts=(-timeout "${PSBBN_NBD_TIMEOUT:-90}")

    need_client
    modprobe nbd 2>/dev/null
    [[ -b "$DEV" ]] || die "O Linux nao tem suporte a NBD (modulo nbd)."
    in_use && die "$DEV ja esta em uso. Rode: $0 desconectar"

    # Dois discos com a mesma etiqueta confundiriam os instaladores.
    # So olha discos ligados ao PC: um nbd parado deixaria a busca presa.
    other=$(lsblk -lnpo NAME | grep -v '^/dev/nbd' | while read -r i; do
        [[ "$(blkid -s LABEL -o value "$i" 2>/dev/null)" == "$LABEL" ]] && echo "$i"
    done | head -n1)
    [[ -z "$other" ]] || die "Ja existe um disco $LABEL ligado ao PC ($other). Saia do launcher e remova-o antes."

    if [[ "$mode" == rw ]]; then
        info "Conectando em $ip:$PORT (com gravacao)..."
    else
        info "Conectando em $ip:$PORT (somente leitura)..."
    fi
    CONNECTED=1
    if ! out=$(timeout 25 nbd-client -name "$EXPORT" -block-size 512 "${opts[@]}" \
                   "$ip" "$PORT" "$DEV" 2>&1); then
        printf '%s\n' "$out" | sed 's/^/         /' >&2
        die "Sem conexao. No PS2, o RiptOPL precisa mostrar 'NBD Server running...'."
    fi

    if [[ "$mode" == rw ]]; then
        # Solta a trava que uma conexao anterior de leitura deixou no Linux. Se o
        # proprio PS2 anunciar "somente leitura", o disco continua bloqueado.
        blockdev --setrw "$DEV"
        [[ "$(blockdev --getro "$DEV")" == 0 ]] \
            || die "O PS2 esta recusando gravacao. No RiptOPL, ligue 'Opcoes de Escritas' e abra o servidor de novo."
        limit_queue 2>/dev/null || die "Nao consegui limitar a fila de gravacao. Conexao cancelada."
    else
        # Trava propria: se o disco nao estiver bloqueado para gravacao, desiste.
        blockdev --setro "$DEV"
        [[ "$(blockdev --getro "$DEV")" == 1 ]] || die "O disco nao ficou somente leitura. Conexao cancelada."
    fi

    for ((i = 0; i < 20; i++)); do
        [[ -b "${DEV}p3" ]] && break
        blockdev --rereadpt "$DEV" 2>/dev/null
        sleep 0.5
    done
    [[ -b "${DEV}p3" ]] || die "Conectou, mas a particao de jogos (3) nao apareceu."
    [[ "$(blkid -s LABEL -o value "${DEV}p3")" == "$LABEL" ]] \
        || die "A particao 3 nao se chama $LABEL. Este disco nao parece ser do PSBBN."

    ln -sfn "$DEV" "$ALIAS"
    if [[ "$mode" == rw ]]; then
        ok "Conectado: $(( $(blockdev --getsize64 "$DEV") / 1000000000 )) GB, gravacao liberada"
    else
        ok "Conectado: $(( $(blockdev --getsize64 "$DEV") / 1000000000 )) GB, bloqueado para gravacao"
    fi
}

mount_ro() {
    mkdir -p "$MNT"
    mount -t exfat -o ro "${DEV}p3" "$MNT" 2>/dev/null \
        || mount.exfat-fuse -o ro "${DEV}p3" "$MNT" >/dev/null 2>&1 \
        || die "Nao consegui abrir a particao de jogos."
}

mount_rw() {
    mkdir -p "$MNT"
    mount -t exfat -o rw,noatime "${DEV}p3" "$MNT" 2>/dev/null \
        || die "Nao consegui abrir a particao de jogos para gravacao."
}

# Fecha e confirma que tudo chegou ao PS2.
close_disk() {
    sync -f "$MNT" && umount "$MNT" && blockdev --flushbufs "${DEV}p3" \
        || die "Os ultimos dados nao chegaram ao PS2. Rode: $0 reparar IP"
}

# O Linux recria as particoes por um instante depois de cada abertura do disco.
wait_partition() {
    local i
    for ((i = 0; i < 20; i++)); do
        [[ -b "${DEV}p3" ]] && return
        sleep 0.25
    done
    die "A particao de jogos sumiu. A conexao caiu?"
}

healthy() {
    wait_partition
    fsck.exfat -n "${DEV}p3" >/dev/null 2>&1
}

save_index() {
    local file
    mkdir -p "$BACKUP_DIR" || die "Nao consegui criar $BACKUP_DIR."
    file="$BACKUP_DIR/indice-$(date +%Y%m%d-%H%M%S).gz"
    event etapa "Guardando o indice do disco (cerca de 1 min)"
    info "Guardando uma copia do indice do disco no PC (cerca de 1 min)..."
    wait_partition
    python3 -I "$HELPER" indice-salvar "${DEV}p3" "$file" || die "Sem backup do indice, nao gravo nada."
    ok "Indice guardado: $file"
}

test_write() {
    local before after sum name=".psbbn-teste-gravacao" file
    healthy || die "O disco tem erros. Nada foi gravado. Rode: $0 reparar IP"
    ok "Disco sem erros"
    save_index
    file=$(mktemp) || die "Sem espaco temporario no PC."
    head -c 1048576 /dev/urandom > "$file"
    sum=$(sha256sum < "$file")

    mount_rw
    [[ ! -e "$MNT/$name" ]] || rm -f "$MNT/$name"
    before=$(python3 -I "$HELPER" amostra "$MNT/DVD") || die "Nao consegui ler os jogos."
    cp "$file" "$MNT/$name" || { rm -f "$file"; die "O PS2 nao aceitou o arquivo de teste."; }
    rm -f "$file"
    close_disk

    wait_partition
    mount_ro
    [[ "$(sha256sum < "$MNT/$name")" == "$sum" ]] || die "O arquivo de teste voltou diferente. Nao use a rede para gravar."
    ok "Arquivo de teste de 1 MB gravado e lido de volta, identico"
    umount "$MNT"

    wait_partition
    mount_rw
    rm -f "$MNT/$name"
    after=$(python3 -I "$HELPER" amostra "$MNT/DVD") || die "Nao consegui reler os jogos."
    close_disk
    [[ "$before" == "$after" ]] || die "A lista de jogos mudou durante o teste. Pare e nao grave mais nada."
    ok "Arquivo de teste apagado. Jogos iguais a antes"
    healthy || die "O disco ficou com erros depois do teste. Rode: $0 reparar IP"
    ok "Disco continua sem erros"
}

# Ao retomar uma copia pausada, o indice guardado antes dela ainda serve.
PAUSED="$BACKUP_DIR/pausado"
# Jogos ja copiados que ainda nao receberam artes e ficha (sobrevive a pausas e quedas).
TO_COMPLETE="$BACKUP_DIR/completar"
index_for_queue() {
    local file game
    if { read -r file && read -r game; } 2>/dev/null < "$PAUSED" \
            && [[ "$game" == "${QUEUE[0]#*|}" && -s "$file" && -z "$(find "$file" -mtime +0)" ]]; then
        ok "Continuando uma copia pausada (indice ja guardado)"
        INDEX="$file"
        return
    fi
    save_index
    INDEX=$(ls -1 "$BACKUP_DIR"/indice-*.gz | tail -n1)
}

# Copia os jogos de QUEUE ("DVD|/caminho/jogo.iso") numa conexao so.
run_queue() {
    local n item source folder code failed=0 copied=0
    event etapa "Conferindo o disco"
    healthy || die "O disco tem erros, talvez por uma queda anterior. Rode antes: $0 reparar IP"
    index_for_queue
    mount_rw
    for n in "${!QUEUE[@]}"; do
        folder="${QUEUE[n]%%|*}"; source="${QUEUE[n]#*|}"
        event jogo "$n" copiando
        event etapa "Copiando $(basename "$source")"
        if [[ ! -f "$source" ]]; then
            printf '  [ERRO] %s\n' "Jogo nao encontrado no PC: $source" >&2
            code=1
        elif [[ "${source,,}" == *.cue ]]; then
            mkdir -p "$MNT/Ember/games"
            python3 -I "$HELPER" copiar-ps1 "$source" "$MNT/Ember/games"; code=$?
        elif [[ ! "$folder" =~ ^(DVD|CD)$ ]]; then
            printf '  [ERRO] %s\n' "Pasta desconhecida para $source: $folder" >&2
            code=1
        else
            python3 -I "$HELPER" copiar "$source" "$MNT/$folder"; code=$?
        fi
        case "$code" in
            0)  event jogo "$n" pronto; copied=1; rm -f "$PAUSED"
                if [[ "${source,,}" == *.cue ]]; then folder="Ember/games"; source="${source%.*}"; fi
                printf '%s\n' "$folder/$(basename "$source")" >> "$TO_COMPLETE" ;;
            4)  event jogo "$n" repetido; failed=1 ;;
            75) event jogo "$n" pausado
                printf '%s\n%s\n' "$INDEX" "$source" > "$PAUSED"
                rm -f "$MNT/DVD/games.bin" "$MNT/CD/games.bin"
                close_disk
                return 75 ;;
            1)  event jogo "$n" erro; failed=1 ;;
            *)  event jogo "$n" interrompido; exit "$code" ;;
        esac
    done
    # Lista guardada pelo OPL; sem ela, o OPL procura os jogos de novo.
    rm -f "$MNT/DVD/games.bin" "$MNT/CD/games.bin"
    event etapa "Fechando o disco"
    close_disk
    healthy || die "Os jogos foram copiados, mas o disco ficou com erros. Rode: $0 reparar IP"
    [[ "$copied" == 0 ]] || ok "Disco sem erros. Os jogos ja aparecem no RiptOPL."
    if [[ -s "$TO_COMPLETE" ]]; then
        local -a paths
        mapfile -t paths < "$TO_COMPLETE"
        complete_games "${paths[@]}" || return 1
    fi
    return "$failed"
}

# Artes, ficha e widescreen, e depois a Colecao, que aproveita essas artes.
complete_games() {
    event completando 1
    [[ "${PSBBN_DETALHES:-1}" == 0 ]] || details "$@" || return 1
    [[ "${PSBBN_COLECAO:-1}" == 0 ]] || collection || return 1
    rm -f "$TO_COMPLETE"
    event completando 0
}

details() {
    local ready="/tmp/psbbn-detalhes-${DEV##*/}" code
    rm -rf "/tmp/psbbn-detalhes-${DEV##*/}"
    wait_partition
    echo 16 > "/sys/block/${DEV##*/}/queue/read_ahead_kb"
    mount_ro
    bash "${HELPER%/*}/ps2-detalhes.sh" "$MNT" "$ready" "$@"; code=$?
    umount "$MNT"
    if [[ "$code" == 0 && -n "$(find "$ready/novo" -type f -print -quit 2>/dev/null)" ]]; then
        if [[ -n "$(find "$ready/antes" -type f -print -quit)" ]]; then
            tar -C "$ready/antes" -czf "$BACKUP_DIR/fichas-$(date +%Y%m%d-%H%M%S).tar.gz" . \
                || die "Sem copia das fichas atuais no PC, nao altero nada."
        fi
        event etapa "Enviando artes e fichas para o PS2"
        mount_rw
        python3 -I "$HELPER" juntar "$ready" "$MNT" || exit $?
        close_disk
        healthy || die "O disco ficou com erros. Rode: $0 reparar IP"
        event etapa "Conferindo artes e fichas"
        mount_ro
        python3 -I "$HELPER" conferir "$ready" "$MNT"; code=$?
        umount "$MNT"
    fi
    rm -rf "/tmp/psbbn-detalhes-${DEV##*/}"
    return "$code"
}

collection() {
    wait_partition
    # Aqui se le um pedacinho de cada jogo: ler adiante so gastaria rede.
    echo 16 > "/sys/block/${DEV##*/}/queue/read_ahead_kb"
    mount_ro
    bash "${HELPER%/*}/ps2-colecao.sh" "$ALIAS" "$MNT" "$BACKUP_DIR"
    local code=$?
    umount "$MNT"
    return "$code"
}

repair() {
    local table
    if ! python3 -I "$HELPER" apa-conferir "$DEV"; then
        # So desfaz sozinho o que este programa deixou pela metade.
        table=$(ls -1 "$BACKUP_DIR"/particoes-*.gz 2>/dev/null | tail -n1)
        [[ -s "${PSBBN_TOOLKIT:-/root/PSBBN-Definitive-Project}/logs/rede-atalho-em-andamento" && -n "$table" ]] \
            || die "A tabela de particoes do PS2 tem erros. Nao grave nada; os backups estao em $BACKUP_DIR."
        python3 -I "$HELPER" apa-restaurar "$table" "$DEV" || die "Nao consegui restaurar a tabela de particoes."
        blockdev --flushbufs "$DEV"
        ok "Tabela de particoes restaurada: $table"
    fi
    if healthy; then
        ok "O disco esta sem erros. Nada a corrigir."
        return
    fi
    save_index
    event etapa "Corrigindo o disco"
    wait_partition
    fsck.exfat -p "${DEV}p3" 2>&1 | sed 's/^/         /'
    blockdev --flushbufs "${DEV}p3"
    healthy || die "Ainda ha erros. Nao grave mais nada; o backup do indice esta em $BACKUP_DIR."
    ok "Disco corrigido."
}

count_games() {
    find "$MNT/$1" -maxdepth 1 -type f \( -iname '*.iso' -o -iname '*.zso' \) 2>/dev/null | wc -l
}

inspect() {
    local version mib=16 ms file

    event etapa "Procurando os jogos"
    mount_ro
    version=$(head -n1 "$MNT/version.txt" 2>/dev/null | tr -d '\r')
    ok "Particao de jogos aberta. PSBBN ${version:-sem version.txt}"
    ok "Jogos encontrados: $(count_games DVD) em DVD, $(count_games CD) em CD"
    [[ -z "${PSBBN_EVENTOS:-}" ]] || python3 -I "$HELPER" listar "$MNT" || exit 1

    event etapa "Conferindo se a rede e confiavel"
    file=$(mktemp) || die "Sem espaco temporario no PC."
    # O tempo sai pelo canal de erros; as linhas de progresso, pelo normal.
    if ! python3 -I "$HELPER" medir "${DEV}p3" "$mib" 2> "$file"; then
        cat "$file" >&2
        rm -f "$file"
        exit 1
    fi
    ms=$(cat "$file")
    rm -f "$file"
    ok "Leitura confiavel: $mib MB lidos duas vezes, resultado identico"
    ok "Velocidade: $(( mib * 10000 / ms / 10 )).$(( mib * 10000 / ms % 10 )) MB/s"
    info "Nesse ritmo, um jogo de 4 GB leva cerca de $(( 4096 * ms / mib / 60000 + 1 )) min."
    umount "$MNT"
}

[[ $EUID -eq 0 ]] || exec sudo -- "$0" "$@"
trap cleanup EXIT
trap 'exit 130' INT TERM

case "${1:-}" in
    testar)
        check_ip "${2:-}"
        event etapa "Conectando ao PS2"
        connect "$2"
        inspect
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado. Nada foi gravado no PS2."
        ;;
    testar-gravacao)
        check_ip "${2:-}"
        connect "$2" rw
        test_write
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado."
        ;;
    adicionar|fila)
        check_ip "${2:-}"
        if [[ "$1" == fila ]]; then
            [[ -f "${3:-}" ]] || die "Lista de jogos nao encontrada: '${3:-}'"
            mapfile -t QUEUE < <(tr -d '\r' < "$3" | grep .)
        else
            [[ -f "${3:-}" ]] || die "Jogo nao encontrado no PC: '${3:-}'"
            [[ "${4:-DVD}" =~ ^(DVD|CD)$ ]] || die "A pasta precisa ser DVD ou CD."
            QUEUE=("${4:-DVD}|$(readlink -f "$3")")
        fi
        (( ${#QUEUE[@]} )) || die "A lista de jogos esta vazia."
        event etapa "Conectando ao PS2"
        connect "$2" rw
        run_queue; code=$?
        disconnect || die "Nao consegui desconectar $DEV."
        if [[ "$code" == 75 ]]; then
            ok "Pausado e desconectado. Pode ate desligar o PS2."
        else
            ok "Desconectado."
        fi
        exit "$code"
        ;;
    limpar)
        check_ip "${2:-}"
        event etapa "Procurando copias incompletas"
        connect "$2" rw
        healthy || die "O disco tem erros. Rode antes: $0 reparar IP"
        mount_rw
        python3 -I "$HELPER" limpar "$MNT" || exit 1
        rm -f "$PAUSED"
        close_disk
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado."
        ;;
    colecao|completar)
        check_ip "${2:-}"
        event etapa "Conectando ao PS2"
        connect "$2" rw
        event etapa "Conferindo o disco"
        healthy || die "O disco tem erros. Rode antes: $0 reparar IP"
        mkdir -p "$BACKUP_DIR"
        if [[ "$1" == completar ]]; then complete_games; else collection; fi; code=$?
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado."
        exit "$code"
        ;;
    listar)
        check_ip "${2:-}"
        event etapa "Lendo a lista de jogos"
        connect "$2"
        mount_ro
        python3 -I "$HELPER" listar "$MNT" || exit 1
        umount "$MNT"
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado."
        ;;
    reparar)
        check_ip "${2:-}"
        event etapa "Conectando ao PS2"
        connect "$2" rw
        event etapa "Conferindo o disco"
        repair
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado."
        ;;
    conectar)
        check_ip "${2:-}"
        connect "$2"
        CONNECTED=0   # sucesso: continua conectado depois de sair
        ;;
    desconectar)
        disconnect || die "Nao consegui desconectar $DEV."
        ok "Desconectado."
        ;;
    estado)
        if in_use; then
            ok "Conectado em $DEV (somente leitura: $(blockdev --getro "$DEV"))"
        else
            info "Desconectado."
        fi
        ;;
    *)
        sed -n '/^# Uso:/,/^$/s/^# \{0,1\}//p' "$0"
        exit 2
        ;;
esac
