#!/usr/bin/env bash
# VYRON v5.6 â€” teste de carga do servidor de mÃ­dia (LiveKit) da VPS.
# Simula gente falando e ouvindo numa sala sÃ³ de Ã¡udio, mede perda de pacotes/atraso e mostra quanto de CPU/memÃ³ria o LiveKit usou.
# Roda NA VPS (como root), com o LiveKit jÃ¡ instalado pelo server-setup.sh. NÃ£o mexe nas salas de verdade (usa uma sala "loadtest-...").
#
# Uso:
#   sudo bash loadtest-livekit.sh                 # padrÃ£o: 8 falando + 24 ouvindo por 1 minuto
#   sudo bash loadtest-livekit.sh 15 60 2m        # 15 falando, 60 ouvindo, 2 minutos
#   sudo bash loadtest-livekit.sh escada          # sobe aos poucos: 10, 25, 50, 100 pessoas (30 s cada)
#
# Dica: faÃ§a o teste fora do horÃ¡rio em que o pessoal usa o VYRON. O teste usa a internet da prÃ³pria VPS (127.0.0.1),
# entÃ£o ele mede a CPU/memÃ³ria do servidor â€” a internet de cada pessoa Ã© medida pelo app (relatÃ³rios de erro).
set -euo pipefail

ENV=/etc/vyron.env
[ -r "$ENV" ] || { echo "NÃ£o achei $ENV (rode como root na VPS do VYRON)."; exit 1; }
KEY=$(grep -E '^LiveKit__ApiKey=' "$ENV" | cut -d= -f2-)
SECRET=$(grep -E '^LiveKit__ApiSecret=' "$ENV" | cut -d= -f2-)
[ -n "$KEY" ] && [ -n "$SECRET" ] || { echo "LiveKit nÃ£o configurado em $ENV (rode o server-setup.sh)."; exit 1; }

if ! command -v lk >/dev/null 2>&1; then
  echo "==> Instalando o LiveKit CLI (lk)"
  curl -sSL https://get.livekit.io/cli | bash
fi

LK_PID=$(systemctl show -p MainPID --value livekit 2>/dev/null || echo 0)
URL=ws://127.0.0.1:7880

sample() {   # imprime CPU% e memÃ³ria do livekit-server agora
  if [ "${LK_PID:-0}" != "0" ] && [ -d "/proc/$LK_PID" ]; then
    ps -o %cpu=,rss= -p "$LK_PID" | awk '{printf "CPU %5.1f%%  memÃ³ria %6.1f MB\n", $1, $2/1024}'
  else
    echo "(nÃ£o achei o processo do LiveKit)"
  fi
}

run() {   # falando ouvindo duraÃ§Ã£o
  local pubs=$1 subs=$2 dur=$3 room="loadtest-$(date +%s)"
  echo ""
  echo "==> $pubs falando + $subs ouvindo por $dur (sala $room)"
  echo "    antes:  $(sample)"
  ( while sleep 10; do echo "    agora:  $(sample)"; done ) & local mon=$!
  lk perf load-test --url "$URL" --api-key "$KEY" --api-secret "$SECRET" --room "$room" \
     --audio-publishers "$pubs" --subscribers "$subs" --video-publishers 0 --duration "$dur" --simulate-speakers || true
  kill $mon 2>/dev/null || true
  echo "    depois: $(sample)"
}

if [ "${1:-}" = "escada" ]; then
  for n in 10 25 50 100; do run $((n / 4)) $((n - n / 4)) 30s; done
else
  run "${1:-8}" "${2:-24}" "${3:-1m}"
fi

echo ""
echo "Como ler: 'Packet loss' perto de 0% e CPU abaixo de ~70% = o servidor aguenta essa quantidade."
echo "Se a CPU passar de 80% ou a perda subir muito, esse Ã© o limite da VPS para salas sÃ³ de Ã¡udio."
