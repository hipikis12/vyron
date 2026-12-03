#!/usr/bin/env bash
# VYRON — instala ou atualiza o servidor no Ubuntu 24.04 (rode com sudo).
#   sudo bash server-setup.sh /tmp/vyron-server.tgz [dominio]
# Exemplo com HTTPS automático (Caddy):  sudo bash server-setup.sh /tmp/vyron-server.tgz chat.seudominio.com.br
# Pode rodar quantas vezes quiser: banco (Data), arquivos (Uploads), atualizações do app (Releases),
# /etc/vyron.env e appsettings.Production.json NÃO são apagados.
# v4.0: se achar a instalação antiga (/opt/trtcchat, serviço trtcchat), migra tudo para /opt/vyron sozinho.
set -euo pipefail

PKG="${1:-/tmp/vyron-server.tgz}"
DOMAIN="${2:-}"
APP=/opt/vyron
SVC=vyron
# v6.4: papel desta VPS (deploy/cluster.sh grava "app" quando a voz/vídeo e o banco ficam em outras VPS)
ROLE=$(cat /etc/vyron-role 2>/dev/null || echo single)
OLD_APP=/opt/trtcchat
OLD_SVC=trtcchat

[ "$(id -u)" -eq 0 ] || { echo "Rode com sudo."; exit 1; }
[ -f "$PKG" ] || { echo "Pacote não encontrado: $PKG"; exit 1; }

echo "==> Usuário de serviço e pastas"
id -u vyron >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin vyron
mkdir -p "$APP/Data" "$APP/Uploads" "$APP/Releases" "$APP/Vendor"

# ── v4.0: migração da instalação antiga (TRTCChat) ──────────────
if [ -d "$OLD_APP" ] && [ ! -f "$APP/Data/vyron.db" ]; then
  echo "==> Migrando a instalação antiga ($OLD_APP -> $APP)"
  systemctl stop "$OLD_SVC" 2>/dev/null || true
  systemctl disable "$OLD_SVC" 2>/dev/null || true
  [ -d "$OLD_APP/Data" ] && cp -a "$OLD_APP/Data/." "$APP/Data/"
  [ -d "$OLD_APP/Uploads" ] && cp -a "$OLD_APP/Uploads/." "$APP/Uploads/"
  [ -f "$OLD_APP/appsettings.Production.json" ] && cp -a "$OLD_APP/appsettings.Production.json" "$APP/"
  [ -f "$APP/appsettings.Production.json" ] && sed -i 's/trtcchat\.db/vyron.db/g; s/TRTCChat\.Server/VYRON.Server/g; s/TRTCChat\.Client/VYRON.Client/g' "$APP/appsettings.Production.json"
  [ -f "$APP/Data/trtcchat.db" ] && mv "$APP/Data/trtcchat.db" "$APP/Data/vyron.db"
  for ext in -wal -shm; do [ -f "$APP/Data/trtcchat.db$ext" ] && mv "$APP/Data/trtcchat.db$ext" "$APP/Data/vyron.db$ext"; done
  [ -f /etc/trtcchat.env ] && [ ! -f /etc/vyron.env ] && cp -a /etc/trtcchat.env /etc/vyron.env
  rm -f "/etc/systemd/system/$OLD_SVC.service"; systemctl daemon-reload
  echo "    (a pasta antiga $OLD_APP foi mantida como cópia de segurança; pode apagar depois com: sudo rm -rf $OLD_APP)"
fi

echo "==> Parando o serviço (se já existir)"
systemctl stop "$SVC" 2>/dev/null || true

if [ -f "$APP/Data/vyron.db" ]; then
  BK="$APP/Data/backup-$(date +%Y%m%d-%H%M%S).db"
  cp "$APP/Data/vyron.db" "$BK"
  echo "==> Cópia do banco antes de atualizar: $BK"
  ls -1t "$APP"/Data/backup-*.db 2>/dev/null | tail -n +6 | xargs -r rm -f   # guarda só as 5 últimas
fi

echo "==> Extraindo a nova versão"
tar -xzf "$PKG" -C "$APP" \
  --exclude='./Data' --exclude='./Uploads' --exclude='./Releases' --exclude='./Vendor' --exclude='./appsettings.Production.json'
chmod +x "$APP/VYRON.Server"

