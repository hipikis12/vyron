# VYRON v6.6 — Infraestrutura com 3 VPS (ou mais VPS de voz) — passo a passo

```
                    Internet
                       │
         ┌─────────────┴──────────────┐
         │  Cloudflare (DNS + túnel)  │   vyronbr.com.br  → túnel → VPS SERVIDOR (sem porta aberta)
         └─────────────┬──────────────┘   media.vyronbr.com.br → direto na VPS MÍDIA (nuvem cinza)
                       │
   ┌───────────────────┼───────────────────────────────────────────┐
   │ VPS SERVIDOR (10.66.0.1)   │ VPS BANCO (10.66.0.2)   │ VPS MÍDIA (10.66.0.3)     │
   │ VYRON (5080, só local)     │ PostgreSQL (5432)       │ LiveKit (voz/vídeo)       │
   │ cloudflared (túnel)        │  só pela rede privada   │ TURN (chamadas de DM)     │
   │ Postfix + DKIM (envio)     │ backup diário           │ Caddy (wss://media...)    │
   │ arquivos enviados, chaves  │                         │                           │
   └────────── rede privada WireGuard 10.66.0.0/24 (criptografada) ──────────────────┘
```

| VPS | Mínimo | Portas abertas para a internet |
|---|---|---|
| Servidor | 2 vCPU, 4 GB, 60 GB NVMe | **nenhuma** (só SSH e WireGuard); 80/443 só enquanto o endereço antigo existir |
| Banco | 1–2 vCPU, 2–4 GB, 40 GB NVMe | só SSH e WireGuard |
| Mídia | 2–4 vCPU, 4 GB, rede boa | 80/443 (certificado + wss), 7881/tcp, 7882/udp, 3478, 49160–49400/udp |

Todas: Ubuntu 24.04, com atualizações de segurança automáticas e kernel endurecido. SSH com proteção leve: a senha continua valendo (só chave apenas com `init --ssh-key-only`), e o fail2ban bloqueia só a porta do SSH, por 15 minutos, depois de 10 erros.

---

## 0. Antes de começar
1. **Chave SSH** no seu PC (PowerShell): `ssh-keygen -t ed25519` e depois, para cada VPS: `type $env:USERPROFILE\.ssh\id_ed25519.pub | ssh root@IP "mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys"`.
   Com a chave instalada, o script desliga o login por senha. Sem a chave, a senha continua valendo e o script avisa.
2. Anote os 3 IPs. Opcional: o seu IP fixo (`--admin-ip`), para o SSH aceitar só ele.
3. **Atualize o servidor atual para a versão mais nova (6.6)**, ainda no SQLite e com tudo igual. A cópia para o PostgreSQL precisa da 6.4 ou mais nova:
   `.\publish-release.ps1 -Version 6.6.0 -NoObfuscate` e depois `.\deploy-server.ps1 -Server root@IP_SERVIDOR -WithReleases -Domain vps71979.publiccloud.com.br`
4. **Contrate as 2 VPS novas** (banco e mídia) com Ubuntu 24.04. A VPS atual continua sendo o SERVIDOR.

## 1. Cloudflare
**Se o túnel já está funcionando na VPS principal**, não crie outro. O `cluster.sh` vê que o `cloudflared` já está ligado e não mexe nele. Só confira três coisas:
- **Zero Trust → Networks → Tunnels → o seu túnel → Public Hostname.**
  - Deixe **uma** rota só: `vyronbr.com.br`, sem caminho, tipo **HTTP**, URL `localhost:5080`.
  - Se ela estiver apontando para `https://localhost:443` (o Caddy), troque para `http://localhost:5080`. O Caddy será desligado no passo 8.
  - Apague a rota `/rtc` se ela existir: a voz passa a ir direto para `media.vyronbr.com.br`.
- Em **DNS**, crie `media` → tipo A → **IP da VPS de mídia**, com a nuvem **cinza** (DNS only). A voz não passa pela Cloudflare.
- No `init` (passo 2), o `--tunnel-token` é **opcional** quando o túnel já existe.

