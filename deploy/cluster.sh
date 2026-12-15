#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════════════════════════
# VYRON v6.4 — 3 VPS com segurança: SERVIDOR (app + e-mail) • BANCO (PostgreSQL) • MÍDIA (voz/vídeo)
#
#   1) Na VPS do SERVIDOR (a atual):  sudo bash cluster.sh init --domain vyronbr.com.br \
#          --app-ip IP_SERVIDOR --db-ip IP_BANCO --media-ip IP_MIDIA [--admin-ip SEU_IP] [--admin-email voce@x.com] \
#          [--tunnel-token TOKEN_DO_CLOUDFLARE] [--mail-relay smtp-relay.brevo.com:587 --mail-relay-user U --mail-relay-pass P]
#      → cria /root/vyron-cluster.env (segredos e chaves das 3 VPS). Copie para as outras duas junto com este script:
#          scp /root/vyron-cluster.env cluster.sh usage-agent.sh root@IP_BANCO:/root/
#          scp /root/vyron-cluster.env cluster.sh usage-agent.sh root@IP_MIDIA:/root/
#   2) Na VPS do BANCO:   sudo bash /root/cluster.sh db
#   3) Na VPS de MÍDIA:   sudo bash /root/cluster.sh media      (antes: DNS media.SEU-DOMINIO → IP da mídia, nuvem CINZA)
#   4) Na VPS do SERVIDOR: sudo bash cluster.sh app            (para o VYRON e troca a configuração)
#                          sudo bash cluster.sh app-migrate    (copia os dados do SQLite para o PostgreSQL e liga de novo)
#   Depois: sudo bash cluster.sh status   •   sudo bash cluster.sh mail-test voce@x.com   •   sudo bash cluster.sh mail-fix (refaz o envio)
#   Quando todos estiverem no app novo: sudo bash cluster.sh close-web  (fecha 80/443 da VPS do servidor)
#
# v6.5 — MAIS VPS DE VOZ (prioridade Premium: veja INFRA-3VPS.md):
#   Na VPS do SERVIDOR:  sudo bash cluster.sh media-add --ip IP_NOVA [--name midia2] [--domain media2.SEU-DOMINIO] [--max 300] [--premium]
#                        → copie o arquivo para a VPS nova e rode lá:  sudo bash /root/cluster.sh media 4   (o número que o media-add mostrar)
#                        → depois, de novo na do SERVIDOR:            sudo bash cluster.sh app
#   Tirar uma:           (painel › Uso das VPS › "Não receber salas novas", espere esvaziar)  sudo bash cluster.sh media-remove midia2  e  cluster.sh app
#   Lista:               sudo bash cluster.sh media-list
#
# v6.11 — CÓPIA FORA DAS VPS (Cloudflare R2, criptografada) E TESTE DE RESTAURAÇÃO:
#   Nas VPS do BANCO e do SERVIDOR: sudo bash cluster.sh backup-r2   (pede Account ID, chave e bucket do R2; a senha da
#                                   criptografia é criada na primeira e você digita a MESMA na outra — guarde-a fora das VPS)
#   Testar:                         sudo bash cluster.sh backup-test [--remote]   (banco: restaura num banco de teste e conta
#                                   as linhas; com --remote baixa a última cópia do R2 e restaura essa; servidor: confere o .tgz)
#   O banco testa sozinho uma vez por mês (vyron-restore-test.timer) e o painel /admin avisa se a cópia atrasar ou falhar.
#   v7.41 — banco na SUPABASE (na VPS do SERVIDOR):
#     sudo bash cluster.sh supabase-backup   (cópia diária + teste MENSAL de restauração num PostgreSQL de teste desta VPS)
#     sudo bash cluster.sh db-role           (o VYRON passa a entrar com o usuário vyron_app, só dele, com 15 s por consulta)
#     sudo bash cluster.sh supabase-admin 'postgresql://postgres.REF:SENHA@HOST:5432/postgres'   (depois de trocar a senha do postgres)
#
# v6.18 — DESEMPENHO:
#   Na VPS do SERVIDOR: sudo bash cluster.sh tunnel http2   (túnel da Cloudflare por TCP — mais estável quando a rede perde
#                       pacotes; "tunnel quic" ou "tunnel auto" voltam ao padrão. Reinicia só o túnel: ~2 s)
#   Na VPS do BANCO:    sudo bash cluster.sh slow-queries [--reset]   (as consultas que mais gastam tempo do banco;
#                       ligado pelo "cluster.sh db" desta versão — o banco reinicia em ~2 s uma vez)
#
# v6.99 — BANCO NA SUPABASE (banco gerenciado; dá para voltar ao banco próprio depois). Na VPS do SERVIDOR, com o
#   cluster.sh e o db-move.sh na mesma pasta:
#   sudo bash cluster.sh supabase 'postgresql://postgres.REF:SENHA@aws-0-sa-east-1.pooler.supabase.com:5432/postgres'
#        (o endereço do "Session pooler" em Connect › Session pooler; projeto NOVO e vazio. Para o VYRON ~1–3 min,
#         copia tudo, confere tabela por tabela e só então troca. O banco antigo não é tocado.)
#   sudo bash cluster.sh db-status          (onde está o banco agora e a última cópia)
#   sudo bash cluster.sh supabase-off       (volta a usar o banco próprio como estava — o que mudou na Supabase NÃO volta)
#   sudo bash cluster.sh db-back            (volta COM os dados de agora: copia da Supabase para o banco próprio e troca)
#   A cópia de segurança do banco passa a ser feita na VPS do servidor (todo dia às 03:30, R2 se configurado).
#
# v7.14 — A VPS DO BANCO ANTIGO VIRA VOZ (depois da Supabase):
#   Na VPS do SERVIDOR: sudo bash cluster.sh db-check        (prova que nada usa mais o banco antigo)
#   Na VPS do BANCO:    sudo bash /root/cluster.sh db-retire (cópia final em /root e desliga o PostgreSQL; não apaga)
#   Na VPS do SERVIDOR: sudo bash cluster.sh media-add --reuse-db --name midia-banco --domain media-banco.SEU-DOMINIO
#                       e siga os passos que ele mostrar (copiar o arquivo, 'cluster.sh media N' nela e 'cluster.sh app')
#
# Em TODAS: firewall (ufw) só com o necessário, rede privada WireGuard entre as 3 (banco e API da mídia só por ela),
# SSH endurecido (só chave quando houver chave instalada; nunca te tranca para fora), fail2ban, atualizações de segurança
# automáticas, ajustes do kernel contra inundação (SYN cookies, anti-spoofing), agente de uso para o painel e backups.
# Pode rodar de novo quantas vezes quiser (não apaga dados).
# ═══════════════════════════════════════════════════════════════════════════════════════════
set -euo pipefail

CONF_SRC=/root/vyron-cluster.env
CONF=/etc/vyron-cluster.env
WG=10.66.0          # rede privada: .1 servidor, .2 banco, .3 mídia, .4 em diante: VPS de voz extras (v6.5)
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

say()  { echo -e "\n==> $*"; }
warn() { echo -e "\n!!! ATENÇÃO: $*" >&2; }
die()  { echo -e "\nERRO: $*" >&2; exit 1; }
[ "$(id -u)" -eq 0 ] || die "rode com sudo."
CMD="${1:-}"; shift || true
[ -n "$CMD" ] && echo "(cluster.sh 7.41.0)"   # versão do script — se não aparecer, a VPS está com o arquivo antigo

load() {
  # o arquivo recém-copiado (/root) sempre vale mais que o já instalado (/etc)
  if [ -f "$CONF_SRC" ]; then install -m 600 "$CONF_SRC" "$CONF"; fi
  [ -f "$CONF" ] || die "não achei $CONF_SRC — rode primeiro 'cluster.sh init' na VPS do servidor e copie o arquivo para cá."
  # shellcheck disable=SC1090
  set -a; . "$CONF"; set +a
}

set_env() {   # set_env ARQUIVO CHAVE VALOR  (troca ou acrescenta, sem duplicar)
  local f="$1" k="$2" v="$3"
  touch "$f"; chmod 600 "$f"
  [ -n "$(tail -c1 "$f" 2>/dev/null)" ] && echo >> "$f"
  sed -i "/^${k}=/d" "$f"
  printf '%s=%s\n' "$k" "$v" >> "$f"
}

# v6.5: valor de uma variável pelo nome (MEDIA4_IP...)
val() { local n="$1"; echo "${!n:-}"; }

# v6.5: todas as VPS na rede privada: 1 servidor, 2 banco, 3 mídia + extras (4, 5...)
# v7.14: VPS do banco aposentada (o banco foi para a Supabase e a VPS virou de voz) sai da rede privada como "2"
wg_ids() { echo "1 $([ "${DB_RETIRED:-0}" = 1 ] || echo 2) 3 ${MEDIA_EXTRA:-}"; }
wg_ip()  { case "$1" in 1) echo "$APP_IP";; 2) echo "$DB_IP";; 3) echo "$MEDIA_IP";; *) val "MEDIA$1_IP";; esac; }
wg_pub() { case "$1" in 1) echo "$WG_APP_PUB";; 2) echo "$WG_DB_PUB";; 3) echo "$WG_MEDIA_PUB";; *) val "WG_MEDIA$1_PUB";; esac; }
wg_privvar() { case "$1" in 1) echo WG_APP_PRIV;; 2) echo WG_DB_PRIV;; 3) echo WG_MEDIA_PRIV;; *) echo "WG_MEDIA$1_PRIV";; esac; }

# cada VPS guarda só os segredos que usa (banco e mídia não ficam com as chaves das outras)
trim_conf() {   # trim_conf banco|midia NUMERO_WG
  local keep_priv; keep_priv=$(wg_privvar "$2")
  sed -i -E "/^WG_[A-Z0-9]+_PRIV=/{/^${keep_priv}=/!d}; /^(CF_TUNNEL_TOKEN|MAIL_RELAY_USER|MAIL_RELAY_PASS)=/d" "$CONF"
  [ "$1" = "banco" ] && sed -i -E '/^(LK_KEY|LK_SECRET|TURN_SECRET)=/d' "$CONF"
  [ "$1" = "midia" ] && sed -i -E '/^DB_PASS=/d' "$CONF"
  chmod 600 "$CONF"
}

# v6.5: grava a configuração das VPS (as 3 + as VPS de voz extras)
write_conf() {
  local keys="DOMAIN MEDIA_DOMAIN APP_IP DB_IP MEDIA_IP ADMIN_IP ADMIN_EMAIL WG_APP_PRIV WG_APP_PUB WG_DB_PRIV WG_DB_PUB WG_MEDIA_PRIV WG_MEDIA_PUB \
DB_PASS LK_KEY LK_SECRET TURN_SECRET USAGE_TOKEN CF_TUNNEL_TOKEN MAIL_RELAY MAIL_RELAY_USER MAIL_RELAY_PASS MEDIA_MAX MEDIA_PREMIUM MEDIA_EXTRA SSH_KEY_ONLY DB_RETIRED"
  local n
  for n in ${MEDIA_EXTRA:-}; do keys="$keys MEDIA${n}_IP MEDIA${n}_DOMAIN MEDIA${n}_NAME MEDIA${n}_MAX MEDIA${n}_PREMIUM WG_MEDIA${n}_PRIV WG_MEDIA${n}_PUB"; done
  umask 077
  {
    echo "# VYRON — configuração das VPS (gerada pelo cluster.sh em $(date '+%d/%m/%Y %H:%M'))."
    echo "# SEGREDO: tem as chaves da rede privada e as senhas. Não mande por chat/e-mail; copie só com scp para as outras VPS."
    for k in $keys; do printf '%s=%q\n' "$k" "${!k:-}"; done
  } > "$CONF_SRC"
  umask 022
  install -m 600 "$CONF_SRC" "$CONF"
}

# v6.6: confere se o comando está rodando na VPS certa (evita instalar o banco na VPS de mídia, por exemplo)
check_ip() {   # check_ip IP_ESPERADO NOME_DA_VPS
  [ "${VYRON_FORCE:-0}" = 1 ] && return 0
  case " $(hostname -I 2>/dev/null) " in *" $1 "*) return 0;; esac
  local pub; pub=$(curl -s4 --max-time 5 https://api.ipify.org 2>/dev/null || true)
  [ "$pub" = "$1" ] && return 0
  if [ -z "$pub" ]; then warn "não consegui conferir o IP desta VPS — confira se esta é mesmo a VPS do $2 ($1)."; return 0; fi
  die "esta VPS é a $pub, mas a VPS do $2 é a $1. Rode o comando na VPS certa.
    (Se tiver certeza absoluta de que é esta: VYRON_FORCE=1 bash $0 ...)"
}