if [ -d /tmp/vyron-releases ]; then
  echo "==> Copiando atualizações do app (Releases)"
  cp -r /tmp/vyron-releases/. "$APP/Releases/"
  rm -rf /tmp/vyron-releases
fi

chown -R vyron:vyron "$APP"
chmod 700 "$APP/Data"

if [ ! -f /etc/vyron.env ]; then
  echo "==> Criando /etc/vyron.env (segredos ficam aqui, fora da pasta do app)"
  cat > /etc/vyron.env <<ENV
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:5080
TRTC__SdkAppId=0
TRTC__SecretKey=COLOQUE-A-SECRETKEY-AQUI
ENV
  chmod 600 /etc/vyron.env
  NEED_ENV=1
fi

# ── v4.1: TURN (coturn) para as chamadas de DM em P2P ───────────
# Só é usado quando a conexão direta entre as duas pessoas não fecha (CGNAT/firewall).
echo "==> TURN (coturn) para as chamadas P2P"
[ "$ROLE" = "app" ] || command -v turnserver >/dev/null 2>&1 || { apt-get update -qq && apt-get install -y -qq coturn; }
[ -n "$(tail -c1 /etc/vyron.env)" ] && echo >> /etc/vyron.env   # garante quebra de linha no fim
TURN_SECRET=$(grep -E '^Rtc__TurnSecret=' /etc/vyron.env | cut -d= -f2- || true)
if [ -z "$TURN_SECRET" ]; then
  TURN_SECRET=$(openssl rand -hex 32)
  echo "Rtc__TurnSecret=$TURN_SECRET" >> /etc/vyron.env
fi
# v6.0: espaço para as chaves do Mercado Pago (Premium) e da API da Tencent (minutos oficiais no painel)
if ! grep -q 'MercadoPago__AccessToken' /etc/vyron.env; then
  cat >> /etc/vyron.env <<'ENV'
# v6.0: Premium pelo Mercado Pago (Seu negócio → Credenciais de produção). Tire o # e preencha:
#MercadoPago__AccessToken=APP_USR-...
#MercadoPago__WebhookSecret=...   (OBRIGATÓRIA desde a v7.82 — sem ela os avisos são recusados. Suas integrações → Webhooks → Assinatura secreta; URL https://SEU-DOMINIO/api/billing/mercadopago/webhook, evento Pagamentos)
# v6.0: minutos oficiais do Tencent no painel (Tencent Cloud → CAM → subusuário só leitura do TRTC → chave de API):
#TencentApi__SecretId=...
#TencentApi__SecretKey=...
ENV
fi
# v6.3: moderação por IA (opcional — liga no painel /admin › Moderação › Punições). Só denúncias vão para a IA.
if ! grep -q 'Ai__OpenAiKey' /etc/vyron.env; then
  cat >> /etc/vyron.env <<'ENV'
# v6.3: moderação por IA (segunda camada). Tire o # e preencha uma ou as duas:
#Ai__OpenAiKey=sk-...            (platform.openai.com → API keys; a Moderation é gratuita)
#Ai__AnthropicKey=sk-ant-...     (console.anthropic.com → API Keys; Claude Haiku, pago por uso)
#Ai__AnthropicModel=claude-haiku-5-5
ENV
fi
# v6.2: LGPD (aparece nos Termos e em /.well-known/security.txt) e, se quiser, redes que podem usar o painel /admin
if ! grep -q 'Legal__ContactEmail' /etc/vyron.env; then
  cat >> /etc/vyron.env <<'ENV'
# v6.2: LGPD — controlador dos dados e contato do encarregado (DPO). Tire o # e preencha:
#Legal__Controller=Seu nome ou empresa (CPF/CNPJ opcional)
#Legal__ContactEmail=privacidade@seu-dominio
#Legal__DpoName=Nome do encarregado pelos dados
#Legal__SecurityContact=seguranca@seu-dominio
# v6.2: (opcional) só estas redes usam o painel /admin — uma por linha, numerando 0, 1, 2...
#Security__AdminAllowedIps__0=189.40.0.0/16
ENV
fi
# v5.11: token para outras VPS mandarem o uso delas ao painel (deploy/usage-agent.sh)
if ! grep -qE '^Usage__NodeToken=' /etc/vyron.env; then
  echo "Usage__NodeToken=$(openssl rand -hex 24)" >> /etc/vyron.env