Ainda sem túnel:
1. O domínio `vyronbr.com.br` precisa estar na Cloudflare (servidores DNS dela).
2. **Zero Trust → Networks → Tunnels → Create a tunnel** (tipo Cloudflared). Copie o **token** que aparece no comando de instalação.
3. Crie a rota e o DNS `media` como descrito acima.

## 2. Gerar a configuração (na VPS do SERVIDOR)
```bash
scp deploy/cluster.sh deploy/usage-agent.sh root@IP_SERVIDOR:/root/      # (do seu PC, na pasta do projeto)
ssh root@IP_SERVIDOR
bash /root/cluster.sh init --domain vyronbr.com.br \
     --app-ip IP_SERVIDOR --db-ip IP_BANCO --media-ip IP_MIDIA \
     --admin-email voce@seu-email.com
#    opcionais: --tunnel-token TOKEN (só se o túnel AINDA não existe)   --admin-ip SEU_IP   --mail-relay smtp-relay.brevo.com:587 --mail-relay-user U --mail-relay-pass S
scp /root/vyron-cluster.env /root/cluster.sh /root/usage-agent.sh root@IP_BANCO:/root/
scp /root/vyron-cluster.env /root/cluster.sh /root/usage-agent.sh root@IP_MIDIA:/root/
```
O arquivo `vyron-cluster.env` tem senhas e chaves. Copie só com `scp` e nunca mande por chat ou e-mail. O script do banco e o da mídia apagam a cópia de `/root` e guardam em `/etc` só os segredos que cada VPS usa.

## 3. VPS do BANCO
```bash
ssh root@IP_BANCO  "bash /root/cluster.sh db"
```
O script instala o PostgreSQL ajustado à memória da VPS. O banco escuta só na rede privada, só o servidor do VYRON entra e sempre com SSL. Ele também liga o backup diário às 03:30, guardado por 14 dias em `/var/backups/vyron`.

## 4. VPS de MÍDIA
```bash
ssh root@IP_MIDIA  "bash /root/cluster.sh media"
```
O script instala o LiveKit, o TURN (proibido de alcançar endereços internos, com cotas e limite de banda) e o Caddy com o certificado de `media.vyronbr.com.br`. Peça ao provedor proteção anti-DDoS de **UDP** para este IP.

## 5. VPS do SERVIDOR
```bash
bash /root/cluster.sh app            # rede privada, firewall, PostgreSQL/LiveKit/TURN remotos, e-mail, túnel, backups
bash /root/cluster.sh app-migrate    # copia o SQLite para o PostgreSQL (mantém o arquivo antigo) e liga o VYRON
bash /root/cluster.sh status
```
Se a cópia falhar, nada é apagado. O próprio script explica como voltar ao SQLite.

## 6. E-mail ("esqueci a senha")
1. `cat /root/vyron-dns-email.txt` mostra os registros **SPF**, **DKIM** e **DMARC** (e o A `mail`). Crie todos na Cloudflare com a nuvem cinza.
2. No painel do provedor, configure o **DNS reverso (PTR)** do IP do servidor para `mail.vyronbr.com.br`.
3. Teste com `bash /root/cluster.sh mail-test voce@gmail.com` e confira se chegou (inclusive no spam).
4. **Porta 25 bloqueada?** É comum em VPS. Peça a liberação ao provedor, ou use um serviço de envio (Brevo, Amazon SES) com `--mail-relay` no `init` e rode `app` de novo.
5. **Privacidade do IP:** e-mail enviado direto da VPS mostra o IP dela no SPF e nos cabeçalhos. Isso desfaz parte do esconderijo da Cloudflare. Com um serviço de envio, o IP de origem pode não aparecer. Confira como o serviço escolhido trata isso.

## 7. App com o domínio novo
- O app (6.4 ou mais novo) usa `https://vyronbr.com.br`. Se o domínio novo não responder ao abrir, ele usa sozinho o endereço antigo, e a sessão salva vale nos dois.
- Publique o app: `.\publish-release.ps1 -Version 6.6.0 -NoObfuscate` e depois `.\deploy-server.ps1 ... -WithReleases`.
  Os apps antigos se atualizam pelo endereço antigo (Caddy), e os novos já entram pelo túnel.