has_ssh_keys() {
  [ -s /root/.ssh/authorized_keys ] && grep -q "ssh-" /root/.ssh/authorized_keys && return 0
  for f in /home/*/.ssh/authorized_keys; do [ -s "$f" ] && grep -q "ssh-" "$f" && return 0; done
  return 1
}

# ── segurança comum às 3 VPS ─────────────────────────────────────────────────────────────
harden() {   # harden NUMERO_WG PAPEL
  local me="$1" role="$2"
  say "[$role] Pacotes de segurança e atualizações automáticas"
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -qq
  apt-get install -y -qq ufw fail2ban unattended-upgrades wireguard curl ca-certificates openssl >/dev/null
  cat > /etc/apt/apt.conf.d/20auto-upgrades <<'APT'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
APT::Periodic::AutocleanInterval "7";
APT
  hostnamectl set-hostname "vyron-$role" 2>/dev/null || true

  say "[$role] Kernel: proteção contra inundação e endereços falsos"
  cat > /etc/sysctl.d/90-vyron.conf <<'SYS'
# VYRON — gerado pelo cluster.sh
net.ipv4.tcp_syncookies = 1
net.ipv4.tcp_max_syn_backlog = 8192
net.ipv4.tcp_synack_retries = 3
net.core.somaxconn = 4096
net.core.netdev_max_backlog = 16384
net.ipv4.conf.all.rp_filter = 2
net.ipv4.conf.default.rp_filter = 2
net.ipv4.conf.all.accept_redirects = 0
net.ipv4.conf.default.accept_redirects = 0
net.ipv4.conf.all.send_redirects = 0
net.ipv4.conf.all.accept_source_route = 0
net.ipv6.conf.all.accept_redirects = 0
net.ipv6.conf.all.accept_source_route = 0
net.ipv4.icmp_echo_ignore_broadcasts = 1
net.ipv4.icmp_ignore_bogus_error_responses = 1
net.ipv4.conf.all.log_martians = 1
kernel.kptr_restrict = 2
kernel.dmesg_restrict = 1
fs.protected_hardlinks = 1
fs.protected_symlinks = 1
# voz e vídeo (UDP): buffers maiores
net.core.rmem_max = 16777216
net.core.wmem_max = 16777216
SYS
  sysctl --system >/dev/null 2>&1 || true

  say "[$role] SSH (proteção leve)"
  # v6.6.5: por padrão a SENHA CONTINUA valendo (root com senha também) — nada de te trancar fora.
  # Só desliga a senha se você pedir no init (--ssh-key-only) E houver chave instalada.
  local dropin=/etc/ssh/sshd_config.d/10-vyron.conf
  {
    echo "# VYRON — gerado pelo cluster.sh"
    echo "MaxAuthTries 6"
    echo "LoginGraceTime 60"
    echo "X11Forwarding no"
    echo "PermitEmptyPasswords no"
    echo "ClientAliveInterval 300"
    echo "ClientAliveCountMax 3"
    if [ "${SSH_KEY_ONLY:-0}" = 1 ] && has_ssh_keys; then
      echo "PermitRootLogin prohibit-password"
      echo "PasswordAuthentication no"
      echo "KbdInteractiveAuthentication no"
    else
      echo "PermitRootLogin yes"
      echo "PasswordAuthentication yes"
    fi
  } > "$dropin"
  if [ "${SSH_KEY_ONLY:-0}" = 1 ] && has_ssh_keys; then echo "    login só com chave (--ssh-key-only)"
  else echo "    login com senha ou chave (para só chave: init --ssh-key-only)"; fi
  if sshd -t 2>/dev/null; then systemctl reload ssh 2>/dev/null || systemctl reload sshd 2>/dev/null || true
  else rm -f "$dropin"; warn "configuração do SSH recusada pelo sshd -t — mantive a original."; fi

  say "[$role] fail2ban (bloqueia quem erra a senha várias vezes)"
  # v6.6.4: mais tolerante — só bloqueia a porta do SSH (nunca o site/voz), sem o "reincidente" de 1 semana,
  # e nunca bloqueia a rede privada nem o seu IP (--admin-ip)
  cat > /etc/fail2ban/jail.d/vyron.local <<F2B
[DEFAULT]
bantime = 15m
findtime = 10m
maxretry = 10
backend = systemd
ignoreip = 127.0.0.1/8 ::1 $WG.0/24 ${ADMIN_IP:-}

[sshd]
enabled = true
port = ssh

[recidive]
enabled = false
F2B
  systemctl enable --now fail2ban >/dev/null 2>&1 || true
  systemctl restart fail2ban || true

  say "[$role] Rede privada WireGuard entre as VPS ($WG.0/24)"
  local priv pub ip n
  priv=$(val "$(wg_privvar "$me")")
  [ -n "$priv" ] || die "não achei a chave da rede privada desta VPS ($(wg_privvar "$me")).
    Isso acontece quando outro comando (db/media) já rodou nesta VPS e guardou só as chaves dele.
    Copie de novo o arquivo completo da VPS do SERVIDOR:  scp /root/vyron-cluster.env root@ESTA_VPS:/root/   e rode de novo."
  umask 077
  {
    echo "# VYRON — gerado pelo cluster.sh"
    echo "[Interface]"
    echo "Address = $WG.$me/24"
    echo "ListenPort = 51820"
    echo "PrivateKey = $priv"
    for n in $(wg_ids); do
      [ "$n" = "$me" ] && continue
      pub=$(wg_pub "$n"); ip=$(wg_ip "$n")
      [ -n "$pub" ] && [ -n "$ip" ] || continue
      echo ""
      echo "[Peer]"
      echo "PublicKey = $pub"
      echo "AllowedIPs = $WG.$n/32"
      echo "Endpoint = $ip:51820"
      echo "PersistentKeepalive = 25"
    done
  } > /etc/wireguard/wg0.conf
  umask 022
  systemctl enable wg-quick@wg0 >/dev/null 2>&1 || true
  systemctl restart wg-quick@wg0

  say "[$role] Firewall (ufw): tudo fechado, menos o necessário"
  ufw default deny incoming >/dev/null
  ufw default allow outgoing >/dev/null
  if [ -n "${ADMIN_IP:-}" ]; then
    fw "SSH só do seu IP" allow from "$ADMIN_IP" to any port 22 proto tcp
    echo "    SSH só do IP $ADMIN_IP (se o seu IP mudar, use o console do provedor e rode: ufw allow 22/tcp)"
  else
    # v6.6.4: "limit" do ufw bloqueava quem abre várias conexões seguidas (scp + ssh) — quem erra senha já cai no fail2ban
    ufw delete limit 22/tcp >/dev/null 2>&1 || true
    fw "SSH" allow 22/tcp
  fi
  for n in $(wg_ids); do ip=$(wg_ip "$n"); [ -n "$ip" ] && fw "WireGuard VYRON" allow from "$ip" to any port 51820 proto udp; done
}

# v6.6: regra do firewall com comentário; se o ufw recusar o comentário, grava a regra sem ele (e avisa se nem assim)
fw() {   # fw "COMENTÁRIO" allow|limit ...argumentos do ufw...
  local c="$1"; shift
  ufw "$@" comment "$c" >/dev/null 2>&1 && return 0
  ufw "$@" >/dev/null 2>&1 && return 0
  warn "o firewall recusou a regra: ufw $* (rode na mão para ver o motivo)"
  return 0
}

# v6.6: apaga regras do firewall que tenham esta porta (pelo número da regra — funciona com e sem comentário)
fw_drop_port() {   # fw_drop_port 5432
  local n
  while n=$(ufw status numbered 2>/dev/null | grep -E "^\[ *[0-9]+\] +$1/" | head -1 | sed -E 's/^\[ *([0-9]+)\].*/\1/'); [ -n "$n" ]; do
    ufw --force delete "$n" >/dev/null 2>&1 || break
  done
}

ufw_on() { ufw --force enable >/dev/null; ufw status verbose | sed 's/^/    /'; }

usage_agent() {   # usage_agent NOME PAPEL
  if [ -f "$HERE/usage-agent.sh" ]; then
    bash "$HERE/usage-agent.sh" install "https://$DOMAIN" "$USAGE_TOKEN" "$1" "$2" >/dev/null 2>&1 \
      && echo "    agente de uso instalado (aparece no painel › Uso das VPS)" || warn "o agente de uso não instalou (o painel só não mostra esta VPS)."
  else
    warn "usage-agent.sh não está ao lado do cluster.sh — o painel não vai mostrar o uso desta VPS."
  fi
}

# ── init ─────────────────────────────────────────────────────────────────────────────────
cmd_init() {
  local DOMAIN="" MEDIA_DOMAIN="" APP_IP="" DB_IP="" MEDIA_IP="" ADMIN_IP="" ADMIN_EMAIL="" CF_TUNNEL_TOKEN="" MAIL_RELAY="" MAIL_RELAY_USER="" MAIL_RELAY_PASS=""
  if [ -f "$CONF_SRC" ]; then
    echo "(achei $CONF_SRC: reaproveito as chaves e senhas; o que você passar agora substitui o resto)"
    # shellcheck disable=SC1090
    . "$CONF_SRC"
  fi
  while [ $# -gt 0 ]; do
    case "$1" in
      --domain) DOMAIN="$2"; shift 2;;            --media-domain) MEDIA_DOMAIN="$2"; shift 2;;
      --app-ip) APP_IP="$2"; shift 2;;            --db-ip) DB_IP="$2"; shift 2;;          --media-ip) MEDIA_IP="$2"; shift 2;;
      --admin-ip) ADMIN_IP="$2"; shift 2;;        --admin-email) ADMIN_EMAIL="$2"; shift 2;;
      --tunnel-token) CF_TUNNEL_TOKEN="$2"; shift 2;;
      --ssh-key-only) SSH_KEY_ONLY=1; shift;;   --ssh-password) SSH_KEY_ONLY=0; shift;;
      --mail-relay) MAIL_RELAY="$2"; shift 2;;    --mail-relay-user) MAIL_RELAY_USER="$2"; shift 2;; --mail-relay-pass) MAIL_RELAY_PASS="$2"; shift 2;;
      *) die "opção desconhecida: $1";;
    esac
  done
  [ -n "$DOMAIN" ] && [ -n "$APP_IP" ] && [ -n "$DB_IP" ] && [ -n "$MEDIA_IP" ] || die "informe --domain, --app-ip, --db-ip e --media-ip."
  [ -n "$MEDIA_DOMAIN" ] || MEDIA_DOMAIN="media.$DOMAIN"
  command -v wg >/dev/null 2>&1 || { apt-get update -qq && apt-get install -y -qq wireguard-tools >/dev/null; }
  gen_wg() { local p; p=$(wg genkey); echo "$p $(echo "$p" | wg pubkey)"; }
  [ -n "${WG_APP_PRIV:-}" ]   || read -r WG_APP_PRIV WG_APP_PUB <<<"$(gen_wg)"
  [ -n "${WG_DB_PRIV:-}" ]    || read -r WG_DB_PRIV WG_DB_PUB <<<"$(gen_wg)"
  [ -n "${WG_MEDIA_PRIV:-}" ] || read -r WG_MEDIA_PRIV WG_MEDIA_PUB <<<"$(gen_wg)"
  [ -n "${DB_PASS:-}" ]     || DB_PASS=$(openssl rand -hex 24)
  [ -n "${LK_KEY:-}" ]      || LK_KEY="VYRON$(openssl rand -hex 6)"
  [ -n "${LK_SECRET:-}" ]   || LK_SECRET=$(openssl rand -hex 32)
  [ -n "${TURN_SECRET:-}" ] || TURN_SECRET=$(openssl rand -hex 32)
  if [ -z "${USAGE_TOKEN:-}" ]; then
    USAGE_TOKEN=$(grep -E '^Usage__NodeToken=' /etc/vyron.env 2>/dev/null | cut -d= -f2- || true)
    [ -n "$USAGE_TOKEN" ] || USAGE_TOKEN=$(openssl rand -hex 24)
  fi
  write_conf
  say "Pronto: $CONF_SRC criado."
  cat <<TXT

Próximos passos:
  1) Copie para as outras VPS (junto com os scripts):
       scp $CONF_SRC $HERE/cluster.sh $HERE/usage-agent.sh root@$DB_IP:/root/
       scp $CONF_SRC $HERE/cluster.sh $HERE/usage-agent.sh root@$MEDIA_IP:/root/
  2) Na Cloudflare (DNS de $DOMAIN): crie $MEDIA_DOMAIN → $MEDIA_IP com a nuvem CINZA (DNS only).
  3) VPS do banco:  sudo bash /root/cluster.sh db
     VPS de mídia:  sudo bash /root/cluster.sh media
     Esta VPS:      sudo bash $HERE/cluster.sh app   e depois   sudo bash $HERE/cluster.sh app-migrate
TXT
}

# ── banco (PostgreSQL) ───────────────────────────────────────────────────────────────────
cmd_db() {
  load
  check_ip "$DB_IP" banco
  harden 2 banco
  say "[banco] PostgreSQL"
  apt-get install -y -qq postgresql postgresql-contrib >/dev/null
  local PGV; PGV=$(ls /etc/postgresql | sort -V | tail -1)
  local MEM; MEM=$(awk '/MemTotal/ {print int($2/1024)}' /proc/meminfo)
  local SB=$((MEM / 4)) ECS=$((MEM * 3 / 4)) MWM=$((MEM / 16)); [ "$MWM" -gt 1024 ] && MWM=1024
  mkdir -p "/etc/postgresql/$PGV/main/conf.d"
  cat > "/etc/postgresql/$PGV/main/conf.d/90-vyron.conf" <<PG
# VYRON — gerado pelo cluster.sh (memória da VPS: ${MEM} MB)
listen_addresses = 'localhost,$WG.2'
password_encryption = scram-sha-256
ssl = on
max_connections = 100
shared_buffers = ${SB}MB
effective_cache_size = ${ECS}MB
maintenance_work_mem = ${MWM}MB
work_mem = 8MB
wal_compression = on
random_page_cost = 1.1
idle_in_transaction_session_timeout = 60s
log_min_duration_statement = 1000
log_connections = off
# v6.18: estatística das consultas (cluster.sh slow-queries) — custo desprezível
shared_preload_libraries = 'pg_stat_statements'
pg_stat_statements.track = top
pg_stat_statements.max = 2000
PG
  local HBA="/etc/postgresql/$PGV/main/pg_hba.conf"
  sed -i '/# VYRON-cluster/d' "$HBA"
  echo "hostssl vyron vyron $WG.1/32 scram-sha-256   # VYRON-cluster: só o servidor do VYRON, pela rede privada" >> "$HBA"
  systemctl restart postgresql
  sudo -u postgres psql -v ON_ERROR_STOP=1 -q <<SQL
DO \$\$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'vyron') THEN CREATE ROLE vyron LOGIN; END IF;
END \$\$;
ALTER ROLE vyron WITH LOGIN PASSWORD '$DB_PASS' NOSUPERUSER NOCREATEDB NOCREATEROLE;
SQL
  if [ "$(sudo -u postgres psql -tAc "SELECT 1 FROM pg_database WHERE datname='vyron'")" != "1" ]; then
    sudo -u postgres createdb -O vyron -E UTF8 -T template0 vyron
  fi
  sudo -u postgres psql -q -d vyron -c "REVOKE ALL ON DATABASE vyron FROM PUBLIC; REVOKE CREATE ON SCHEMA public FROM PUBLIC; GRANT ALL ON SCHEMA public TO vyron;"
  sudo -u postgres psql -q -d vyron -c "CREATE EXTENSION IF NOT EXISTS pg_stat_statements;" >/dev/null 2>&1 || warn "pg_stat_statements não ligou (cluster.sh slow-queries fica indisponível)"
  fw "PostgreSQL só do servidor do VYRON" allow in on wg0 from "$WG.1" to any port 5432 proto tcp

  say "[banco] Cópia de segurança automática (todo dia às 03:30, guarda 14 dias)"
  mkdir -p /var/backups/vyron && chmod 700 /var/backups/vyron && chown postgres:postgres /var/backups/vyron
  cat > /usr/local/bin/vyron-db-backup <<'BK'
#!/usr/bin/env bash
# VYRON — cópia do banco (formato custom do pg_dump: restaura com pg_restore)
# v6.11: cópia externa criptografada (cluster.sh backup-r2) e situação gravada no próprio banco (o painel /admin lê e avisa)
set -euo pipefail
D=/var/backups/vyron; F="$D/vyron-$(date +%Y%m%d-%H%M).dump"
mark() {   # mark local=ok|fail remote=ok|fail|off
  local t; t=$(cat "$D/last-restore-test" 2>/dev/null || echo never)
  sudo -u postgres psql -q -d vyron -c "COMMENT ON DATABASE vyron IS 'vyron-backup $(date -u +%Y-%m-%dT%H:%M:%SZ) $1 $2 size=$(stat -c%s "$F" 2>/dev/null || echo 0) test=$t'" || true
}
if ! sudo -u postgres pg_dump -Fc -Z 6 vyron > "$F.tmp"; then rm -f "$F.tmp"; mark local=fail remote=off; exit 1; fi
mv "$F.tmp" "$F"
find "$D" -name 'vyron-*.dump' -mtime +14 -delete
REMOTE=off
RC=(rclone); [ -f /etc/vyron-rclone.conf ] && RC=(rclone --config /etc/vyron-rclone.conf)
if [ -s /etc/vyron-backup-remote ] && command -v rclone >/dev/null; then
  R="$(cat /etc/vyron-backup-remote)"
  if "${RC[@]}" copy "$F" "$R/db" --quiet; then REMOTE=ok; "${RC[@]}" delete --min-age 30d "$R/db" --quiet || true
  else REMOTE=fail; echo "aviso: envio externo falhou" >&2; fi
fi
mark local=ok remote=$REMOTE
BK
  chmod 750 /usr/local/bin/vyron-db-backup
  cat > /etc/systemd/system/vyron-db-backup.service <<'U'
[Unit]
Description=VYRON - copia de seguranca do banco
[Service]
Type=oneshot
ExecStart=/usr/local/bin/vyron-db-backup
U
  cat > /etc/systemd/system/vyron-db-backup.timer <<'U'