fi
if [ "$ROLE" != "app" ]; then   # v6.4: com 3 VPS, o TURN fica na VPS de voz e vídeo (deploy/cluster.sh media)
PUBLIC_IP=$(curl -s -4 --max-time 5 https://api.ipify.org || true)
LOCAL_IP=$(hostname -I | awk '{print $1}')
TURN_HOST="$DOMAIN"
[ -z "$TURN_HOST" ] && TURN_HOST="$PUBLIC_IP"
[ -z "$TURN_HOST" ] && TURN_HOST=$(grep -E '^Rtc__TurnUrls__0=' /etc/vyron.env | sed -E 's/^Rtc__TurnUrls__0=turn:([^:?]+).*/\1/' || true)
[ -z "$TURN_HOST" ] && TURN_HOST="$LOCAL_IP"
sed -i '/^Rtc__TurnUrls__/d' /etc/vyron.env
echo "Rtc__TurnUrls__0=turn:$TURN_HOST:3478?transport=udp" >> /etc/vyron.env
echo "Rtc__TurnUrls__1=turn:$TURN_HOST:3478?transport=tcp" >> /etc/vyron.env
cat > /etc/turnserver.conf <<TURN
# VYRON — gerado pelo server-setup.sh (rode o script de novo em vez de editar)
listening-port=3478
fingerprint
use-auth-secret
static-auth-secret=$TURN_SECRET
realm=vyron
min-port=49160
max-port=49400
total-quota=200
user-quota=12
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
denied-peer-ip=192.168.0.0-192.168.255.255
TURN
if [ -n "$PUBLIC_IP" ] && [ "$PUBLIC_IP" != "$LOCAL_IP" ]; then echo "external-ip=$PUBLIC_IP/$LOCAL_IP" >> /etc/turnserver.conf; fi
chmod 640 /etc/turnserver.conf; chgrp turnserver /etc/turnserver.conf 2>/dev/null || true
[ -f /etc/default/coturn ] && sed -i 's/^#\?TURNSERVER_ENABLED=.*/TURNSERVER_ENABLED=1/' /etc/default/coturn
systemctl enable coturn >/dev/null 2>&1 || true
systemctl restart coturn || echo "ATENÇÃO: o coturn não iniciou (veja: sudo journalctl -u coturn -n 30 --no-pager)"
if command -v ufw >/dev/null 2>&1 && ufw status | grep -q "Status: active"; then
  ufw allow 3478/udp >/dev/null; ufw allow 3478/tcp >/dev/null; ufw allow 49160:49400/udp >/dev/null
  echo "    portas do TURN liberadas no ufw (3478 e 49160-49400/udp)"
fi
fi

if [ "$ROLE" != "app" ]; then   # v6.4: com 3 VPS, o LiveKit fica na VPS de voz e vídeo
# ── v5.0: servidor de mídia próprio (LiveKit) para as salas de voz só de áudio ──
echo "==> Servidor de mídia (LiveKit) para as salas de voz"
command -v livekit-server >/dev/null 2>&1 || curl -sSL https://get.livekit.io | bash || echo "ATENÇÃO: não consegui instalar o LiveKit (as salas continuam no Tencent)"
id -u livekit >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin livekit
LK_KEY=$(grep -E '^LiveKit__ApiKey=' /etc/vyron.env | cut -d= -f2- || true)
LK_SECRET=$(grep -E '^LiveKit__ApiSecret=' /etc/vyron.env | cut -d= -f2- || true)
if [ -z "$LK_KEY" ] || [ -z "$LK_SECRET" ]; then
  LK_KEY="VYRON$(openssl rand -hex 6)"; LK_SECRET=$(openssl rand -hex 32)
  sed -i '/^LiveKit__Api/d' /etc/vyron.env
  echo "LiveKit__ApiKey=$LK_KEY" >> /etc/vyron.env
  echo "LiveKit__ApiSecret=$LK_SECRET" >> /etc/vyron.env
fi
sed -i '/^LiveKit__InternalUrl=/d' /etc/vyron.env
echo "LiveKit__InternalUrl=http://127.0.0.1:7880" >> /etc/vyron.env
if [ -n "$DOMAIN" ]; then
  sed -i '/^LiveKit__PublicUrl=/d' /etc/vyron.env
  echo "LiveKit__PublicUrl=wss://$DOMAIN" >> /etc/vyron.env
fi
cat > /etc/livekit.yaml <<LK
# VYRON — gerado pelo server-setup.sh (rode o script de novo em vez de editar)
port: 7880
rtc:
  tcp_port: 7881
  udp_port: 7882
  use_external_ip: true
keys:
  $LK_KEY: $LK_SECRET
room:
  empty_timeout: 120
  max_participants: 100
logging:
  level: info
LK
chown root:livekit /etc/livekit.yaml; chmod 640 /etc/livekit.yaml
LK_BIN=$(command -v livekit-server || echo /usr/local/bin/livekit-server)
cat > /etc/systemd/system/livekit.service <<UNIT
[Unit]
Description=VYRON - servidor de midia (LiveKit)
After=network.target

[Service]
User=livekit
ExecStart=$LK_BIN --config /etc/livekit.yaml
Restart=always
RestartSec=5
NoNewPrivileges=true
LimitNOFILE=65536

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable livekit >/dev/null 2>&1 || true
[ -x "$LK_BIN" ] && { systemctl restart livekit || echo "ATENÇÃO: o LiveKit não iniciou (veja: sudo journalctl -u livekit -n 30 --no-pager)"; }
if command -v ufw >/dev/null 2>&1 && ufw status | grep -q "Status: active"; then
  ufw allow 7881/tcp >/dev/null; ufw allow 7882/udp >/dev/null
  echo "    portas do LiveKit liberadas no ufw (7881/tcp e 7882/udp)"
fi

fi

echo "==> Bibliotecas da página de voz (LiveKit + supressão de ruído RNNoise)"
# versões fixas (testadas com a VYRON v5.0); se a exata sumir do npm, usa a última correção da mesma série.
# O pacote é conferido pelo hash sha512 publicado no npm antes de ir para a pasta Vendor.
npm_fetch() {   # pacote, versão preferida, pasta destino[, arquivo fora de dist/] → imprime a versão usada
  python3 - "$1" "$2" "$3" "${4:-}" <<'PY'
import base64, hashlib, io, json, sys, tarfile, urllib.request
pkg, want, dest, extra = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4]
d = json.load(urllib.request.urlopen("https://registry.npmjs.org/" + pkg.replace("/", "%2F"), timeout=30))
if want not in d["versions"]:
    series = ".".join(want.split(".")[:2]) + "."
    vs = [v for v in d["versions"] if v.startswith(series) and "-" not in v]
    if not vs: sys.exit("versão não encontrada: " + pkg + "@" + want)
    vs.sort(key=lambda v: [int(x) for x in v.split(".")])
    want = vs[-1]
dist = d["versions"][want]["dist"]
data = urllib.request.urlopen(dist["tarball"], timeout=60).read()
algo, _, digest = dist["integrity"].partition("-")
if algo != "sha512" or base64.b64encode(hashlib.sha512(data).digest()).decode() != digest:
    sys.exit("hash não confere: " + pkg + "@" + want)
with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as t:
    for m in t.getmembers():
        if m.isfile() and (m.name.startswith("package/dist/") or (extra and m.name == "package/" + extra)) and ".." not in m.name:
            t.extract(m, dest)
print(want)
PY
}
VTMP=$(mktemp -d)
NEWV="livekit-client@2.22.3 web-noise-suppressor@0.4.1"
if [ "$(cat "$APP/Vendor/VERSION" 2>/dev/null)" = "$NEWV" ] && [ -f "$APP/Vendor/livekit-client.umd.js" ]; then
  echo "    já atualizadas ($NEWV)"