- **Mercado Pago:** os pagamentos novos já usam o domínio novo no aviso. Atualize também a URL do webhook no painel do Mercado Pago para `https://vyronbr.com.br/api/billing/mercadopago/webhook`.

## 8. Fechar o endereço antigo (quando todos estiverem na 6.4 ou mais nova)
```bash
bash /root/cluster.sh close-web    # para o Caddy e fecha 80/443 da VPS do servidor
```
Depois peça ao provedor um **IP novo** para a VPS do servidor, porque o antigo já era público. Com isso, só a Cloudflare sabe onde está o servidor. Por fim, atualize o `APP_IP` (`cluster.sh init --app-ip NOVO`, copie o arquivo para as outras VPS e rode `db`, `media` e `app` de novo, para o WireGuard achar o IP novo).

## 9. Mais VPS de voz (v6.5) — prioridade para o Premium
Pode ter quantas VPS de voz quiser. O servidor escolhe uma para cada sala, e a sala fica inteira nela, para todo mundo se ouvir.
- **Sala nova** vai para a VPS mais folgada (pessoas, CPU e rede).
- **Premium tem prioridade.** Os últimos **20%** de cada VPS ficam só para o Premium. O valor muda no painel › Configurações › "Prioridade do Premium".
  - O Grátis entra enquanto sobra lugar. Quando não sobra, recebe "servidores cheios, tente em instantes".
  - Um Premium que abre uma sala nova sem lugar em nenhuma VPS vai para o Tencent do VYRON, se o plano deixar. A sala volta sozinha para o servidor próprio quando abrir lugar.
- **Ninguém é tirado de uma sala para dar lugar a outro.** Quem já está numa sala sempre consegue voltar para ela.
- **Uma VPS caiu?** As salas dela passam sozinhas para outra, e os apps reconectam em 1–2 s.
- **VPS "só Premium"** (opcional, `--premium`):
  - As salas abertas por Premium vão primeiro para ela.
  - O Grátis só entra lá na sala de um Premium, e se tiver folga.
  - O TURN dela (chamadas de DM) também vai só para o Premium.

### Adicionar
Antes, na Cloudflare, crie `media2.vyronbr.com.br` → IP da VPS nova, com a nuvem **cinza**. Depois:
```bash
# na VPS do SERVIDOR
bash /root/cluster.sh media-add --ip IP_NOVA            # opcionais: --name midia2 --domain media2.vyronbr.com.br --max 300 --premium
scp /root/vyron-cluster.env /root/cluster.sh /root/usage-agent.sh root@IP_NOVA:/root/
ssh root@IP_NOVA "bash /root/cluster.sh media 4"         # o número que o media-add mostrou
bash /root/cluster.sh app                                # o VYRON passa a usar a VPS nova (reinicia o serviço: ~5 s)
```
- **`--max`:** número máximo de pessoas ao mesmo tempo nessa VPS. Com `0` (o padrão), quem decide é a CPU e a rede, pelos limites do painel › Configurações. Para voz, uma VPS de 2 vCPU costuma aguentar de 150 a 300 pessoas.
- **Painel › Uso das VPS › "Servidores de voz":** mostra cada VPS (pessoas, salas, ocupação, "recebendo todos" / "só Premium agora" / "cheio") e permite ajustar sem reiniciar.

### Tirar ou trocar uma VPS de voz sem cortar ninguém
1. No painel › Uso das VPS, marque **"Não receber salas novas"** nela. As salas que já estão lá continuam.
2. Quando ela estiver sem salas: `bash /root/cluster.sh media-remove midia2` e depois `bash /root/cluster.sh app` (na VPS do servidor).
3. `bash /root/cluster.sh media-list` mostra as VPS de voz configuradas.

A 1ª VPS de voz (`midia`) continua a mesma. Se o objetivo for trocá-la, adicione a nova antes, marque a antiga como "não receber salas novas" e só depois troque o IP dela no `init`.