[Unit]
Description=VYRON - copia diaria do banco
[Timer]
OnCalendar=*-*-* 03:30:00
RandomizedDelaySec=10m
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload; systemctl enable --now vyron-db-backup.timer >/dev/null
  # v6.11: teste de restauração automático (uma vez por mês): restaura a última cópia num banco à parte e confere
  install -m 750 "$HERE/cluster.sh" /usr/local/bin/vyron-cluster
  cat > /etc/systemd/system/vyron-restore-test.service <<'U'
[Unit]
Description=VYRON - teste de restauracao da copia do banco
[Service]
Type=oneshot
ExecStart=/usr/local/bin/vyron-cluster backup-test --quiet
U
  cat > /etc/systemd/system/vyron-restore-test.timer <<'U'
[Unit]
Description=VYRON - teste mensal de restauracao
[Timer]
OnCalendar=*-*-05 04:30:00
RandomizedDelaySec=30m
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload; systemctl enable --now vyron-restore-test.timer >/dev/null
  [ -s /etc/vyron-backup-remote ] || echo "    Cópia só dentro desta VPS. Para mandar para fora (criptografada): sudo bash cluster.sh backup-r2"
  # v6.12: já faz a primeira cópia agora (o painel deixa de avisar "nenhuma cópia registrada" sem esperar as 03:30)
  /usr/local/bin/vyron-db-backup && echo "    primeira cópia feita agora" || warn "a primeira cópia do banco falhou (rode: sudo /usr/local/bin/vyron-db-backup)"
  usage_agent "banco" "banco de dados"
  ufw_on
  trim_conf banco 2
  pg_isready -h "$WG.2" -p 5432 >/dev/null && echo "    PostgreSQL ouvindo na rede privada ($WG.2:5432)" || warn "o PostgreSQL não respondeu em $WG.2 (veja: journalctl -u postgresql -n 30)"
  shred -u "$CONF_SRC" 2>/dev/null || rm -f "$CONF_SRC"
  say "Banco pronto. (A cópia do arquivo de configuração em /root foi apagada; fica só em $CONF, legível só pelo root.)"
}

# ── mídia (LiveKit + TURN) ───────────────────────────────────────────────────────────────
cmd_media() {   # cmd_media [NUMERO]  (3 = a 1ª VPS de voz; 4, 5... = as extras do media-add)
  load
  local idx="${1:-3}" NODE_NAME=midia
  if [ "$idx" != 3 ]; then
    case " ${MEDIA_EXTRA:-} " in *" $idx "*) ;; *) die "a VPS de voz $idx não está na configuração. Rode 'cluster.sh media-add' na VPS do servidor e copie o arquivo de novo.";; esac
    NODE_NAME=$(val "MEDIA${idx}_NAME")
  fi
  check_ip "$(wg_ip "$idx")" "$NODE_NAME"
  harden "$idx" "$NODE_NAME"
  # daqui para baixo, MEDIA_IP/MEDIA_DOMAIN são os desta VPS
  local my_ip my_dom
  my_ip=$(wg_ip "$idx")
  if [ "$idx" = 3 ]; then my_dom="$MEDIA_DOMAIN"; else my_dom=$(val "MEDIA${idx}_DOMAIN"); fi
  local MEDIA_IP="$my_ip" MEDIA_DOMAIN="$my_dom"
  local PUBLIC_IP LOCAL_IP; PUBLIC_IP="$MEDIA_IP"; LOCAL_IP=$(hostname -I | awk '{print $1}')

  say "[mídia] TURN (coturn) para as chamadas de DM"
  apt-get install -y -qq coturn >/dev/null
  cat > /etc/turnserver.conf <<TURN
# VYRON — gerado pelo cluster.sh (rode o script de novo em vez de editar)
listening-port=3478
fingerprint
use-auth-secret
static-auth-secret=$TURN_SECRET
realm=vyron
server-name=$MEDIA_DOMAIN
min-port=49160
max-port=49400
total-quota=300
user-quota=12
max-bps=8000000
stale-nonce=600
no-multicast-peers
no-cli
no-tlsv1
no-tlsv1_1
denied-peer-ip=0.0.0.0-0.255.255.255
denied-peer-ip=10.0.0.0-10.255.255.255
denied-peer-ip=100.64.0.0-100.127.255.255
denied-peer-ip=127.0.0.0-127.255.255.255
denied-peer-ip=169.254.0.0-169.254.255.255
denied-peer-ip=172.16.0.0-172.31.255.255
denied-peer-ip=192.0.0.0-192.0.0.255
denied-peer-ip=192.168.0.0-192.168.255.255
denied-peer-ip=198.18.0.0-198.19.255.255
denied-peer-ip=224.0.0.0-255.255.255.255
denied-peer-ip=::1
denied-peer-ip=fc00::-fdff:ffff:ffff:ffff:ffff:ffff:ffff:ffff
denied-peer-ip=fe80::-febf:ffff:ffff:ffff:ffff:ffff:ffff:ffff
TURN
  if [ "$PUBLIC_IP" != "$LOCAL_IP" ]; then echo "external-ip=$PUBLIC_IP/$LOCAL_IP" >> /etc/turnserver.conf; fi
  chmod 640 /etc/turnserver.conf; chgrp turnserver /etc/turnserver.conf 2>/dev/null || true
  [ -f /etc/default/coturn ] && sed -i 's/^#\?TURNSERVER_ENABLED=.*/TURNSERVER_ENABLED=1/' /etc/default/coturn
  systemctl enable coturn >/dev/null 2>&1 || true
  systemctl restart coturn || warn "o coturn não iniciou (journalctl -u coturn -n 30)"

  say "[mídia] Servidor de voz e vídeo (LiveKit)"
  command -v livekit-server >/dev/null 2>&1 || curl -sSL https://get.livekit.io | bash || die "não consegui instalar o LiveKit."
  id -u livekit >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin livekit
  cat > /etc/livekit.yaml <<LK
# VYRON — gerado pelo cluster.sh
port: 7880
bind_addresses:
  - 0.0.0.0
rtc:
  tcp_port: 7881
  udp_port: 7882
  use_external_ip: true
keys:
  $LK_KEY: $LK_SECRET
room:
  empty_timeout: 120
  max_participants: 100
# v7.02: aviso de "quem está falando" mais rápido (padrão: a cada 500 ms com média de 2) — os apps também medem sozinhos
audio:
  update_interval: 200
  smooth_intervals: 1
logging:
  level: info
LK
  chown root:livekit /etc/livekit.yaml; chmod 640 /etc/livekit.yaml
  local LK_BIN; LK_BIN=$(command -v livekit-server || echo /usr/local/bin/livekit-server)
  cat > /etc/systemd/system/livekit.service <<UNIT
[Unit]
Description=VYRON - servidor de midia (LiveKit)
After=network-online.target

[Service]
User=livekit
ExecStart=$LK_BIN --config /etc/livekit.yaml
Restart=always
RestartSec=5
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
LimitNOFILE=65536

[Install]
WantedBy=multi-user.target
UNIT
  systemctl daemon-reload; systemctl enable livekit >/dev/null 2>&1 || true; systemctl restart livekit

  say "[mídia] HTTPS (Caddy) para wss://$MEDIA_DOMAIN"
  command -v caddy >/dev/null 2>&1 || apt-get install -y -qq caddy >/dev/null
  cat > /etc/caddy/Caddyfile <<CADDY
# VYRON — gerado pelo cluster.sh
$MEDIA_DOMAIN {
    header -Server
    reverse_proxy 127.0.0.1:7880
}
# v7.40: a porta 80 (que só manda para o HTTPS) também não anuncia o Caddy. A renovação do certificado continua por ela.
http://$MEDIA_DOMAIN {
    header -Server
    redir https://{host}{uri} permanent
}
CADDY
  systemctl reload caddy 2>/dev/null || systemctl restart caddy
  local resolved; resolved=$(getent ahostsv4 "$MEDIA_DOMAIN" | awk '{print $1; exit}' || true)
  [ "$resolved" = "$MEDIA_IP" ] || warn "$MEDIA_DOMAIN aponta para '${resolved:-nada}', e não para $MEDIA_IP. Crie o registro A na Cloudflare com a nuvem CINZA — sem isso o HTTPS da voz não sai."

  say "[mídia] Portas públicas (só as de voz/vídeo)"
  fw "certificado HTTPS Lets Encrypt" allow 80/tcp
  fw "voz wss $MEDIA_DOMAIN" allow 443/tcp
  fw "LiveKit TCP" allow 7881/tcp
  fw "LiveKit UDP" allow 7882/udp
  fw "TURN" allow 3478/udp
  fw "TURN" allow 3478/tcp
  fw "TURN retransmissão" allow 49160:49400/udp
  fw "API do LiveKit só do servidor do VYRON" allow in on wg0 from "$WG.1" to any port 7880 proto tcp
  fw_drop_port 5432   # o banco nunca fica na VPS de mídia (sobra de um "db" rodado aqui por engano)
  usage_agent "$NODE_NAME" "voz e vídeo"
  ufw_on
  trim_conf midia "$idx"
  shred -u "$CONF_SRC" 2>/dev/null || rm -f "$CONF_SRC"
  say "Mídia pronta ($NODE_NAME): wss://$MEDIA_DOMAIN • TURN $MEDIA_DOMAIN:3478"
  echo "    Dica: peça ao provedor a proteção anti-DDoS de UDP para este IP ($MEDIA_IP). Ataque em voz/vídeo não derruba mais o chat."
}

# ── servidor (VYRON + e-mail + túnel) ────────────────────────────────────────────────────
mail_setup() {
  say "[servidor] E-mail de envio (Postfix + assinatura DKIM) — só para o \"esqueci a senha\""
  export DEBIAN_FRONTEND=noninteractive
  echo "postfix postfix/main_mailer_type select Internet Site" | debconf-set-selections
  echo "postfix postfix/mailname string $DOMAIN" | debconf-set-selections
  apt-get install -y -qq postfix opendkim opendkim-tools >/dev/null
  postconf -e "myhostname = mail.$DOMAIN" "myorigin = $DOMAIN" "mydestination = localhost" \
    "inet_interfaces = loopback-only" "inet_protocols = ipv4" "mynetworks = 127.0.0.0/8" \
    "smtpd_relay_restrictions = permit_mynetworks, reject" "disable_vrfy_command = yes" \
    "smtpd_banner = \$myhostname ESMTP" "message_size_limit = 10485760" "smtp_tls_security_level = may" \
    "smtp_tls_loglevel = 1" "smtpd_milters = inet:127.0.0.1:8891" "non_smtpd_milters = inet:127.0.0.1:8891" "milter_default_action = accept"
  # v7.18: rodar de novo SEM --mail-relay não apaga mais o serviço de envio já configurado (a senha do relay sai do
  # vyron-cluster.env depois da instalação, mas fica em /etc/postfix/sasl_passwd). Antes o relay sumia e sobrava
  # "smtp_tls_wrappermode = yes" (porta 465) — os e-mails ficavam presos com "server unavailable or unable to receive mail".
  local relay=""
  if [ -n "${MAIL_RELAY:-}" ]; then
    local host="${MAIL_RELAY%:*}" port="${MAIL_RELAY##*:}"
    [ "$host" = "$port" ] && port=587
    relay="[$host]:$port"
    umask 077; echo "$relay $MAIL_RELAY_USER:$MAIL_RELAY_PASS" > /etc/postfix/sasl_passwd; umask 022
    postmap /etc/postfix/sasl_passwd
  elif [ -s /etc/postfix/sasl_passwd ]; then
    relay=$(awk 'NF>=2 {print $1; exit}' /etc/postfix/sasl_passwd)
    [ -f /etc/postfix/sasl_passwd.db ] || postmap /etc/postfix/sasl_passwd
  fi
  if [ -n "$relay" ]; then
    local rport="${relay##*:}"
    postconf -e "relayhost = $relay" "smtp_sasl_auth_enable = yes" "smtp_sasl_password_maps = hash:/etc/postfix/sasl_passwd" \
      "smtp_sasl_security_options = noanonymous" "smtp_sasl_tls_security_options = noanonymous" "smtp_tls_security_level = encrypt" \
      "smtp_tls_wrappermode = $([ "$rport" = 465 ] && echo yes || echo no)"   # 465 = TLS desde o começo; 587 = STARTTLS
    echo "    envio pelo serviço $relay (relay)"
  else
    postconf -e "relayhost =" "smtp_sasl_auth_enable = no" "smtp_tls_wrappermode = no"
  fi
  mkdir -p "/etc/opendkim/keys/$DOMAIN"
  if [ ! -f "/etc/opendkim/keys/$DOMAIN/vyron.private" ]; then
    opendkim-genkey -b 2048 -d "$DOMAIN" -s vyron -D "/etc/opendkim/keys/$DOMAIN"
  fi
  chown -R opendkim:opendkim /etc/opendkim; chmod 700 "/etc/opendkim/keys/$DOMAIN"; chmod 600 "/etc/opendkim/keys/$DOMAIN/vyron.private"
  cat > /etc/opendkim.conf <<DK
# VYRON — gerado pelo cluster.sh
Syslog yes
UMask 007
UserID opendkim
Socket inet:8891@127.0.0.1
PidFile /run/opendkim/opendkim.pid
Mode s
Canonicalization relaxed/simple
Domain $DOMAIN
Selector vyron
KeyFile /etc/opendkim/keys/$DOMAIN/vyron.private
OversignHeaders From
SubDomains no
DK
  [ -f /etc/default/opendkim ] && sed -i 's/^SOCKET=.*/SOCKET=inet:8891@127.0.0.1/' /etc/default/opendkim
  systemctl enable opendkim postfix >/dev/null 2>&1 || true
  systemctl restart opendkim; systemctl restart postfix
  if [ -z "${MAIL_RELAY:-}" ] && ! timeout 6 bash -c '</dev/tcp/gmail-smtp-in.l.google.com/25' 2>/dev/null; then
    warn "a porta 25 de saída está BLOQUEADA nesta VPS (comum em provedores). Os e-mails não vão sair direto.
    Peça ao provedor para liberar a porta 25, ou use um serviço de envio (Brevo, Amazon SES...):
      sudo bash cluster.sh init ... --mail-relay smtp-relay.brevo.com:587 --mail-relay-user USUARIO --mail-relay-pass SENHA
    e rode 'cluster.sh app' de novo."
  fi
  local dkim; dkim=$(tr -d '\n' < "/etc/opendkim/keys/$DOMAIN/vyron.txt" | sed -E 's/.*\( *//; s/ *\).*//; s/"[[:space:]]*"//g; s/"//g; s/[[:space:]]+/ /g')
  local spf="v=spf1 ip4:$APP_IP -all"
  [ -n "${MAIL_RELAY:-}" ] && spf="v=spf1 ip4:$APP_IP include:(veja-no-seu-servico-de-envio) -all"
  cat > /root/vyron-dns-email.txt <<DNS
Registros de DNS para o e-mail do VYRON (crie na Cloudflare, todos com a nuvem CINZA / DNS only):

  Tipo TXT   Nome: $DOMAIN                Conteúdo: $spf
  Tipo TXT   Nome: vyron._domainkey       Conteúdo: $dkim
  Tipo TXT   Nome: _dmarc                 Conteúdo: v=DMARC1; p=quarantine; adkim=s; aspf=s${ADMIN_EMAIL:+; rua=mailto:$ADMIN_EMAIL}
  Tipo A     Nome: mail                   Conteúdo: $APP_IP

E no painel do PROVEDOR da VPS: DNS reverso (PTR) do IP $APP_IP → mail.$DOMAIN

Atenção: e-mail enviado direto desta VPS mostra o IP dela ($APP_IP) no SPF e nos cabeçalhos — quem receber pode descobrir
o IP do servidor (que a Cloudflare esconde). Para esconder de verdade, use um serviço de envio (--mail-relay).
DNS
  chmod 600 /root/vyron-dns-email.txt
  echo "    registros de DNS do e-mail em /root/vyron-dns-email.txt"
}