elif LKV=$(npm_fetch livekit-client 2.22.3 "$VTMP/lk") && WNV=$(npm_fetch @sapphi-red/web-noise-suppressor 0.4.1 "$VTMP/wns") \
  && cp "$VTMP/lk/package/dist/livekit-client.umd.js" "$APP/Vendor/livekit-client.umd.js" \
  && cp "$VTMP/wns/package/dist/rnnoise/workletProcessor.js" "$APP/Vendor/rnnoise-worklet.js" \
  && cp "$VTMP/wns/package/dist/rnnoise.wasm" "$VTMP/wns/package/dist/rnnoise_simd.wasm" "$APP/Vendor/"; then
  [ "$LKV $WNV" = "2.22.3 0.4.1" ] || NEWV="livekit-client@$LKV web-noise-suppressor@$WNV"
  echo "$NEWV" > "$APP/Vendor/VERSION"
  echo "    $NEWV"
else
  echo "ATENÇÃO: falha ao baixar as bibliotecas de voz (as salas usam o Tencent até baixar; rode o deploy de novo)"
fi
# v6.16: SDK web do Tencent (TRTC v5) — a versão web entra nas salas no modo vídeo. Falhar aqui não atrapalha o resto.
TRTCV="trtc-sdk-v5@5.18.3"
if [ "$(cat "$APP/Vendor/TRTC-VERSION" 2>/dev/null)" = "$TRTCV" ] && [ -f "$APP/Vendor/trtc.js" ]; then
  echo "    Tencent web já atualizado ($TRTCV)"
