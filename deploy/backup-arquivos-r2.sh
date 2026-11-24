#!/usr/bin/env bash
# VYRON v7.57 — cópia criptografada dos anexos que estão no bucket PRIVADO do R2 (vyron-arquivos) para o bucket de cópias
# (vyron-backup, o mesmo do "cluster.sh backup-r2"). Os anexos que ficam no disco do servidor continuam sendo copiados pelo
# vyron-app-backup; este cobre só o que foi movido para o R2.
#   Instalar (uma vez, como root, no servidor do app):  sudo bash backup-arquivos-r2.sh install
#   Rodar na hora:                                       sudo /usr/local/bin/vyron-arquivos-backup
# Lê R2__AccountId, R2__Bucket, R2__AccessKeyId e R2__SecretAccessKey de /etc/vyron.env (as mesmas chaves do servidor).
# Arquivos apagados no R2 ficam 14 dias em arquivos-old/DATA na cópia. Trava: no máximo 500 apagados por rodada.
set -uo pipefail
if [ "${1:-}" = "install" ]; then
  [ "$(id -u)" = 0 ] || { echo "rode como root (sudo)"; exit 1; }
  install -m 750 "$0" /usr/local/bin/vyron-arquivos-backup
  cat > /etc/systemd/system/vyron-arquivos-backup.service <<'U'
[Unit]
Description=VYRON - copia dos anexos do R2 privado
[Service]
Type=oneshot
ExecStart=/usr/local/bin/vyron-arquivos-backup
U
  cat > /etc/systemd/system/vyron-arquivos-backup.timer <<'U'
[Unit]
Description=VYRON - copia diaria dos anexos do R2 privado
[Timer]
OnCalendar=*-*-* 04:30:00
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload && systemctl enable --now vyron-arquivos-backup.timer >/dev/null && echo "instalado: roda todo dia às 04:30. Teste agora: sudo /usr/local/bin/vyron-arquivos-backup"
  exit 0
fi
ENV=/etc/vyron.env
get() { grep -m1 "^$1=" "$ENV" 2>/dev/null | cut -d= -f2- | sed -e 's/^"//' -e 's/"$//'; }
ACC=$(get R2__AccountId); BKT=$(get R2__Bucket); AK=$(get R2__AccessKeyId); SK=$(get R2__SecretAccessKey)
[ -n "$AK" ] && [ -n "$SK" ] && [ -n "$ACC" ] && [ -n "$BKT" ] || { echo "R2 dos anexos não está ligado em $ENV — nada a copiar."; exit 0; }
[ -s /etc/vyron-backup-remote ] || { echo "sem cópia externa configurada (sudo bash cluster.sh backup-r2)"; exit 1; }
command -v rclone >/dev/null || { echo "rclone não instalado"; exit 1; }
export RCLONE_CONFIG_R2LIVE_TYPE=s3 RCLONE_CONFIG_R2LIVE_PROVIDER=Cloudflare RCLONE_CONFIG_R2LIVE_ACCESS_KEY_ID="$AK" \
  RCLONE_CONFIG_R2LIVE_SECRET_ACCESS_KEY="$SK" RCLONE_CONFIG_R2LIVE_ENDPOINT="https://$ACC.r2.cloudflarestorage.com" RCLONE_CONFIG_R2LIVE_ACL=private
RC=(rclone); [ -f /etc/vyron-rclone.conf ] && RC=(rclone --config /etc/vyron-rclone.conf)
R="$(cat /etc/vyron-backup-remote)"
ST=ok
"${RC[@]}" sync "r2live:$BKT" "$R/arquivos" --backup-dir "$R/arquivos-old/$(date +%Y%m%d)" --max-delete 500 --transfers 4 --quiet || ST=fail
"${RC[@]}" delete --min-age 14d "$R/arquivos-old" --rmdirs --quiet || true
echo "vyron-arquivos-backup $(date -u +%Y-%m-%dT%H:%M:%SZ) remote=$ST" > /opt/vyron/Data/backup-arquivos-status.txt 2>/dev/null || true
[ "$ST" = ok ]