cmd_app() {
  load
  check_ip "$APP_IP" servidor
  echo app > /etc/vyron-role
  harden 1 servidor
  local ENVF=/etc/vyron.env
  say "[servidor] Parando o VYRON para trocar a configuração"
  systemctl stop vyron 2>/dev/null || true
  set_env $ENVF Database__Provider postgres
  if [ -s "$EXT_DB" ]; then   # v6.99: banco na Supabase — rodar o "app" de novo (media-add...) não volta para o banco antigo
    set_env $ENVF ConnectionStrings__Default "$(cat "$EXT_DB")"
    echo "    banco: Supabase ($(ext_host)) — para voltar: cluster.sh supabase-off ou db-back"
  else
    set_env $ENVF ConnectionStrings__Default "$(OWN_DB_CS_FN)"
  fi
  set_env $ENVF LiveKit__InternalUrl "http://$WG.3:7880"
  set_env $ENVF LiveKit__PublicUrl "wss://$MEDIA_DOMAIN"
  set_env $ENVF LiveKit__ApiKey "$LK_KEY"
  set_env $ENVF LiveKit__ApiSecret "$LK_SECRET"
  set_env $ENVF LiveKit__Name "midia"
  set_env $ENVF LiveKit__MaxPeople "${MEDIA_MAX:-0}"
  set_env $ENVF LiveKit__PremiumOnly "$([ "${MEDIA_PREMIUM:-0}" = 1 ] && echo true || echo false)"
  set_env $ENVF Rtc__TurnSecret "$TURN_SECRET"
  # v6.5: VPS de voz extras (media-add) — cada uma vira LiveKit__Nodes__N; o TURN delas entra na lista (o das "só Premium" só para o Premium)
  sed -i -E '/^(Rtc__TurnUrls__|Rtc__PremiumTurnUrls__|LiveKit__Nodes__)/d' $ENVF
  local t=0 pt=0 k=0 n dom
  if [ "${MEDIA_PREMIUM:-0}" = 1 ]; then
    set_env $ENVF Rtc__PremiumTurnUrls__$((pt++)) "turn:$MEDIA_DOMAIN:3478?transport=udp"; set_env $ENVF Rtc__PremiumTurnUrls__$((pt++)) "turn:$MEDIA_DOMAIN:3478?transport=tcp"
  else
    set_env $ENVF Rtc__TurnUrls__$((t++)) "turn:$MEDIA_DOMAIN:3478?transport=udp"; set_env $ENVF Rtc__TurnUrls__$((t++)) "turn:$MEDIA_DOMAIN:3478?transport=tcp"
  fi
  for n in ${MEDIA_EXTRA:-}; do
    dom=$(val "MEDIA${n}_DOMAIN")
    set_env $ENVF "LiveKit__Nodes__${k}__Name" "$(val "MEDIA${n}_NAME")"
    set_env $ENVF "LiveKit__Nodes__${k}__PublicUrl" "wss://$dom"
    set_env $ENVF "LiveKit__Nodes__${k}__InternalUrl" "http://$WG.$n:7880"
    set_env $ENVF "LiveKit__Nodes__${k}__MaxPeople" "$(val "MEDIA${n}_MAX")"
    if [ "$(val "MEDIA${n}_PREMIUM")" = 1 ]; then
      set_env $ENVF "LiveKit__Nodes__${k}__PremiumOnly" true
      set_env $ENVF Rtc__PremiumTurnUrls__$((pt++)) "turn:$dom:3478?transport=udp"; set_env $ENVF Rtc__PremiumTurnUrls__$((pt++)) "turn:$dom:3478?transport=tcp"
    else
      set_env $ENVF "LiveKit__Nodes__${k}__PremiumOnly" false
      set_env $ENVF Rtc__TurnUrls__$((t++)) "turn:$dom:3478?transport=udp"; set_env $ENVF Rtc__TurnUrls__$((t++)) "turn:$dom:3478?transport=tcp"
    fi
    k=$((k + 1))
  done
  [ "$k" -gt 0 ] && echo "    VPS de voz: midia + $k extra(s) — prioridade Premium no painel › Configurações"
  set_env $ENVF Usage__NodeToken "$USAGE_TOKEN"
  set_env $ENVF App__PublicUrl "https://$DOMAIN"
  set_env $ENVF Mail__From "VYRON <nao-responda@$DOMAIN>"
  set_env $ENVF Mail__Host "127.0.0.1"
  set_env $ENVF Mail__Port "25"

  say "[servidor] Voz e TURN agora ficam na VPS de mídia: desligando os daqui"
  for s in livekit coturn; do systemctl disable --now "$s" >/dev/null 2>&1 || true; done
  for r in "7881/tcp" "7882/udp" "3478/udp" "3478/tcp" "49160:49400/udp"; do ufw delete allow "$r" >/dev/null 2>&1 || true; done

  mail_setup

  say "[servidor] Cloudflare Tunnel (o site entra só por ele — o IP fica escondido)"
  if ! command -v cloudflared >/dev/null 2>&1; then
    mkdir -p --mode=0755 /usr/share/keyrings
    curl -fsSL https://pkg.cloudflare.com/cloudflare-main.gpg -o /usr/share/keyrings/cloudflare-main.gpg
    echo 'deb [signed-by=/usr/share/keyrings/cloudflare-main.gpg] https://pkg.cloudflare.com/cloudflared any main' > /etc/apt/sources.list.d/cloudflared.list
    apt-get update -qq && apt-get install -y -qq cloudflared >/dev/null
  fi
  if [ -n "${CF_TUNNEL_TOKEN:-}" ] && ! systemctl is-active --quiet cloudflared; then
    cloudflared service install "$CF_TUNNEL_TOKEN" >/dev/null 2>&1 && echo "    túnel instalado e ligado" || warn "o túnel não instalou — confira o token."
  elif systemctl is-active --quiet cloudflared; then echo "    túnel já está ligado"
  else echo "    sem token: crie o túnel no painel da Cloudflare e rode: sudo cloudflared service install TOKEN"; fi
  echo "    No painel do túnel deixe UMA rota: $DOMAIN → HTTP → localhost:5080 (a rota /rtc não é mais necessária)."
  tunnel_protocol "${TUNNEL_PROTOCOL:-http2}"   # v6.18: TCP por padrão (o QUIC/UDP caía junto quando a rede da VPS perdia pacotes)

  if systemctl is-active --quiet caddy; then
    fw "endereço antigo Caddy até todos atualizarem" allow 80/tcp
    fw "endereço antigo Caddy até todos atualizarem" allow 443/tcp
    echo "    Caddy do endereço antigo continua (80/443 abertas). Quando todos usarem o app 6.4: sudo bash cluster.sh close-web"
  fi

  say "[servidor] Cópia de segurança das chaves e configurações (todo dia, guarda 14)"
  cat > /usr/local/bin/vyron-app-backup <<'BK'
#!/usr/bin/env bash
# VYRON — cópia das chaves/configurações (e dos anexos, quando há cópia externa)
# v6.11: externa criptografada (cluster.sh backup-r2); anexos sincronizados (apagados vão para uploads-old por 14 dias);
# situação gravada em Data/backup-status.txt (o painel /admin lê e avisa)
set -uo pipefail
D=/var/backups/vyron-app; mkdir -p "$D"; chmod 700 "$D"
F="$D/vyron-app-$(date +%Y%m%d).tgz"
LOCAL=ok; tar -czf "$F" -C /opt/vyron Data /etc/vyron.env /etc/vyron-cluster.env 2>/dev/null || [ -s "$F" ] || LOCAL=fail
find "$D" -name 'vyron-app-*.tgz' -mtime +14 -delete
REMOTE=off
RC=(rclone); [ -f /etc/vyron-rclone.conf ] && RC=(rclone --config /etc/vyron-rclone.conf)
if [ -s /etc/vyron-backup-remote ] && command -v rclone >/dev/null; then
  R="$(cat /etc/vyron-backup-remote)"; REMOTE=ok
  "${RC[@]}" copy "$D" "$R/app" --quiet || REMOTE=fail
  "${RC[@]}" delete --min-age 30d "$R/app" --quiet || true
  "${RC[@]}" sync /opt/vyron/Uploads "$R/uploads" --exclude "thumbs/**" --backup-dir "$R/uploads-old/$(date +%Y%m%d)" --quiet || REMOTE=fail
  "${RC[@]}" delete --min-age 14d "$R/uploads-old" --rmdirs --quiet || true
fi
echo "vyron-backup $(date -u +%Y-%m-%dT%H:%M:%SZ) local=$LOCAL remote=$REMOTE size=$(stat -c%s "$F" 2>/dev/null || echo 0)" > /opt/vyron/Data/backup-status.txt
chown vyron:vyron /opt/vyron/Data/backup-status.txt 2>/dev/null || true
[ "$LOCAL" = ok ] && [ "$REMOTE" != fail ]
BK
  chmod 750 /usr/local/bin/vyron-app-backup
  cat > /etc/systemd/system/vyron-app-backup.service <<'U'
[Unit]
Description=VYRON - copia das chaves e configuracoes
[Service]
Type=oneshot
ExecStart=/usr/local/bin/vyron-app-backup
U
  cat > /etc/systemd/system/vyron-app-backup.timer <<'U'
[Unit]
Description=VYRON - copia diaria das chaves e configuracoes
[Timer]
OnCalendar=*-*-* 04:00:00
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload; systemctl enable --now vyron-app-backup.timer >/dev/null
  # v6.12: primeira cópia agora (o painel deixa de avisar sem esperar as 04:00)
  /usr/local/bin/vyron-app-backup && echo "    primeira cópia das chaves feita agora" || warn "a primeira cópia das chaves falhou (rode: sudo /usr/local/bin/vyron-app-backup)"
  [ -s "$EXT_DB" ] && { ext_backup_install || true; }
  ufw_on

  say "[servidor] Conferindo a rede privada"
  if [ -s "$EXT_DB" ]; then
    timeout 5 bash -c "</dev/tcp/$(ext_host)/$(ext_port)" 2>/dev/null && echo "    banco Supabase OK ($(ext_host))" || warn "não alcancei a Supabase em $(ext_host):$(ext_port)."
  else
    timeout 5 bash -c "</dev/tcp/$WG.2/5432" 2>/dev/null && echo "    banco OK ($WG.2:5432)" || warn "não alcancei o banco em $WG.2:5432 — rode 'cluster.sh db' na VPS do banco antes."
  fi
  timeout 5 bash -c "</dev/tcp/$WG.3/7880" 2>/dev/null && echo "    mídia OK ($WG.3:7880)" || warn "não alcancei a mídia em $WG.3:7880 — rode 'cluster.sh media' na VPS de mídia antes."
  for n in ${MEDIA_EXTRA:-}; do
    timeout 5 bash -c "</dev/tcp/$WG.$n/7880" 2>/dev/null && echo "    $(val "MEDIA${n}_NAME") OK ($WG.$n:7880)" || warn "não alcancei $(val "MEDIA${n}_NAME") em $WG.$n:7880 — rode 'cluster.sh media $n' nela (o VYRON só manda salas para ela quando responder)."
  done

  if [ -f /opt/vyron/Data/vyron.db ] && [ ! -f /opt/vyron/Data/migrated-to-postgres ]; then
    say "Falta copiar os dados: sudo bash $HERE/cluster.sh app-migrate   (o VYRON fica parado até lá)"
  else
    systemctl start vyron; say "VYRON ligado."
  fi
  echo "    Registros de DNS do e-mail: cat /root/vyron-dns-email.txt"
}

cmd_app_migrate() {
  load
  [ -f /opt/vyron/Data/vyron.db ] || die "não achei /opt/vyron/Data/vyron.db."
  [ -x /opt/vyron/VYRON.Server ] || die "o VYRON não está instalado em /opt/vyron (rode o deploy-server.ps1 com a versão 6.4 antes)."
  systemctl stop vyron 2>/dev/null || true
  say "Cópia extra do SQLite antes de migrar"
  cp /opt/vyron/Data/vyron.db "/opt/vyron/Data/vyron-antes-do-postgres-$(date +%Y%m%d-%H%M).db"
  say "Copiando os dados para o PostgreSQL (pode levar alguns minutos)"
  # v6.6.6: roda do mesmo jeito que o serviço (usuário vyron + EnvironmentFile do systemd).
  # Antes: "sudo -u vyron ... . /etc/vyron.env" falhava — o arquivo é só do root e tem valores com espaço/"<".
  if systemd-run --quiet --wait --pipe --collect -p User=vyron -p WorkingDirectory=/opt/vyron -p EnvironmentFile=/etc/vyron.env \
       /opt/vyron/VYRON.Server --migrate-sqlite-to-postgres Data/vyron.db; then
    date -Iseconds > /opt/vyron/Data/migrated-to-postgres; chown vyron:vyron /opt/vyron/Data/migrated-to-postgres
    systemctl start vyron
    local code="" i
    for i in $(seq 1 30); do sleep 2; code=$(curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:5080/api/servers || true); [ "$code" = "401" ] && break; done
    [ "$code" = "401" ] && say "Pronto! O VYRON está no PostgreSQL. (O vyron.db ficou guardado como cópia.)" || warn "resposta inesperada ($code): journalctl -u vyron -n 50 --no-pager"
  else
    warn "a cópia falhou — nada foi apagado. Para voltar ao SQLite: tire as linhas Database__Provider e ConnectionStrings__Default de /etc/vyron.env e rode: systemctl start vyron"
    exit 1
  fi
}

# ── v6.5: VPS de voz extras ──────────────────────────────────────────────────────────────
conf_for_edit() {
  # na VPS do servidor: a cópia completa (com todas as chaves) está em /root ou em /etc
  if [ ! -f "$CONF_SRC" ]; then [ -f "$CONF" ] && install -m 600 "$CONF" "$CONF_SRC" || die "não achei a configuração — rode isto na VPS do SERVIDOR (onde fez o 'init')."; fi
  grep -q '^WG_APP_PRIV=..' "$CONF_SRC" || die "esta não é a VPS do servidor (a configuração daqui não tem todas as chaves). Rode na VPS do SERVIDOR."
  # shellcheck disable=SC1090
  set -a; . "$CONF_SRC"; set +a
}

