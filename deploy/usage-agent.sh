#!/usr/bin/env bash
# VYRON v5.11 — agente de uso para OUTRAS VPS (servidores de mídia extras, por exemplo).
# Lê CPU, memória, rede, disco e carga a cada 30 s e manda para o servidor principal do VYRON,
# que mostra tudo no painel de administração (/admin → Uso das VPS).
#
# No servidor PRINCIPAL, o token fica em /etc/vyron.env (Usage__NodeToken=...). O server-setup.sh cria um.
#   sudo grep Usage__NodeToken /etc/vyron.env
#
# Na OUTRA VPS:
#   sudo bash usage-agent.sh install https://vyronbr.com.br SEU_TOKEN nome-da-vps [papel]
#   (papel: texto livre, ex.: "mídia", "backup")
# Remover:   sudo bash usage-agent.sh uninstall
set -euo pipefail

if [ "${1:-}" = "install" ]; then
  URL="${2:?informe o endereço do servidor principal (https://...)}"; TOKEN="${3:?informe o token (Usage__NodeToken)}"
  NAME="${4:-$(hostname)}"; ROLE="${5:-mídia}"
  case "$URL" in https://*) ;; *) echo "Use o endereço com https://"; exit 1;; esac
  install -m 755 "$0" /usr/local/bin/vyron-usage-agent
  umask 077
  cat > /etc/vyron-usage-agent.env <<ENV
VYRON_URL=$URL
VYRON_TOKEN=$TOKEN
VYRON_NODE=$NAME
VYRON_ROLE=$ROLE
ENV
  cat > /etc/systemd/system/vyron-usage-agent.service <<UNIT
[Unit]
Description=VYRON - agente de uso da VPS
After=network-online.target

[Service]
EnvironmentFile=/etc/vyron-usage-agent.env
ExecStart=/usr/local/bin/vyron-usage-agent run
Restart=always
RestartSec=10
DynamicUser=yes
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true

[Install]
WantedBy=multi-user.target
UNIT
  systemctl daemon-reload
  systemctl enable --now vyron-usage-agent
  echo "OK: agente instalado. Em até 1 minuto a VPS '$NAME' aparece no painel (Uso das VPS)."
  exit 0
fi

if [ "${1:-}" = "uninstall" ]; then
  systemctl disable --now vyron-usage-agent 2>/dev/null || true
  rm -f /etc/systemd/system/vyron-usage-agent.service /usr/local/bin/vyron-usage-agent /etc/vyron-usage-agent.env
  systemctl daemon-reload
  echo "Agente removido."; exit 0
fi

[ "${1:-}" = "run" ] || { echo "Uso: $0 install URL TOKEN [nome] [papel] | uninstall"; exit 1; }
: "${VYRON_URL:?}" "${VYRON_TOKEN:?}"; NODE="${VYRON_NODE:-$(hostname)}"; ROLE="${VYRON_ROLE:-}"

cpu() { awk '/^cpu /{idle=$5+$6; t=0; for(i=2;i<=NF;i++) t+=$i; print idle, t}' /proc/stat; }
net() { awk -F'[: ]+' 'NR>2 && $2!="lo" && $2 !~ /^(docker|veth|br-)/ {rx+=$3; tx+=$11} END{print rx+0, tx+0}' /proc/net/dev; }

read -r I0 T0 < <(cpu); read -r R0 X0 < <(net); S0=$(date +%s)
while true; do
  sleep 30
  read -r I1 T1 < <(cpu); read -r R1 X1 < <(net); S1=$(date +%s)
  DT=$((S1 - S0)); [ "$DT" -le 0 ] && DT=1
  CPU=$(awk -v i=$((I1-I0)) -v t=$((T1-T0)) 'BEGIN{ if (t>0) printf "%.1f", 100*(1-i/t); else print 0 }')
  IN=$(awk -v b=$((R1-R0)) -v s=$DT 'BEGIN{ printf "%.2f", b*8/s/1000000 }')
  OUT=$(awk -v b=$((X1-X0)) -v s=$DT 'BEGIN{ printf "%.2f", b*8/s/1000000 }')
  read -r MT MA < <(awk '/^MemTotal:/{t=$2} /^MemAvailable:/{a=$2} END{print int(t/1024), int(a/1024)}' /proc/meminfo)
  MU=$((MT - MA)); MP=$(awk -v u=$MU -v t=$MT 'BEGIN{ if (t>0) printf "%.1f", 100*u/t; else print 0 }')
  DISK=$(df -P / | awk 'NR==2{gsub("%","",$5); print $5}')
  LOAD=$(cut -d' ' -f1 /proc/loadavg)
  JSON=$(printf '{"node":"%s","role":"%s","cpuPct":%s,"memPct":%s,"memUsedMb":%s,"memTotalMb":%s,"netInMbps":%s,"netOutMbps":%s,"diskPct":%s,"load1":%s}' \
    "$NODE" "$ROLE" "$CPU" "$MP" "$MU" "$MT" "$IN" "$OUT" "${DISK:-0}" "${LOAD:-0}")
  curl -fsS -m 10 -o /dev/null -X POST "${VYRON_URL%/}/api/usage/report" -H "Content-Type: application/json" -H "X-Vyron-Node-Token: $VYRON_TOKEN" -d "$JSON" \
    || echo "não consegui mandar o uso agora (vai tentar de novo em 30 s)" >&2
  I0=$I1; T0=$T1; R0=$R1; X0=$X1; S0=$S1
done