elif TV=$(npm_fetch trtc-sdk-v5 5.18.3 "$VTMP/trtc" trtc.js) && [ -s "$VTMP/trtc/package/trtc.js" ] \
  && cp "$VTMP/trtc/package/trtc.js" "$APP/Vendor/trtc.js"; then
  TRTCV="trtc-sdk-v5@$TV"
  echo "$TRTCV" > "$APP/Vendor/TRTC-VERSION"
  echo "    $TRTCV"
else
  echo "ATENÇÃO: falha ao baixar o SDK web do Tencent (na web, as salas no modo vídeo ficam indisponíveis até rodar o deploy de novo)"
fi
# v6.28: recorte do fundo da câmera no Estúdio do app (MediaPipe Selfie Segmentation). Falhar aqui não atrapalha o resto.
MPV="selfie_segmentation@0.1.1675465747"
if [ "$(cat "$APP/Vendor/mp-version" 2>/dev/null)" = "$MPV" ] && [ -f "$APP/Vendor/selfie_segmentation.js" ]; then
  echo "    recorte do fundo já atualizado ($MPV)"
elif MPGOT=$(python3 - "$VTMP/mp" <<'PY'
import base64, hashlib, io, json, os, re, sys, tarfile, urllib.request
dest = sys.argv[1]; os.makedirs(dest, exist_ok=True)
d = json.load(urllib.request.urlopen("https://registry.npmjs.org/@mediapipe%2Fselfie_segmentation", timeout=30))
want = "0.1.1675465747"
if want not in d["versions"]: want = d["dist-tags"]["latest"]
dist = d["versions"][want]["dist"]
data = urllib.request.urlopen(dist["tarball"], timeout=120).read()
algo, _, digest = dist["integrity"].partition("-")
if algo != "sha512" or base64.b64encode(hashlib.sha512(data).digest()).decode() != digest: sys.exit("hash não confere")
names = []
with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as t:
    for m in t.getmembers():
        n = m.name[len("package/"):] if m.name.startswith("package/") else ""
        if m.isfile() and re.fullmatch(r"selfie_segmentation[a-z0-9_.-]{0,60}", n) and not n.endswith(".d.ts"):
            with open(os.path.join(dest, n), "wb") as f: f.write(t.extractfile(m).read())
            names.append(n)
if "selfie_segmentation.js" not in names: sys.exit("pacote sem o selfie_segmentation.js")
open(os.path.join(dest, "mp-files"), "w").write("\n".join(names) + "\n")
print(want)
PY
) && cp "$VTMP/mp/"selfie_segmentation* "$VTMP/mp/mp-files" "$APP/Vendor/"; then
  echo "selfie_segmentation@$MPGOT" > "$APP/Vendor/mp-version"
  echo "    recorte do fundo: selfie_segmentation@$MPGOT"
else
  echo "ATENÇÃO: falha ao baixar o recorte do fundo da câmera (o Estúdio funciona sem ele; rode o deploy de novo)"
fi
rm -rf "$VTMP"
chown -R vyron:vyron "$APP/Vendor"

if [ ! -f "/etc/systemd/system/$SVC.service" ]; then
  echo "==> Criando o serviço systemd"
  cat > "/etc/systemd/system/$SVC.service" <<UNIT
[Unit]
Description=VYRON Server
After=network.target

[Service]
User=vyron
WorkingDirectory=$APP
ExecStart=$APP/VYRON.Server
EnvironmentFile=/etc/vyron.env
Restart=always
RestartSec=5
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=$APP/Data $APP/Uploads $APP/Releases $APP/Vendor