cmd_media_add() {
  conf_for_edit
  local ip="" name="" dom="" max=0 premium=0 reuse=0
  while [ $# -gt 0 ]; do
    case "$1" in
      --ip) ip="$2"; shift 2;; --name) name="$2"; shift 2;; --domain) dom="$2"; shift 2;;
      --max) max="$2"; shift 2;; --premium) premium=1; shift;;
      --reuse-db) reuse=1; shift;;   # v7.14: a VPS do banco antigo vira VPS de voz (o banco já está na Supabase)
      *) die "opção desconhecida: $1";;
    esac
  done
  if [ "$reuse" = 1 ]; then
    [ -s "$EXT_DB" ] || die "o VYRON ainda usa o banco próprio — a VPS do banco não pode virar de voz. (Rode isto depois do 'cluster.sh supabase'.)"
    [ -n "$ip" ] || ip="$DB_IP"
    [ "$ip" = "$DB_IP" ] || die "--reuse-db é para a VPS do banco ($DB_IP); você passou $ip."
    [ "${DB_RETIRED:-0}" = 1 ] || {
      warn "a VPS do banco ($DB_IP) vai virar VPS de voz. Rode ANTES nela: sudo bash /root/cluster.sh db-retire (guarda a última cópia e desliga o PostgreSQL).
Depois disso 'supabase-off' e 'db-back' deixam de existir (não há mais banco próprio). Continuar? (digite SIM)"
      local r; read -r r; [ "$r" = "SIM" ] || die "cancelado."
    }
    DB_RETIRED=1
  fi
  [[ "$ip" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "informe o IP da VPS nova: --ip 1.2.3.4"
  [[ "$max" =~ ^[0-9]+$ ]] || die "--max é um número de pessoas (0 = sem número fixo)."
  local n idx=4
  for n in $(wg_ids); do [ "$(wg_ip "$n")" = "$ip" ] && die "o IP $ip já faz parte do VYRON (VPS $n).$([ "$ip" = "${DB_IP:-x}" ] && echo " É a VPS do banco: para ela virar de voz use --reuse-db.")"; done
  while case " ${MEDIA_EXTRA:-} " in *" $idx "*) true;; *) false;; esac; do idx=$((idx + 1)); done
  [ "$idx" -le 250 ] || die "VPS de voz demais."
  [ -n "$name" ] || name="midia$((idx - 2))"
  name=$(echo "$name" | tr -cd 'a-zA-Z0-9_.-' | cut -c1-40); [ -n "$name" ] && [ "$name" != "midia" ] || die "nome inválido."
  for n in ${MEDIA_EXTRA:-}; do [ "$(val "MEDIA${n}_NAME")" = "$name" ] && die "já existe uma VPS de voz chamada $name."; done
  [ -n "$dom" ] || dom="media$((idx - 2)).$DOMAIN"
  command -v wg >/dev/null 2>&1 || { apt-get update -qq && apt-get install -y -qq wireguard-tools >/dev/null; }
  local priv; priv=$(wg genkey)
  printf -v "MEDIA${idx}_IP" '%s' "$ip"; printf -v "MEDIA${idx}_DOMAIN" '%s' "$dom"; printf -v "MEDIA${idx}_NAME" '%s' "$name"
  printf -v "MEDIA${idx}_MAX" '%s' "$max"; printf -v "MEDIA${idx}_PREMIUM" '%s' "$premium"
  printf -v "WG_MEDIA${idx}_PRIV" '%s' "$priv"; printf -v "WG_MEDIA${idx}_PUB" '%s' "$(echo "$priv" | wg pubkey)"
  MEDIA_EXTRA="$(echo ${MEDIA_EXTRA:-} $idx)"
  write_conf
  say "VPS de voz '$name' adicionada (número $idx, rede privada $WG.$idx)$([ "$premium" = 1 ] && echo ' — só Premium')."
  cat <<TXT

Próximos passos:
  1) Na Cloudflare (DNS de $DOMAIN): crie $dom → $ip com a nuvem CINZA (DNS only).
  2) Copie para a VPS nova:   scp $CONF_SRC $HERE/cluster.sh $HERE/usage-agent.sh root@$ip:/root/
  3) Na VPS nova:             sudo bash /root/cluster.sh media $idx
  4) De volta AQUI:           sudo bash $HERE/cluster.sh app        (rede privada + o VYRON passa a usar a VPS nova)
  Opcional: peça ao provedor proteção anti-DDoS de UDP para $ip.
  As outras VPS (banco e mídia) não precisam de nada.
TXT
}

cmd_media_remove() {
  conf_for_edit
  local who="${1:?informe o nome (ou número) da VPS de voz: cluster.sh media-remove midia2}" n idx="" keep=""
  for n in ${MEDIA_EXTRA:-}; do
    if [ "$n" = "$who" ] || [ "$(val "MEDIA${n}_NAME")" = "$who" ]; then idx=$n; else keep="$keep $n"; fi
  done
  [ -n "$idx" ] || die "não achei a VPS de voz '$who' entre as extras ($(cmd_media_list | tr '\n' ' ')). A 1ª (midia) não sai por aqui."
  local name; name=$(val "MEDIA${idx}_NAME")
  for k in MEDIA${idx}_IP MEDIA${idx}_DOMAIN MEDIA${idx}_NAME MEDIA${idx}_MAX MEDIA${idx}_PREMIUM WG_MEDIA${idx}_PRIV WG_MEDIA${idx}_PUB; do unset "$k"; done
  MEDIA_EXTRA="$(echo $keep)"
  write_conf
  say "VPS de voz '$name' removida da configuração."
  echo "    Agora rode AQUI: sudo bash $HERE/cluster.sh app   (o VYRON para de mandar salas para ela)."
  echo "    Dica: antes, no painel › Uso das VPS, marque \"Não receber salas novas\" nela e espere esvaziar — assim ninguém cai."
}

cmd_media_list() {
  [ -f "$CONF_SRC" ] || [ -f "$CONF" ] || die "sem configuração."
  # shellcheck disable=SC1090
  set -a; . "$( [ -f "$CONF_SRC" ] && echo "$CONF_SRC" || echo "$CONF")"; set +a
  echo "midia (3)  $MEDIA_IP  $MEDIA_DOMAIN$([ "${MEDIA_PREMIUM:-0}" = 1 ] && echo '  só Premium')"
  local n
  for n in ${MEDIA_EXTRA:-}; do
    echo "$(val "MEDIA${n}_NAME") ($n)  $(val "MEDIA${n}_IP")  $(val "MEDIA${n}_DOMAIN")$([ "$(val "MEDIA${n}_PREMIUM")" = 1 ] && echo '  só Premium')$([ "$(val "MEDIA${n}_MAX")" != 0 ] && echo "  máx. $(val "MEDIA${n}_MAX") pessoas")"
  done
}

# v6.6: desfaz o "db" rodado na VPS errada (apaga o PostgreSQL DESTA VPS — nunca rode na VPS do banco de verdade)
cmd_undo_db() {
  if [ -f "$CONF" ] || [ -f "$CONF_SRC" ]; then
    # shellcheck disable=SC1090
    set -a; . "$( [ -f "$CONF_SRC" ] && echo "$CONF_SRC" || echo "$CONF")"; set +a
    if [ "${VYRON_FORCE:-0}" != 1 ]; then
      case " $(hostname -I 2>/dev/null) " in *" ${DB_IP:-x} "*) die "esta é a VPS do BANCO ($DB_IP) — aqui o banco é o de verdade. Não vou apagar.";; esac
      local pub; pub=$(curl -s4 --max-time 5 https://api.ipify.org 2>/dev/null || true)
      [ -n "$pub" ] && [ "$pub" = "${DB_IP:-x}" ] && die "esta é a VPS do BANCO ($DB_IP) — aqui o banco é o de verdade. Não vou apagar."
    fi
  fi
  say "Tirando o PostgreSQL instalado por engano nesta VPS"
  systemctl disable --now vyron-db-backup.timer >/dev/null 2>&1 || true
  systemctl disable --now postgresql >/dev/null 2>&1 || true
  export DEBIAN_FRONTEND=noninteractive
  apt-get purge -y -qq 'postgresql*' >/dev/null 2>&1 || true
  apt-get autoremove -y -qq >/dev/null 2>&1 || true
  rm -rf /var/lib/postgresql /etc/postgresql /var/backups/vyron /usr/local/bin/vyron-db-backup /etc/systemd/system/vyron-db-backup.service /etc/systemd/system/vyron-db-backup.timer
  systemctl daemon-reload
  fw_drop_port 5432
  rm -f /etc/vyron-cluster.env
  say "Pronto. Agora copie o arquivo completo da VPS do SERVIDOR para cá e rode o comando certo desta VPS (ex.: cluster.sh media)."
}

cmd_close_web() {
  say "Fechando 80/443 da VPS do servidor (o site fica só pelo Cloudflare Tunnel)"
  systemctl disable --now caddy >/dev/null 2>&1 || true
  ufw delete allow 80/tcp >/dev/null 2>&1 || true
  ufw delete allow 443/tcp >/dev/null 2>&1 || true
  ufw status verbose | sed 's/^/    /'
  echo "    Dica: peça ao provedor um IP NOVO para esta VPS — o antigo já era público."
}

cmd_mail_test() {
  local to="${1:?informe o e-mail: cluster.sh mail-test voce@x.com}"
  load
  printf 'Subject: VYRON - teste de e-mail\nFrom: VYRON <nao-responda@%s>\nTo: %s\n\nSe chegou, o e-mail do VYRON está funcionando.\n' "$DOMAIN" "$to" | /usr/sbin/sendmail -t
  # v7.18: mostra se saiu de verdade (antes dizia "Enviado" mesmo com o e-mail preso na fila)
  echo "Entregue ao Postfix. Conferindo a saída (até 20 s)…"
  local line="" i
  for i in $(seq 1 10); do
    sleep 2
    line=$(grep -F "to=<$to>" /var/log/mail.log 2>/dev/null | grep -E "status=" | tail -n 1)
    [ -n "$line" ] && [ "$(date -d "$(echo "$line" | awk '{print $1}')" +%s 2>/dev/null || echo 0)" -ge $(( $(date +%s) - 30 )) ] && break
    line=""
  done
  if [ -z "$line" ]; then warn "ainda sem resposta — veja: tail -n 20 /var/log/mail.log"
  elif echo "$line" | grep -q "status=sent"; then say "SAIU: $(echo "$line" | grep -oE 'relay=[^,]+'). Veja a caixa de entrada (e o spam)."
  else warn "NÃO SAIU: $(echo "$line" | grep -oE 'relay=[^,]+|status=.*' | tr '\n' ' ')"
       echo "    Serviço de envio sumiu? Rode: sudo bash cluster.sh mail-fix"; fi
}

# v7.18: refaz só a configuração de envio do Postfix (mantém o serviço de envio/relay de /etc/postfix/sasl_passwd)
cmd_mail_fix() {
  load
  [ -f /etc/postfix/main.cf ] || die "rode na VPS do servidor (onde fica o Postfix)"
  mail_setup
  postqueue -f || true
  say "Postfix refeito e fila reenviada. Teste: sudo bash cluster.sh mail-test voce@exemplo.com"
}

# ── v6.11: cópia externa no Cloudflare R2 (criptografada pelo rclone antes de sair da VPS) ─────────────
cmd_backup_r2() {
  local role=""
  [ -x /usr/local/bin/vyron-db-backup ] && role="banco"
  [ -x /usr/local/bin/vyron-app-backup ] && role="${role:+$role e }servidor"
  [ -n "$role" ] || die "esta VPS não tem cópia de segurança (rode antes 'cluster.sh db' no banco ou 'cluster.sh app' no servidor)."
  say "Cópia externa no Cloudflare R2 — VPS do $role"
  # rclone novo (o do Ubuntu às vezes é antigo demais para o R2)
  local v; v=$(rclone version 2>/dev/null | awk 'NR==1{print $2}' | tr -d v || true)
  if [ -z "$v" ] || [ "$(printf '%s\n1.59\n' "$v" | sort -V | head -1)" != "1.59" ]; then
    echo "    instalando o rclone..."; apt-get install -y -qq unzip >/dev/null 2>&1 || true
    curl -fsSL https://rclone.org/install.sh | bash >/dev/null 2>&1 || die "não consegui instalar o rclone."
  fi
  echo "    No painel da Cloudflare: R2 → crie o bucket (ex.: vyron-backup) → Gerenciar tokens da API do R2 → token com"
  echo "    \"Leitura e gravação de objetos\" só nesse bucket. Copie Account ID, Access Key ID e Secret Access Key."
  local acc="${R2_ACCOUNT_ID:-}" key="${R2_ACCESS_KEY_ID:-}" sec="${R2_SECRET_ACCESS_KEY:-}" bucket="${R2_BUCKET:-}" pass="${R2_CRYPT_PASSWORD:-}"
  [ -n "$acc" ] || read -rp "    Account ID: " acc
  [ -n "$key" ] || read -rp "    Access Key ID: " key
  [ -n "$sec" ] || { read -rsp "    Secret Access Key (não aparece ao digitar): " sec; echo; }
  [ -n "$bucket" ] || read -rp "    Nome do bucket [vyron-backup]: " bucket
  bucket="${bucket:-vyron-backup}"
  [[ "$acc" =~ ^[0-9a-f]{32}$ ]] || die "Account ID inválido (são 32 letras/números, no canto do painel do R2)."
  [ -n "$key" ] && [ -n "$sec" ] || die "faltou a chave."
  local new=0
  if [ -z "$pass" ]; then
    read -rsp "    Senha da criptografia (Enter = criar uma nova; na 2ª VPS digite a MESMA da 1ª): " pass; echo
    [ -n "$pass" ] || { pass=$(openssl rand -base64 30 | tr -d '/+=' | cut -c1-32); new=1; }
  fi
  local o1 o2; o1=$(rclone obscure "$pass"); o2=$(rclone obscure "vyron-salt-$pass")
  umask 077
  cat > /etc/vyron-rclone.conf <<RC
# VYRON — gerado pelo cluster.sh backup-r2 (só o root lê)
[vyron-r2]
type = s3
provider = Cloudflare
access_key_id = $key
secret_access_key = $sec
endpoint = https://$acc.r2.cloudflarestorage.com
region = auto
no_check_bucket = true

[vyron-crypt]
type = crypt
remote = vyron-r2:$bucket
password = $o1
password2 = $o2
filename_encryption = standard
directory_name_encryption = true
RC
  umask 022
  chmod 600 /etc/vyron-rclone.conf
  local RC=(rclone --config /etc/vyron-rclone.conf) t; t=$(mktemp)
  echo "teste $(hostname) $(date -u)" > "$t"
  "${RC[@]}" copyto "$t" "vyron-crypt:vyron/.teste-$(hostname)" --quiet || { rm -f "$t"; die "o R2 recusou (confira Account ID, chave, bucket e se o token pode gravar nesse bucket)."; }
  "${RC[@]}" cat "vyron-crypt:vyron/.teste-$(hostname)" >/dev/null 2>&1 || { rm -f "$t"; die "gravou mas não consegui ler de volta — a senha da criptografia é diferente da usada na outra VPS?"; }
  "${RC[@]}" deletefile "vyron-crypt:vyron/.teste-$(hostname)" --quiet || true; rm -f "$t"
  echo "vyron-crypt:vyron" > /etc/vyron-backup-remote; chmod 600 /etc/vyron-backup-remote
  echo "    R2 OK (bucket $bucket, tudo criptografado antes de sair da VPS)."
  if [ "$new" = 1 ]; then
    echo
    echo "    ┌──────────────────────────────────────────────────────────────────────────────┐"
    echo "    │ SENHA DA CRIPTOGRAFIA (guarde FORA das VPS — sem ela as cópias não abrem):   │"
    echo "    │   $pass                             │"
    echo "    │ Na outra VPS, rode backup-r2 e digite esta mesma senha.                      │"
    echo "    └──────────────────────────────────────────────────────────────────────────────┘"
  fi
  say "Mandando a primeira cópia agora"
  [ -x /usr/local/bin/vyron-db-backup ] && { /usr/local/bin/vyron-db-backup && echo "    banco: enviado" || warn "a cópia do banco falhou (journalctl -u vyron-db-backup)"; }
  [ -x /usr/local/bin/vyron-app-backup ] && { /usr/local/bin/vyron-app-backup && echo "    servidor: chaves e anexos enviados" || warn "a cópia do servidor falhou"; }
  echo "    Plano grátis do R2: 10 GB por mês sem pagar (depois US\$ 0,015 por GB). Acompanhe em R2 → bucket → Métricas."
}