## 10. Banco na Supabase (v6.99) — e a volta para o banco próprio

O banco continua sendo PostgreSQL; só muda o lugar. Os apps não falam com a Supabase: só o servidor.

**Na Supabase (uma vez)**
1. Crie um projeto **novo** na região **South America (São Paulo) – sa-east-1**.
2. Senha do banco **só com letras e números** (o cluster.sh recusa `; " ' $ \` e espaço).
3. **Connect › Session pooler** → copie o endereço (`postgresql://postgres.REF:[SENHA]@aws-0-sa-east-1.pooler.supabase.com:5432/postgres`)
   e troque `[SENHA]` pela senha. **Não use** o "Transaction pooler" (porta 6543).

**Na VPS do SERVIDOR**
```bash
# do seu PC:  scp deploy/cluster.sh deploy/db-move.sh root@IP_SERVIDOR:/root/
sudo bash /root/cluster.sh supabase 'postgresql://postgres.REF:SENHA@aws-0-sa-east-1.pooler.supabase.com:5432/postgres'
sudo bash /root/cluster.sh db-status      # "tabelas abertas para a API: 0"
```
O VYRON fica fora do ar 1–3 minutos. Se a cópia ou a troca falharem, ele volta sozinho para o banco próprio.

**Depois**, no painel da Supabase: **Integrations › Data API → desligar**. Deixe a VPS do banco ligada uns dias
(ela guarda o banco como estava antes da troca); depois pode desligar/cancelar.

**Voltar ao banco próprio**
- `sudo bash /root/cluster.sh db-back` — copia da Supabase para a VPS do banco (que precisa estar ligada, com o
  `cluster.sh db`), guarda antes uma cópia do banco próprio antigo e troca. Nada se perde.
- `sudo bash /root/cluster.sh supabase-off` — volta para o banco próprio **como estava** (sem os dados novos).

**Plano da Supabase:** o grátis tem 500 MB, cota de tráfego, pausa depois de 7 dias sem uso e **não** faz cópia
diária — a nossa cópia (VPS do servidor, 03:30, R2) cobre isso. Para produção, o **Pro** (US$ 25/mês) é o recomendado.
Conexões: o servidor usa no máximo 10 (`--pool=N` no comando para mudar).

## Backups
- **Banco:** `/var/backups/vyron` na VPS do banco, todo dia, 14 dias. Para restaurar: `pg_restore -c -d vyron arquivo.dump` (como usuário postgres).
- **Servidor:** chaves e configurações (`Data`, `/etc/vyron.env`) todo dia em `/var/backups/vyron-app`.
- **Fora das VPS — Cloudflare R2 (v6.11):** tudo é criptografado na VPS antes de sair (o R2 só vê arquivos embaralhados).
  1. Cloudflare → **R2 Object Storage** → ative (pede um cartão, mas os primeiros 10 GB/mês são grátis) → **Create bucket** `vyron-backup` (localização automática).
  2. R2 → **Manage R2 API Tokens** → **Create API token** → permissão **Object Read & Write**, só no bucket `vyron-backup`. Anote **Access Key ID**, **Secret Access Key** e o **Account ID** (aparece na página do R2).
  3. Na VPS do **BANCO**: `sudo bash /root/cluster.sh backup-r2` → cole os dados; deixe a senha da criptografia em branco para criar uma. **Anote a senha que aparecer num lugar fora das VPS** (gerenciador de senhas): sem ela as cópias não abrem.
  4. Na VPS do **SERVIDOR**: `sudo bash cluster.sh backup-r2` → os mesmos dados e a **mesma senha**.
  5. Teste: na do banco `sudo bash /root/cluster.sh backup-test --remote` (baixa a última cópia do R2 e restaura num banco de teste).
  - O que vai: banco (todo dia, guarda 30 dias no R2), chaves/configurações (30 dias) e os anexos dos usuários (espelho; apagados ficam 14 dias em `uploads-old`).
  - O teste de restauração local roda sozinho todo mês (dia 5) e o painel **/admin → Visão geral** avisa (e manda e-mail para a equipe) se a cópia atrasar, falhar ou não sair da VPS.
  - Restaurar do R2 numa VPS nova: `rclone --config /etc/vyron-rclone.conf copy vyron-crypt:vyron/db /tmp/db` (depois de rodar o `backup-r2` com a mesma senha) e `pg_restore -c -d vyron /tmp/db/ARQUIVO.dump`.

## Monitoramento (v6.11)

- `https://SEU-DOMINIO/api/health` responde **200** com tudo ok e **503** com o banco fora (sem detalhes internos). Cadastre esse endereço num monitor grátis (UptimeRobot: monitor HTTP(s), a cada 5 min, aviso por e-mail/Telegram) ou no Cloudflare (Traffic → Health Checks, nos planos que têm).
- O próprio VYRON confere a cada 5 min: banco, disco (avisa com 80% e 90%), cópias de segurança e VPS de voz. Problemas aparecem no topo do painel e vão por e-mail para os donos do site e quem tem a função Técnico (no máximo 1 e-mail a cada 6 h por problema; precisa do e-mail configurado — `cluster.sh mail-test`).

### Desempenho (v6.18)
- **Túnel da Cloudflare por TCP:** `sudo bash cluster.sh tunnel http2` na VPS do servidor (reinicia só o túnel, ~2 s).
  O `cluster.sh app` desta versão já deixa assim. Para voltar ao padrão: `tunnel auto` (ou `tunnel quic`).
- **Consultas mais lentas do banco:** `sudo bash cluster.sh db` desta versão liga a estatística (o banco reinicia em ~2 s uma vez;
  o servidor do VYRON aguenta a piscada). Depois de um tempo de uso: `sudo bash cluster.sh slow-queries` na VPS do banco
  (as 15 que mais gastaram tempo; `--reset` zera para medir de novo).
- O log do serviço (`journalctl -u vyron`) não mostra mais cada consulta ao banco — só avisos e erros.

### Quedas rápidas (v6.17)
Se a rede entre a VPS do servidor e a do banco piscar, o VYRON não trava mais: em ~2 s ele percebe, passa a responder na hora
"instabilidade, tente de novo em alguns segundos" e testa o banco 1 vez por segundo — o primeiro teste que funcionar libera tudo.
Quem já está conectado **continua conectado** (a sessão não cai). Ao voltar, fica UM relatório em Erros ("O banco ficou sem responder por N s")
e o painel mostra o aviso por 24 h.

Para achar a causa (lembre: a VPS está no horário de Brasília):
- `journalctl -u cloudflared --since "HH:MM"` — se o túnel da Cloudflare caiu no mesmo minuto, é a rede da VPS do servidor (provedor);
- `ping -c 200 10.66.0.2` (túnel até o banco) e `mtr -rwc 100 1.1.1.1` (internet) — perda acima de 1% = chamado no provedor com os horários;
- `journalctl --since "HH:MM"` na VPS do banco — calmo lá = o problema foi do lado do servidor;
- túnel da Cloudflare instável com a rede perdendo pacotes: `protocol: http2` na configuração do cloudflared costuma ficar mais estável que o QUIC (UDP).

## Se algo der errado
| Sintoma | Onde olhar |
|---|---|
| Site fora do ar | `systemctl status vyron cloudflared` • `journalctl -u vyron -n 80` |
| "database" nos erros | `cluster.sh status` (WireGuard) na VPS do servidor • `systemctl status postgresql` no banco |
| Voz não conecta | `systemctl status livekit caddy` na mídia • `media.vyronbr.com.br` com nuvem cinza? • painel › Uso das VPS › Servidores de voz |
| "Servidores de voz cheios" | painel › Uso das VPS: todas "só Premium agora"/"cheio"? Adicione uma VPS de voz (`media-add`) ou diminua a reserva do Premium |
| Chamada de DM não liga | `systemctl status coturn` na mídia • portas 3478 e 49160–49400/udp |
| E-mail não chega | `journalctl -u postfix -n 50` • porta 25 • SPF/DKIM/PTR |
| Trancou o SSH | console do provedor (pelo navegador) → `ufw allow 22/tcp` |