[Install]
WantedBy=multi-user.target
UNIT
  systemctl daemon-reload
  systemctl enable "$SVC"
fi
# v7.40: vigia (o servidor avisa o systemd a cada 20 s que está respondendo; 60 s calado = travou → reinicia sozinho),
# limite de memória (passou → reinicia em vez de travar a VPS) e 30 s para desligar com calma (salas e avisos salvos)
mkdir -p "/etc/systemd/system/$SVC.service.d"
cat > "/etc/systemd/system/$SVC.service.d/v740-vigia.conf" <<'UNIT'
[Service]
WatchdogSec=60
NotifyAccess=main
MemoryHigh=80%
MemoryMax=90%
TimeoutStopSec=30
LimitNOFILE=65536
UNIT
systemctl daemon-reload

# v6.13: na VPS do servidor das 3 VPS o site entra SÓ pelo Cloudflare Tunnel — a publicação nunca mais religa o Caddy
# (mesmo que o -Domain seja passado por engano) e mantém as portas 80/443 fechadas
if [ "$ROLE" = "app" ]; then
  if systemctl is-active --quiet caddy 2>/dev/null; then echo "==> Desligando o Caddy (o site é só pelo túnel)"; systemctl disable --now caddy >/dev/null 2>&1 || true; fi
  if command -v ufw >/dev/null 2>&1; then ufw delete allow 80/tcp >/dev/null 2>&1 || true; ufw delete allow 443/tcp >/dev/null 2>&1 || true; fi
  [ -n "$DOMAIN" ] && echo "    (-Domain $DOMAIN ignorado: com as 3 VPS o endereço é o do túnel da Cloudflare)"
  DOMAIN=""
fi
if [ -n "$DOMAIN" ]; then
  echo "==> HTTPS com Caddy para $DOMAIN"
  command -v caddy >/dev/null 2>&1 || { apt-get update -qq && apt-get install -y -qq caddy; }
  cat > /etc/caddy/Caddyfile <<CADDY
$DOMAIN {
    encode zstd gzip   # v6.87: zstd (menor e mais rápido) para quem aceita; gzip para o resto
    # v6.2: não anuncia o servidor web (os cabeçalhos de segurança vêm do VYRON)
    header -Server
    # v6.4: o IP real da Cloudflare só vale vindo do túnel — quem manda esse cabeçalho por aqui tem ele apagado
    request_header -CF-Connecting-IP
    request_body {
        # v5.10: o limite de verdade é o do painel de administração (até 2000 MB)
        max_size 2100MB
    }
    # v5.0: sinalização do servidor de mídia (LiveKit) no mesmo endereço, com HTTPS
    @livekit path /rtc*
    handle @livekit {
        reverse_proxy 127.0.0.1:7880
    }
    handle {
        reverse_proxy 127.0.0.1:5080
    }
}
# v7.40: a porta 80 (que só manda para o HTTPS) também não anuncia o Caddy
http://$DOMAIN {
    header -Server
    redir https://{host}{uri} permanent
}
CADDY
  systemctl reload caddy || systemctl restart caddy
fi

echo "==> Iniciando"
systemctl start "$SVC"
sleep 3
CODE=$(curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:5080/api/servers || true)
if [ "$CODE" = "401" ]; then
  echo "OK: servidor respondendo (401 = pede login, como esperado)."
  if [ -n "$DOMAIN" ]; then echo "   Versão web: https://$DOMAIN/app/   •   Administração: https://$DOMAIN/admin/"; fi
else
  echo "ATENÇÃO: resposta inesperada ($CODE). Veja os logs: sudo journalctl -u $SVC -n 50 --no-pager"
fi

if [ "${NEED_ENV:-0}" = "1" ]; then
  echo ""
  echo ">>> FALTA: coloque o SdkAppId e a SecretKey do TRTC em /etc/vyron.env:"
  echo "    sudo nano /etc/vyron.env     e depois     sudo systemctl restart $SVC"
fi
if [ "$ROLE" != "app" ] && [ -z "$DOMAIN" ] && ! command -v caddy >/dev/null 2>&1; then
  echo ""
  echo ">>> Sem HTTPS ainda. Quando tiver um domínio apontando para este servidor, rode de novo com ele:"
  echo "    sudo bash $0 $PKG chat.seudominio.com.br"
fi