# ── v6.11: teste de restauração ─────────────────────────────────────────────────────────────
restore_check() {   # restore_check ARQUIVO.dump ORIGEM
  local f="$1" from="$2" db=vyron_restore_test
  sudo -u postgres dropdb --if-exists "$db" 2>/dev/null || true
  sudo -u postgres createdb "$db"
  sudo -u postgres pg_restore -d "$db" --no-owner --no-privileges "$f" >/tmp/vyron-restore.log 2>&1 || true
  local users msgs
  users=$(sudo -u postgres psql -d "$db" -tAc 'SELECT count(*) FROM "Users"' 2>/dev/null || echo "")
  msgs=$(sudo -u postgres psql -d "$db" -tAc 'SELECT count(*) FROM "Messages"' 2>/dev/null || echo "")
  sudo -u postgres dropdb --if-exists "$db" || true
  if [ -n "$users" ] && [ "$users" -gt 0 ] 2>/dev/null; then
    echo "    $from: OK — $(basename "$f") restaurou ($users contas, ${msgs:-?} mensagens)"; return 0
  fi
  warn "$from: a cópia $(basename "$f") NÃO restaurou direito (veja /tmp/vyron-restore.log)"; return 1
}
# v7.41: restaura a cópia da Supabase num PostgreSQL de teste DESTA VPS (127.0.0.1, ligado só durante o teste) e mede o tempo.
# O banco de verdade (Supabase) não é tocado.
ext_restore_check() {   # ext_restore_check ARQUIVO.dump ORIGEM
  local f="$1" from="$2" db=vyron_restore_test
  local m; m=$(pg_restore -l "$f" 2>/dev/null | sed -n 's/^;[[:space:]]*Dumped from database version: \([0-9]*\).*/\1/p' | head -1) || true
  [ -n "$m" ] || m=17
  local bin; bin=$(pg_tools "$m")
  if [ ! -x "/usr/lib/postgresql/$m/bin/postgres" ]; then
    echo "    instalando um PostgreSQL $m só para o teste (fica desligado fora dele)"
    apt-get install -y -qq "postgresql-$m" >/dev/null 2>&1 || { warn "não consegui instalar o postgresql-$m para o teste"; return 1; }
  fi
  [ -d "/etc/postgresql/$m/main" ] || pg_createcluster "$m" main >/dev/null 2>&1 || true
  echo manual > "/etc/postgresql/$m/main/start.conf" 2>/dev/null || true   # não liga sozinho com a VPS
  sed -i "s/^#\?listen_addresses.*/listen_addresses = 'localhost'/" "/etc/postgresql/$m/main/postgresql.conf" 2>/dev/null || true
  pg_ctlcluster "$m" main start >/dev/null 2>&1 || true
  local port; port=$(pg_lsclusters -h 2>/dev/null | awk -v v="$m" '$1==v && $2=="main" {print $3}') || true
  [ -n "$port" ] || { warn "o PostgreSQL de teste não ligou"; return 1; }
  local P=(sudo -u postgres) t0=$SECONDS
  "${P[@]}" "$bin/dropdb" -p "$port" --if-exists "$db" 2>/dev/null || true
  "${P[@]}" "$bin/createdb" -p "$port" "$db"
  "${P[@]}" "$bin/psql" -p "$port" -d "$db" -qXc "CREATE EXTENSION IF NOT EXISTS pg_trgm" >/dev/null 2>&1 || true
  # a pasta das cópias é só do root: o arquivo entra pela entrada padrão (o usuário postgres não precisa enxergar a pasta)
  "${P[@]}" "$bin/pg_restore" -p "$port" -d "$db" --no-owner --no-privileges < "$f" >/tmp/vyron-restore.log 2>&1 || true
  local users msgs secs=$((SECONDS - t0))
  users=$("${P[@]}" "$bin/psql" -p "$port" -d "$db" -tAc 'SELECT count(*) FROM "Users"' 2>/dev/null || echo "")
  msgs=$("${P[@]}" "$bin/psql" -p "$port" -d "$db" -tAc 'SELECT count(*) FROM "Messages"' 2>/dev/null || echo "")
  "${P[@]}" "$bin/dropdb" -p "$port" --if-exists "$db" 2>/dev/null || true
  pg_ctlcluster "$m" main stop >/dev/null 2>&1 || true
  if [ -n "$users" ] && [ "$users" -gt 0 ] 2>/dev/null; then
    echo "    $from: OK — $(basename "$f") restaurou em ${secs}s ($users contas, ${msgs:-?} mensagens)"; return 0
  fi
  warn "$from: a cópia $(basename "$f") NÃO restaurou direito (veja /tmp/vyron-restore.log)"; return 1
}

cmd_backup_test() {
  local remote=0 quiet=0 ok=1
  for a in "$@"; do case "$a" in --remote) remote=1;; --quiet) quiet=1;; esac; done
  local RC=(rclone); [ -f /etc/vyron-rclone.conf ] && RC=(rclone --config /etc/vyron-rclone.conf)
  local R=""; [ -s /etc/vyron-backup-remote ] && R="$(cat /etc/vyron-backup-remote)"
  if [ -x /usr/local/bin/vyron-db-backup ]; then
    [ "$quiet" = 1 ] || say "Banco: restaurando a última cópia num banco de teste (o banco de verdade não é tocado)"
    local f; f=$(ls -t /var/backups/vyron/vyron-*.dump 2>/dev/null | head -1 || true)
    if [ -z "$f" ]; then warn "nenhuma cópia local ainda (rode: sudo /usr/local/bin/vyron-db-backup)"; ok=0
    else restore_check "$f" "cópia local" || ok=0; fi
    if [ "$remote" = 1 ]; then
      [ -n "$R" ] || die "sem cópia externa configurada (sudo bash cluster.sh backup-r2)."
      local last; last=$("${RC[@]}" lsf --files-only "$R/db" 2>/dev/null | sort | tail -1)
      if [ -z "$last" ]; then warn "nenhuma cópia no R2 ainda"; ok=0
      else
        local tmp; tmp=$(mktemp -d); chmod 755 "$tmp"
        "${RC[@]}" copy "$R/db/$last" "$tmp" --quiet && chmod 644 "$tmp/$last" && restore_check "$tmp/$last" "cópia do R2" || ok=0
        rm -rf "$tmp"
      fi
    fi
    [ "$ok" = 1 ] && date -u +%Y-%m-%d > /var/backups/vyron/last-restore-test
  fi
  # v7.41: banco na Supabase — a cópia diária é feita aqui (vyron-db-backup-ext); antes ela só era LISTADA, nunca restaurada
  if [ -x /usr/local/bin/vyron-db-backup-ext ]; then
    [ "$quiet" = 1 ] || say "Banco (Supabase): restaurando a última cópia num banco de teste desta VPS (a Supabase não é tocada)"
    local fe; fe=$(ls -t /var/backups/vyron/vyron-ext-*.dump 2>/dev/null | head -1 || true)
    local eok=1
    if [ -z "$fe" ]; then warn "nenhuma cópia da Supabase ainda (rode: sudo /usr/local/bin/vyron-db-backup-ext)"; eok=0
    else ext_restore_check "$fe" "cópia local da Supabase" || eok=0; fi
    if [ "$remote" = 1 ] && [ -n "$R" ]; then
      local laste; laste=$("${RC[@]}" lsf --files-only "$R/db" 2>/dev/null | grep '^vyron-ext-' | sort | tail -1) || true
      if [ -z "$laste" ]; then warn "nenhuma cópia da Supabase no R2 ainda"; eok=0
      else
        local tmpe; tmpe=$(mktemp -d); chmod 755 "$tmpe"
        "${RC[@]}" copy "$R/db/$laste" "$tmpe" --quiet && ext_restore_check "$tmpe/$laste" "cópia da Supabase no R2" || eok=0
        rm -rf "$tmpe"
      fi
    fi
    if [ "$eok" = 1 ]; then mkdir -p /var/backups/vyron; date -u +%Y-%m-%d > /var/backups/vyron/last-restore-test
      # atualiza a situação que o painel lê (sem esperar a próxima cópia)
      S=/opt/vyron/Data/db-backup-status.txt; [ -f "$S" ] && sed -i -E "s/ test=[^ ]*//; s/\$/ test=$(date -u +%Y-%m-%d)/" "$S"
    else ok=0; fi
  fi
  if [ -x /usr/local/bin/vyron-app-backup ]; then
    [ "$quiet" = 1 ] || say "Servidor: conferindo a última cópia das chaves"
    local t; t=$(ls -t /var/backups/vyron-app/vyron-app-*.tgz 2>/dev/null | head -1 || true)
    # v7.41: grep -c lê tudo (com "grep -q" + pipefail o tar levava SIGPIPE e a cópia boa parecia "estragada")
    if [ -n "$t" ] && [ "$(tar -tzf "$t" 2>/dev/null | grep -c 'Data/' || true)" -gt 0 ] 2>/dev/null; then echo "    cópia local OK ($(basename "$t"))"; else warn "cópia local das chaves ausente ou estragada"; ok=0; fi
    if [ -n "$R" ]; then
      echo "    no R2: $("${RC[@]}" lsf --files-only "$R/app" 2>/dev/null | wc -l) cópias das chaves; anexos: $("${RC[@]}" size "$R/uploads" 2>/dev/null | tr '\n' ' ')"
    else echo "    sem cópia externa (sudo bash cluster.sh backup-r2)"; fi
  fi
  [ "$ok" = 1 ] && { [ "$quiet" = 1 ] || say "Teste concluído: tudo certo."; } || { warn "o teste encontrou problema."; exit 1; }
}

# ── v6.18: protocolo do túnel da Cloudflare (http2 = TCP, quic = UDP, auto = tenta QUIC e cai para http2) ──
tunnel_protocol() {
  local p="${1:-http2}"
  case "$p" in http2|quic|auto) ;; *) warn "protocolo inválido: $p (use http2, quic ou auto)"; return 1;; esac
  systemctl list-unit-files cloudflared.service >/dev/null 2>&1 || { echo "    túnel ainda não instalado (protocolo fica para depois)"; return 0; }
  local d=/etc/systemd/system/cloudflared.service.d f; f="$d/vyron-protocol.conf"
  mkdir -p "$d"
  local want="[Service]
Environment=TUNNEL_TRANSPORT_PROTOCOL=$p"
  if [ "$(cat "$f" 2>/dev/null)" = "$want" ]; then echo "    túnel da Cloudflare: protocolo $p (já estava)"; return 0; fi
  printf '%s\n' "$want" > "$f"
  systemctl daemon-reload
  if systemctl is-active --quiet cloudflared; then systemctl restart cloudflared; fi
  echo "    túnel da Cloudflare: protocolo $p (reiniciado)"
}
cmd_tunnel() { say "[servidor] Protocolo do túnel da Cloudflare"; tunnel_protocol "${1:-http2}"; sleep 3; systemctl is-active --quiet cloudflared && echo "    túnel no ar" || warn "o túnel não voltou: journalctl -u cloudflared -n 30"; }

# ── v6.18: consultas que mais gastam tempo do banco (na VPS do BANCO) ──
cmd_slow_queries() {
  command -v psql >/dev/null 2>&1 || { warn "rode na VPS do BANCO"; exit 1; }
  if ! sudo -u postgres psql -d vyron -tAc "SELECT 1 FROM pg_extension WHERE extname='pg_stat_statements'" 2>/dev/null | grep -q 1 \
     || ! sudo -u postgres psql -d vyron -tAc "SELECT count(*) FROM pg_stat_statements" >/dev/null 2>&1; then
    warn "a estatística das consultas ainda não está ligada. Rode: sudo bash cluster.sh db   (o banco reinicia em ~2 s uma vez)"; exit 1
  fi
  if [ "${1:-}" = "--reset" ]; then sudo -u postgres psql -d vyron -qc "SELECT pg_stat_statements_reset();" >/dev/null; echo "    estatística zerada (meça de novo depois de um tempo de uso)"; return 0; fi
  say "[banco] As 15 consultas que mais gastaram tempo (desde $(sudo -u postgres psql -d vyron -tAc "SELECT coalesce(to_char(stats_reset,'DD/MM HH24:MI'),'o início') FROM pg_stat_statements_info" 2>/dev/null || echo 'o início'))"
  sudo -u postgres psql -d vyron -P pager=off -c "
    SELECT round(total_exec_time::numeric/1000, 1) AS total_s, calls AS vezes, round(mean_exec_time::numeric, 2) AS media_ms,
           round(max_exec_time::numeric, 1) AS pior_ms, rows AS linhas, left(regexp_replace(query, '\s+', ' ', 'g'), 110) AS consulta
      FROM pg_stat_statements WHERE dbid = (SELECT oid FROM pg_database WHERE datname = 'vyron')
     ORDER BY total_exec_time DESC LIMIT 15;"
  echo "    media_ms alta com muitas 'vezes' = vale otimizar. Zerar e medir de novo: sudo bash cluster.sh slow-queries --reset"
}

cmd_status() {
  echo "Papel: $(cat /etc/vyron-role 2>/dev/null || echo '(banco ou mídia)')"
  [ -s "$EXT_DB" ] && echo "Banco: Supabase ($(ext_host)) — detalhes: cluster.sh db-status"
  wg show 2>/dev/null | sed 's/^/    /' || true
  for s in vyron postgresql livekit coturn caddy cloudflared postfix opendkim fail2ban wg-quick@wg0; do
    systemctl list-unit-files "$s.service" >/dev/null 2>&1 && printf "    %-16s %s\n" "$s" "$(systemctl is-active "$s" 2>/dev/null)"
  done
  ufw status | sed 's/^/    /'
}

# ── v6.99: banco na Supabase (gerenciado) e a volta para o banco próprio ─────────────────────────────────────
EXT_DB=/etc/vyron-db-external          # conexão do banco de fora (só root lê); existe = o VYRON usa a Supabase
OWN_DB_CS_FN() { echo "Host=$WG.2;Port=5432;Database=vyron;Username=vyron;Password=$DB_PASS;SSL Mode=Prefer;Timeout=10;Maximum Pool Size=60"; }
ext_field() { sed -n "s/.*$1=\([^;]*\).*/\1/p" "$EXT_DB" 2>/dev/null | head -1; }
ext_host() { ext_field Host; }
ext_port() { local p; p=$(ext_field Port); echo "${p:-5432}"; }

need_app_role() {
  [ "$(cat /etc/vyron-role 2>/dev/null)" = app ] || die "rode na VPS do SERVIDOR (onde o VYRON roda)."
  [ -x /opt/vyron/VYRON.Server ] || die "o VYRON não está instalado em /opt/vyron."
}

# ferramentas do PostgreSQL da versão pedida (repositório oficial do PostgreSQL para versões mais novas que a do Ubuntu)
pg_tools() {   # pg_tools MAJOR → imprime a pasta bin
  local m="$1" d="/usr/lib/postgresql/$1/bin"
  if [ ! -x "$d/pg_dump" ]; then
    apt-get install -y -qq "postgresql-client-$m" >/dev/null 2>&1 || {
      apt-get install -y -qq postgresql-common >/dev/null 2>&1 || true
      [ -x /usr/share/postgresql-common/pgdg/apt.postgresql.org.sh ] && /usr/share/postgresql-common/pgdg/apt.postgresql.org.sh -y >/dev/null 2>&1 || true
      apt-get update -qq >/dev/null 2>&1 || true
      apt-get install -y -qq "postgresql-client-$m" >/dev/null 2>&1 || die "não consegui instalar o postgresql-client-$m."
    }
  fi
  echo "$d"
}

# endereço postgresql:// → conexão do .NET (Npgsql), com SSL obrigatório
uri_to_npgsql() {   # uri_to_npgsql URI POOL
  python3 - "$1" "$2" <<'PY'
import sys, urllib.parse as u
p = u.urlsplit(sys.argv[1]); pool = sys.argv[2]
if p.scheme not in ("postgres", "postgresql") or not p.hostname or not p.username: sys.exit("endereço inválido")
# o /etc/vyron.env é lido pelo systemd: nada de aspas, ponto e vírgula, espaço, $ ou \ (use senha só com letras e números)
def esc(v):
    if any(c in v for c in ';"\'\\$` \t'): sys.exit("a senha (ou o usuário) tem caractere especial (; \" ' \\ $ ` ou espaço). No painel da Supabase › Database › Settings, troque a senha por uma só com letras e números e use o endereço novo.")
    return v
print(";".join([f"Host={p.hostname}", f"Port={p.port or 5432}", f"Database={esc(u.unquote(p.path.lstrip('/')) or 'postgres')}",
                f"Username={esc(u.unquote(p.username))}", f"Password={esc(u.unquote(p.password or ''))}",
                "SSL Mode=Require", "Timeout=10", f"Maximum Pool Size={pool}", "Keepalive=15"]))
PY
}
with_ssl() { case "$1" in *sslmode=*) echo "$1";; *\?*) echo "$1&sslmode=require";; *) echo "$1?sslmode=require";; esac; }
own_uri() { echo "postgresql://vyron:$(python3 -c 'import sys,urllib.parse as u;print(u.quote(sys.argv[1],safe=""))' "$DB_PASS")@$WG.2:5432/vyron?sslmode=prefer"; }

wait_vyron() {   # espera o VYRON responder (401 = no ar e falando com o banco)
  local code="" i
  for i in $(seq 1 40); do sleep 2; code=$(curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:5080/api/servers || true); [ "$code" = "401" ] && return 0; done
  return 1
}

# cópia diária do banco de fora, feita aqui (situação em Data/db-backup-status.txt — o painel lê e avisa)
ext_backup_install() {
  local uri; uri=$(cat /etc/vyron-db-external.uri 2>/dev/null) || { warn "sem o endereço do banco de fora para a cópia."; return 0; }
  command -v psql >/dev/null || apt-get install -y -qq postgresql-client >/dev/null 2>&1 || true
  # v7.41: sem "|| true" o set -e encerrava o script calado quando o psql falhava
  local m; m=$(psql "$uri" -XtAqc "SHOW server_version_num" 2>/tmp/vyron-psql.err | awk '{print int($1/10000)}') || true
  [ -n "$m" ] && [ "$m" -gt 0 ] || { warn "não conectei no banco de fora para preparar a cópia: $(head -c 300 /tmp/vyron-psql.err 2>/dev/null)"; return 1; }
  local bin; bin=$(pg_tools "$m"); [ -x "$bin/pg_dump" ] || { warn "faltam as ferramentas do PostgreSQL $m."; return 0; }
  mkdir -p /var/backups/vyron && chmod 700 /var/backups/vyron
  cat > /usr/local/bin/vyron-db-backup-ext <<BK
#!/usr/bin/env bash
# VYRON v6.99 — cópia do banco de fora (Supabase), feita na VPS do servidor
set -uo pipefail
D=/var/backups/vyron; F="\$D/vyron-ext-\$(date +%Y%m%d-%H%M).dump"; S=/opt/vyron/Data/db-backup-status.txt
U="\$(cat /etc/vyron-db-external.uri)"
LOCAL=ok; REMOTE=off
if ! $bin/pg_dump "\$U" -Fc -Z 6 -n public --no-owner --no-acl -f "\$F.tmp"; then rm -f "\$F.tmp"; LOCAL=fail
else mv "\$F.tmp" "\$F"; $bin/pg_restore -l "\$F" >/dev/null 2>&1 || LOCAL=fail; fi
find "\$D" -name 'vyron-ext-*.dump' -mtime +14 -delete
RC=(rclone); [ -f /etc/vyron-rclone.conf ] && RC=(rclone --config /etc/vyron-rclone.conf)
if [ "\$LOCAL" = ok ] && [ -s /etc/vyron-backup-remote ] && command -v rclone >/dev/null; then
  R="\$(cat /etc/vyron-backup-remote)"
  if "\${RC[@]}" copy "\$F" "\$R/db" --quiet; then REMOTE=ok; "\${RC[@]}" delete --min-age 30d "\$R/db" --quiet || true; else REMOTE=fail; fi
fi
T=\$(cat "\$D/last-restore-test" 2>/dev/null || echo never)   # v7.41: o painel mostra quando a restauração foi testada
echo "vyron-backup \$(date -u +%Y-%m-%dT%H:%M:%SZ) local=\$LOCAL remote=\$REMOTE size=\$(stat -c%s "\$F" 2>/dev/null || echo 0) test=\$T" > "\$S"
chown vyron:vyron "\$S" 2>/dev/null || true
[ "\$LOCAL" = ok ] && [ "\$REMOTE" != fail ]
BK
  chmod 750 /usr/local/bin/vyron-db-backup-ext
  cat > /etc/systemd/system/vyron-db-backup-ext.service <<'U'
[Unit]
Description=VYRON - copia do banco de fora (Supabase)
[Service]
Type=oneshot
ExecStart=/usr/local/bin/vyron-db-backup-ext
U
  cat > /etc/systemd/system/vyron-db-backup-ext.timer <<'U'
[Unit]
Description=VYRON - copia diaria do banco de fora
[Timer]
OnCalendar=*-*-* 03:30:00
RandomizedDelaySec=10m
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload; systemctl enable --now vyron-db-backup-ext.timer >/dev/null
  # v7.41: teste de restauração mensal também da cópia da Supabase (num PostgreSQL de teste nesta VPS, ligado só durante o teste)
  install -m 750 "$HERE/cluster.sh" /usr/local/bin/vyron-cluster
  cat > /etc/systemd/system/vyron-restore-test.service <<'U'
[Unit]
Description=VYRON - teste de restauracao da copia do banco
[Service]
Type=oneshot
ExecStart=/usr/local/bin/vyron-cluster backup-test --quiet
U
  cat > /etc/systemd/system/vyron-restore-test.timer <<'U'
[Unit]
Description=VYRON - teste mensal de restauracao
[Timer]
OnCalendar=*-*-05 04:30:00
RandomizedDelaySec=30m
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload; systemctl enable --now vyron-restore-test.timer >/dev/null
  /usr/local/bin/vyron-db-backup-ext && echo "    cópia do banco (Supabase) feita agora: $(ls -t /var/backups/vyron/vyron-ext-*.dump | head -1)" || warn "a primeira cópia do banco de fora falhou (rode: sudo /usr/local/bin/vyron-db-backup-ext)"
}

# troca a conexão do VYRON e liga; se não subir, volta para a conexão anterior
switch_db() {   # switch_db CONEXAO_NOVA DESCRICAO
  local ENVF=/etc/vyron.env old; old=$(sed -n 's/^ConnectionStrings__Default=//p' $ENVF)
  set_env $ENVF Database__Provider postgres
  set_env $ENVF ConnectionStrings__Default "$1"
  systemctl start vyron
  if wait_vyron; then say "VYRON ligado no $2."; return 0; fi
  warn "o VYRON não respondeu no $2 — voltando para a conexão anterior (journalctl -u vyron -n 60 --no-pager)"
  systemctl stop vyron; set_env $ENVF ConnectionStrings__Default "$old"; systemctl start vyron
  return 1
}

# ── v7.41: o VYRON entra na Supabase com um usuário SÓ DELE (vyron_app), não com o "postgres" (que manda em tudo) ──
# O vyron_app é dono só das tabelas do VYRON, não cria usuários nem bancos e tem limite de 15 s por consulta. O "postgres"
# continua só para as cópias de segurança e a manutenção (/etc/vyron-db-external.uri, só o root lê).
cmd_db_role() {
  load; need_app_role
  [ -s "$EXT_DB" ] || die "o VYRON usa o banco próprio — lá ele já entra com o usuário 'vyron', só dele."
  local uri; uri=$(cat /etc/vyron-db-external.uri 2>/dev/null) || true
  [ -n "$uri" ] || die "falta /etc/vyron-db-external.uri (o endereço de administrador da Supabase)."
  command -v psql >/dev/null || apt-get install -y -qq postgresql-client >/dev/null 2>&1 || true
  # v7.41: lido "na mão" (a senha pode ter # ? / : que confundem a leitura padrão de endereços); a senha não é usada aqui
  local info; info=$(python3 - "$uri" <<'PY'
import re, sys, urllib.parse as u
m = re.match(r"^postgres(?:ql)?://([^:@/]+)(?::.*)?@([^@/:?#]+)(?::(\d+))?(?:/([^?#]*))?", sys.argv[1], re.S)
if not m: sys.exit(1)
user = u.unquote(m.group(1)); ref = user.split(".", 1)[1] if "." in user else ""
print(m.group(2), m.group(3) or 5432, u.unquote(m.group(4) or "") or "postgres", ref, user.split(".", 1)[0])
PY
) || die "não entendi o endereço de administrador."
  local host port dbn ref adm; read -r host port dbn ref adm <<<"$info"
  [ "$adm" = vyron_app ] && die "o endereço de administrador já é o do vyron_app — coloque o do 'postgres' em /etc/vyron-db-external.uri."
  local pass; pass=$(openssl rand -hex 24)
  # v7.41: rodar de novo não troca a senha que o VYRON já usa (antes trocava e o VYRON ficava com a antiga)
  if [ "$(ext_field Username | cut -d. -f1)" = vyron_app ] && [ -n "$(ext_field Password)" ]; then pass=$(ext_field Password); echo "    o VYRON já entra como vyron_app — mantendo a senha atual"; fi
  local login="vyron_app"; [ -n "$ref" ] && login="vyron_app.$ref"   # no pooler da Supabase o usuário leva o código do projeto
  say "Criando/atualizando o usuário vyron_app na Supabase"
  psql "$uri" -X -v ON_ERROR_STOP=1 -q <<SQL || die "não consegui criar o usuário (veja a mensagem acima). Nada mudou no VYRON."
DO \$vy\$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'vyron_app') THEN
    CREATE ROLE vyron_app LOGIN PASSWORD '$pass' NOCREATEDB NOCREATEROLE;   -- sem superusuário, réplica nem passar por cima do RLS (padrão)
  ELSE
    ALTER ROLE vyron_app LOGIN PASSWORD '$pass' NOCREATEDB NOCREATEROLE;
  END IF;
END \$vy\$;
ALTER ROLE vyron_app SET statement_timeout = '15s';
ALTER ROLE vyron_app SET idle_in_transaction_session_timeout = '60s';
ALTER ROLE vyron_app SET search_path = public, extensions;
GRANT CONNECT ON DATABASE "$dbn" TO vyron_app;
GRANT USAGE, CREATE ON SCHEMA public TO vyron_app;
GRANT vyron_app TO CURRENT_USER;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
DO \$vy\$ DECLARE r record; BEGIN
  FOR r IN SELECT c.relname, c.relkind FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
           WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm') AND pg_get_userbyid(c.relowner) <> 'vyron_app'
             AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = c.oid AND d.deptype = 'e') LOOP
    EXECUTE format('ALTER %s public.%I OWNER TO vyron_app', CASE WHEN r.relkind = 'v' THEN 'VIEW' WHEN r.relkind = 'm' THEN 'MATERIALIZED VIEW' ELSE 'TABLE' END, r.relname);
  END LOOP;
  FOR r IN SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
           WHERE n.nspname = 'public' AND c.relkind = 'S' AND pg_get_userbyid(c.relowner) <> 'vyron_app'
             AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = c.oid AND d.deptype IN ('a', 'i', 'e')) LOOP
    EXECUTE format('ALTER SEQUENCE public.%I OWNER TO vyron_app', r.relname);
  END LOOP;
END \$vy\$;
SQL
  local newuri="postgresql://$login:$pass@$host:$port/$dbn?sslmode=require"
  say "Testando a entrada com o usuário novo"
  # o pooler da Supabase pode levar alguns segundos para aceitar uma senha nova
  local who="" i
  for i in 1 2 3 4 5 6; do
    who=$(psql "$newuri" -XtAqc "SELECT current_user || ' ' || current_setting('statement_timeout') || ' ' || (SELECT count(*) FROM \"Users\")" 2>&1) && break
    who="FALHOU: $who"; sleep 5
  done
  case "$who" in FALHOU:*) die "o vyron_app não conseguiu entrar/ler (${who#FALHOU: }). O VYRON continua como estava.";; esac
  echo "    entrou como: $who (usuário, limite por consulta, contas)"
  local pool; pool=$(sed -n 's/^Database__MaxPool=//p' /etc/vyron.env); pool=${pool:-10}
  local cs; cs=$(uri_to_npgsql "$newuri" "$pool") || die "não montei a conexão nova."
  say "Trocando a conexão do VYRON (alguns segundos fora do ar)"
  systemctl stop vyron
  if switch_db "$cs" "banco da Supabase com o usuário vyron_app"; then
    install -m 600 /dev/null "$EXT_DB"; printf '%s\n' "$cs" > "$EXT_DB"
    cat <<TXT

Pronto: o VYRON entra como vyron_app. A senha nova (só letras e números) está só em /etc/vyron.env e $EXT_DB (root).
Agora troque a senha do "postgres" no painel da Supabase (Database › Settings › Reset database password) — a antiga foi
exposta — e grave o endereço novo de administrador (usado só nas cópias de segurança):
  sudo bash cluster.sh supabase-admin 'postgresql://postgres.$ref:SENHA_NOVA@$host:$port/$dbn'
TXT
  else die "voltei para a conexão anterior — nada mudou. Veja: journalctl -u vyron -n 60 --no-pager"; fi
}

# v7.41: troca só o endereço de administrador (cópias de segurança e manutenção) — depois de trocar a senha do "postgres"
cmd_supabase_admin() {
  load; need_app_role
  local uri="${1:-}"
  [[ "$uri" =~ ^postgres(ql)?:// ]] || die "uso: cluster.sh supabase-admin 'postgresql://postgres.REF:SENHA@HOST:5432/postgres'"
  [[ "$uri" =~ :6543(/|$|\?) ]] && die "use o Session pooler (porta 5432)."
  local dst; dst=$(with_ssl "$uri")
  psql "$dst" -XtAqc "SELECT 1" >/dev/null || die "não conectei com esse endereço (senha certa? projeto ligado?)."
  install -m 600 /dev/null /etc/vyron-db-external.uri; printf '%s\n' "$dst" > /etc/vyron-db-external.uri
  echo "    endereço de administrador trocado; testando a cópia de segurança agora"
  /usr/local/bin/vyron-db-backup-ext && echo "    cópia OK" || warn "a cópia falhou (sudo /usr/local/bin/vyron-db-backup-ext)"
}

# v7.41: instala (ou atualiza) só a cópia diária da Supabase e o teste mensal de restauração, sem mexer no resto
cmd_supabase_backup() {
  load; need_app_role
  [ -s "$EXT_DB" ] || die "o VYRON usa o banco próprio (a cópia é feita na VPS do banco)."
  say "Cópia diária da Supabase + teste mensal de restauração"
  ext_backup_install || die "a cópia não foi instalada (veja o aviso acima)."
  say "Testando a restauração agora"
  cmd_backup_test
}

cmd_supabase() {
  load; need_app_role
  local uri="" pool=10 a
  for a in "$@"; do case "$a" in --pool=*) pool="${a#--pool=}";; postgres://*|postgresql://*) uri="$a";; *) die "opção desconhecida: $a";; esac; done
  [ -n "$uri" ] || die "falta o endereço: cluster.sh supabase 'postgresql://postgres.REF:SENHA@aws-0-...pooler.supabase.com:5432/postgres'"
  [[ "$pool" =~ ^[0-9]+$ ]] && [ "$pool" -ge 2 ] && [ "$pool" -le 200 ] || die "--pool precisa ser um número de 2 a 200."
  [[ "$uri" =~ :6543(/|$|\?) ]] && die "esse é o pooler em modo TRANSAÇÃO (6543). Use o 'Session pooler' (porta 5432)."
  [ -s "$EXT_DB" ] && die "o VYRON já usa um banco de fora ($(ext_host)). Para trocar: cluster.sh supabase-off primeiro."
  [ -n "${DB_PASS:-}" ] || die "não achei a senha do banco próprio (DB_PASS) em $CONF."
  [ -x "$HERE/db-move.sh" ] || [ -f "$HERE/db-move.sh" ] || die "copie também o db-move.sh para $HERE (junto do cluster.sh)."
  command -v psql >/dev/null || apt-get install -y -qq postgresql-client >/dev/null 2>&1 || true
  command -v python3 >/dev/null || apt-get install -y -qq python3 >/dev/null
  local dst; dst=$(with_ssl "$uri")
  say "Conferindo a Supabase"
  local dm; dm=$(psql "$dst" -XtAqc "SHOW server_version_num" | awk '{print int($1/10000)}') || die "não conectei na Supabase. Confira o endereço (Session pooler), a senha e se o projeto está ligado."
  local sm; sm=$(psql "$(own_uri)" -XtAqc "SHOW server_version_num" | awk '{print int($1/10000)}') || die "não conectei no banco próprio ($WG.2)."
  echo "    banco próprio: PostgreSQL $sm • Supabase: PostgreSQL $dm"
  local bin; bin=$(pg_tools "$dm"); [ -x "$bin/pg_dump" ] || die "faltam as ferramentas do PostgreSQL $dm."
  local cs; cs=$(uri_to_npgsql "$uri" "$pool") || die "não entendi o endereço."
  say "Parando o VYRON (alguns minutos fora do ar) e copiando os dados"
  systemctl stop vyron
  if ! bash "$HERE/db-move.sh" "$(own_uri)" "$dst" --pgbin "$bin"; then
    systemctl start vyron; die "a cópia falhou — o VYRON voltou no banco próprio, nada mudou."
  fi
  install -m 600 /dev/null "$EXT_DB"; printf '%s\n' "$cs" > "$EXT_DB"
  install -m 600 /dev/null /etc/vyron-db-external.uri; printf '%s\n' "$dst" > /etc/vyron-db-external.uri
  set_env /etc/vyron.env Database__MaxPool "$pool"
  if ! switch_db "$cs" "banco da Supabase"; then
    rm -f "$EXT_DB" /etc/vyron-db-external.uri
    die "voltei para o banco próprio (nada se perdeu). Mande o journalctl para conferir."
  fi
  date -Iseconds > /opt/vyron/Data/db-moved-to-supabase; chown vyron:vyron /opt/vyron/Data/db-moved-to-supabase
  say "Cópia de segurança do banco agora nesta VPS"
  ext_backup_install || true
  cat <<TXT

Pronto: o VYRON está usando a Supabase ($(ext_host)).
  • No painel da Supabase: Integrations › Data API → DESLIGUE (o VYRON não usa; as tabelas já estão fechadas para ela).
  • O banco próprio ficou como estava (parado no tempo). Deixe a VPS do banco ligada uns dias; depois pode desligar.
  • Voltar SEM os dados novos: cluster.sh supabase-off   •   voltar COM os dados: cluster.sh db-back
TXT
}

cmd_supabase_off() {
  load; need_app_role
  [ "${DB_RETIRED:-0}" = 1 ] && die "a VPS do banco próprio virou VPS de voz (db-retire) — não há mais banco próprio para voltar. A cópia final ficou nela em /root/vyron-banco-final-*.dump."
  [ -s "$EXT_DB" ] || die "o VYRON já está no banco próprio."
  warn "isto volta para o banco próprio COMO ESTAVA quando foi para a Supabase — mensagens e contas de depois NÃO voltam.
Para voltar com tudo: cluster.sh db-back. Continuar? (digite SIM)"
  local r; read -r r; [ "$r" = "SIM" ] || die "cancelado."
  systemctl stop vyron
  switch_db "$(OWN_DB_CS_FN)" "banco próprio" || die "não voltou — o VYRON ficou na conexão anterior."
  rm -f "$EXT_DB"; sed -i '/^Database__MaxPool=/d' /etc/vyron.env; systemctl disable --now vyron-db-backup-ext.timer >/dev/null 2>&1 || true
  echo "    (o endereço da Supabase ficou em /etc/vyron-db-external.uri para consulta)"
}

cmd_db_back() {
  load; need_app_role
  [ "${DB_RETIRED:-0}" = 1 ] && die "a VPS do banco próprio virou VPS de voz (db-retire) — não há mais banco próprio."
  [ -s "$EXT_DB" ] || die "o VYRON já está no banco próprio."
  local src; src=$(cat /etc/vyron-db-external.uri) || die "não achei o endereço da Supabase."
  local dm; dm=$(psql "$src" -XtAqc "SHOW server_version_num" | awk '{print int($1/10000)}') || die "não conectei na Supabase."
  local om; om=$(psql "$(own_uri)" -XtAqc "SHOW server_version_num" | awk '{print int($1/10000)}') || die "não conectei no banco próprio ($WG.2) — ligue a VPS do banco e rode 'cluster.sh db' nela."
  [ "$om" -ge "$dm" ] || die "o banco próprio (PostgreSQL $om) é mais velho que a Supabase ($dm). Atualize o PostgreSQL da VPS do banco antes."
  warn "isto APAGA as tabelas antigas do banco próprio e copia tudo da Supabase para ele (uma cópia do banco próprio é guardada antes). Continuar? (digite SIM)"
  local r; read -r r; [ "$r" = "SIM" ] || die "cancelado."
  local bin; bin=$(pg_tools "$dm"); [ -x "$bin/pg_dump" ] || die "faltam as ferramentas do PostgreSQL $dm."
  mkdir -p /var/backups/vyron && chmod 700 /var/backups/vyron
  local keep="/var/backups/vyron/proprio-antes-da-volta-$(date +%Y%m%d-%H%M).dump"
  "$bin/pg_dump" "$(own_uri)" -Fc -Z 6 -f "$keep" || die "não consegui guardar a cópia do banco próprio antes."
  echo "    cópia do banco próprio antigo: $keep"
  systemctl stop vyron
  if ! bash "$HERE/db-move.sh" "$src" "$(own_uri)" --wipe-dest --pgbin "$bin"; then systemctl start vyron; die "a cópia falhou — o VYRON continua na Supabase."; fi
  if switch_db "$(OWN_DB_CS_FN)" "banco próprio"; then
    rm -f "$EXT_DB"; sed -i '/^Database__MaxPool=/d' /etc/vyron.env; systemctl disable --now vyron-db-backup-ext.timer >/dev/null 2>&1 || true
    say "Pronto: de volta ao banco próprio, com os dados de agora. (A Supabase ficou como estava; pode pausar o projeto lá.)"
  else die "não ligou no banco próprio — o VYRON continua na Supabase."; fi
}

# ── v7.14: a VPS do banco antigo ainda é usada? (rode na VPS do SERVIDOR) ─────────────────────
cmd_db_check() {
  load; need_app_role
  local ok=1
  say "Onde o VYRON está ligado"
  local cs; cs=$(grep -E '^ConnectionStrings__Default=' /etc/vyron.env 2>/dev/null | head -1)
  local host; host=$(echo "$cs" | grep -oiE '(Host|Server)=[^;]+' | head -1 | cut -d= -f2)
  if [ -s "$EXT_DB" ] && [ -n "$host" ] && [ "$host" != "$WG.2" ] && [ "$host" != "${DB_IP:-x}" ]; then echo "    ✓ conexão do VYRON aponta para a Supabase ($host)"
  else warn "a conexão do VYRON ainda aponta para o banco próprio ($host)"; ok=0; fi
  say "Conexões abertas desta VPS para a VPS do banco (porta 5432)"
  local c; c=$(ss -Htn state established "( dport = :5432 )" 2>/dev/null | grep -cE "($WG\.2|${DB_IP:-x}):5432" || true)
  if [ "${c:-0}" = 0 ]; then echo "    ✓ nenhuma"; else warn "$c conexão(ões) abertas para a VPS do banco — alguma coisa ainda usa o banco antigo"; ok=0; fi
  if [ "${DB_RETIRED:-0}" = 1 ]; then echo "    (a VPS do banco já foi aposentada — db-retire)"; [ "$ok" = 1 ] && say "Pode usar a VPS do banco como voz." ; return; fi
  say "Quem está ligado no banco antigo (lá dentro)"
  local who; who=$(psql "$(own_uri)" -XtAqc "SELECT count(*) FROM pg_stat_activity WHERE datname='vyron' AND pid<>pg_backend_pid()" 2>/dev/null || echo "?")
  if [ "$who" = "?" ]; then echo "    (não conectei no banco antigo — se ele já está desligado, ótimo)"
  elif [ "$who" = 0 ]; then echo "    ✓ ninguém (só esta conferência)"; else warn "$who conexão(ões) no banco antigo"; ok=0; fi
  say "A última mensagem gravada em cada banco"
  local q="SELECT coalesce(to_char(max(\"CreatedAt\"),'DD/MM/YYYY HH24:MI'),'—') FROM \"Messages\""
  local old new; old=$(psql "$(own_uri)" -XtAqc "$q" 2>/dev/null || echo "?"); new=$(psql "$(cat /etc/vyron-db-external.uri 2>/dev/null)" -XtAqc "$q" 2>/dev/null || echo "?")
  echo "    banco antigo: $old (UTC)    •    Supabase: $new (UTC)"
  echo "    (se o banco antigo parou numa data antiga e a Supabase está em dia, o VYRON só grava na Supabase)"
  if [ "$ok" = 1 ]; then say "Tudo indica que a VPS do banco NÃO é mais usada. Próximo passo, NELA: sudo bash /root/cluster.sh db-retire"
  else warn "ainda há sinal de uso do banco antigo — veja os avisos acima antes de aposentar a VPS."; fi
}

# ── v7.14: aposenta o banco antigo (rode na VPS do BANCO). Guarda uma cópia final e desliga o PostgreSQL. Não apaga os
# dados (dá para religar com 'systemctl enable --now postgresql' se precisar); quem apaga de vez é você, quando quiser.
cmd_db_retire() {
  load
  check_ip "$DB_IP" banco
  command -v pg_dump >/dev/null 2>&1 || die "o PostgreSQL não está nesta VPS (já foi aposentada?)."
  local live; live=$(sudo -u postgres psql -XtAqc "SELECT count(*) FROM pg_stat_activity WHERE datname='vyron' AND pid<>pg_backend_pid()" 2>/dev/null || echo 0)
  if [ "${live:-0}" != 0 ]; then warn "há $live conexão(ões) abertas no banco 'vyron' agora. Na VPS do servidor rode 'cluster.sh db-check' antes."; fi
  warn "isto guarda uma cópia final do banco antigo e DESLIGA o PostgreSQL desta VPS (para ela virar VPS de voz). Continuar? (digite SIM)"
  local r; read -r r; [ "$r" = "SIM" ] || die "cancelado."
  local out="/root/vyron-banco-final-$(date +%Y%m%d-%H%M).dump"
  say "Cópia final: $out"
  sudo -u postgres pg_dump -d vyron -Fc -Z 6 > "$out" || die "a cópia final falhou — nada foi desligado."
  chmod 600 "$out"; ls -lh "$out" | awk '{print "    " $5}'
  say "Desligando o banco desta VPS (os dados continuam em /var/lib/postgresql)"
  systemctl disable --now vyron-db-backup.timer vyron-restore-test.timer >/dev/null 2>&1 || true
  systemctl disable --now postgresql >/dev/null 2>&1 || true
  fw_drop_port 5432
  cat <<TXT

Pronto. Guarde a cópia final fora da VPS (no seu PC):   scp root@$DB_IP:$out .
Agora, na VPS do SERVIDOR:
  sudo bash cluster.sh media-add --reuse-db --name midia-banco --domain media-banco.$DOMAIN
  (antes: no Cloudflare, registro A "media-banco" → $DB_IP com a nuvem CINZA)
  scp /root/vyron-cluster.env cluster.sh usage-agent.sh root@$DB_IP:/root/
Depois, AQUI:  sudo bash /root/cluster.sh media NUMERO   (o número que o media-add mostrar)
E por fim na do SERVIDOR:  sudo bash cluster.sh app
TXT
}

cmd_db_status() {
  if [ -s "$EXT_DB" ]; then
    echo "Banco: Supabase ($(ext_host):$(ext_port))"
    local u; u=$(cat /etc/vyron-db-external.uri 2>/dev/null || true)
    [ -n "$u" ] && psql "$u" -XtAqc "SELECT 'PostgreSQL ' || current_setting('server_version') || ' • ' || pg_size_pretty(pg_database_size(current_database())) || ' • tabelas abertas para a API: ' || (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind='r' AND NOT c.relrowsecurity)" 2>/dev/null | sed 's/^/    /' || warn "não conectei na Supabase agora"
  else echo "Banco: próprio ($WG.2)"; fi
  echo "Última cópia: $(cat /opt/vyron/Data/db-backup-status.txt 2>/dev/null || echo '(feita na VPS do banco — painel /admin)')"
}

case "$CMD" in
  init) cmd_init "$@";;
  db) cmd_db;;
  media) cmd_media "$@";;
  media-add) cmd_media_add "$@";;
  media-remove) cmd_media_remove "$@";;
  media-list) cmd_media_list;;
  app) cmd_app;;
  app-migrate) cmd_app_migrate;;
  close-web) cmd_close_web;;
  undo-db) cmd_undo_db;;
  mail-test) cmd_mail_test "$@";;
  mail-fix) cmd_mail_fix "$@";;
  status) cmd_status;;
  backup-r2) cmd_backup_r2;;
  backup-test) cmd_backup_test "$@";;
  tunnel) cmd_tunnel "$@";;
  slow-queries) cmd_slow_queries "$@";;
  supabase) cmd_supabase "$@";;
  supabase-off) cmd_supabase_off;;
  db-back) cmd_db_back;;
  db-status) cmd_db_status;;
  db-check) cmd_db_check;;     # v7.14
  db-retire) cmd_db_retire;;   # v7.14
  db-role) cmd_db_role;;       # v7.41: usuário próprio do VYRON na Supabase
  supabase-admin) cmd_supabase_admin "$@";;   # v7.41
  supabase-backup) cmd_supabase_backup;;      # v7.41: cópia + teste de restauração
  *) sed -n '2,50p' "$0"; exit 1;;
esac
