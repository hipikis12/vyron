# VYRON — Guia de segurança para colocar no ar (v3.5)

O código já vem com as proteções ligadas (veja `V3.5-CHANGES.txt`). Este guia é o que **você** precisa fazer no servidor Linux.

## 1. Segredos (nunca no Git, nunca no app)

| Segredo | Onde fica | Observação |
|---|---|---|
| Chave do JWT | `Data/jwt.key` (gerada sozinha na 1ª execução) ou variável `Jwt__Key` | Se vazar, qualquer um cria login falso. Trocar = todo mundo precisa entrar de novo. |
| TRTC SecretKey | variável `TRTC__SecretKey` | **Só no servidor.** A versão Release do app não tem mais o "modo de teste" com SecretKey. |
| TRTC SdkAppId | variável `TRTC__SdkAppId` | Não é secreto, mas mantenha junto. |
| Chave de assinatura do app Android (v6.90) | **Só no seu PC** (`tools/android-keystore.ps1`) e nos Secrets do GitHub (`VYRON_KEYSTORE_B64` + senhas) | Nunca no Git nem no servidor. Duas cópias guardadas. Com a Assinatura de apps do Google Play ela é só a chave de envio (o Google deixa trocar se perder). |
| Conta de serviço do Firebase (v6.82) | `Data/fcm-service-account.json` (600) ou `Fcm__CredentialsFile` | **Só no servidor.** Manda avisos para o app Android. O app usa só o `google-services.json` (público). Se vazar: apague a chave no Firebase e gere outra. |

Exemplo (systemd, arquivo `/etc/vyron.env`, permissão 600, dono root):
```
TRTC__SdkAppId=1400000000
TRTC__SecretKey=coloque-a-chave-aqui
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:5080
```
Com `ASPNETCORE_URLS=http://127.0.0.1:5080` o servidor só escuta localmente: quem fala com a internet é o Caddy.

## 2. HTTPS com Caddy (certificado grátis e automático)

`/etc/caddy/Caddyfile`:
```
chat.seudominio.com.br {
    encode zstd gzip
    reverse_proxy 127.0.0.1:5080
    request_body {
        max_size 520MB
    }
}
```
Depois mude no app `ServerConfig.cs` → `Url = "https://chat.seudominio.com.br"` e gere uma versão nova.
O Caddy roda na mesma máquina, então o servidor já confia nos cabeçalhos `X-Forwarded-*` dele.
Se o proxy ficar em outra máquina/contêiner, coloque o IP dele em `Security:TrustedProxies`.

## 3. Serviço com o mínimo de permissões (systemd)

`/etc/systemd/system/vyron.service`:
```
[Unit]
Description=VYRON Server
After=network.target

[Service]
User=vyron
WorkingDirectory=/opt/vyron
ExecStart=/opt/vyron/VYRON.Server
EnvironmentFile=/etc/vyron.env
Restart=always
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=/opt/vyron/Data /opt/vyron/Uploads /opt/vyron/Releases

[Install]
WantedBy=multi-user.target
```
```
sudo useradd --system --no-create-home vyron
sudo chown -R vyron:vyron /opt/vyron
sudo chmod 700 /opt/vyron/Data
sudo systemctl enable --now vyron
```

## 4. Firewall

```
sudo ufw default deny incoming
sudo ufw allow OpenSSH
sudo ufw allow 80,443/tcp
sudo ufw enable
```
A porta 5080 **não** fica aberta para fora. O áudio/vídeo passa pela nuvem do TRTC, não pelo seu servidor.

SSH: use chave em vez de senha (`PasswordAuthentication no` em `/etc/ssh/sshd_config`) e, se quiser, `fail2ban`.

## 5. Backup (diário)

O que importa: `Data/` (banco + jwt.key) e `Uploads/`.
```
# /etc/cron.daily/vyron-backup
#!/bin/sh
D=/var/backups/vyron/$(date +%F); mkdir -p $D
sqlite3 /opt/vyron/Data/vyron.db ".backup '$D/vyron.db'"
cp /opt/vyron/Data/jwt.key $D/
tar czf $D/uploads.tgz -C /opt/vyron Uploads
find /var/backups/vyron -maxdepth 1 -mtime +14 -exec rm -rf {} \;
```
Guarde uma cópia fora do servidor (outro provedor, Google Drive, etc.).

## 6. Ajustes no appsettings.json

- `Security:AllowRegistration` — `false` fecha o cadastro (comunidade só por convite de contas criadas por você).
- `Security:BlockedExtensions` — extensões recusadas no upload.
- `Jwt:ExpiryHours` — validade do login (padrão 168 h = 7 dias). A sessão também cai na hora ao trocar a senha ou usar "Sair de todos os dispositivos".
- `Storage:MaxUploadMB` — tamanho máximo por arquivo.
- v6.2: `Security:RequireBirthDate` / `Security:MinAge` (13) — data de nascimento e idade mínima no cadastro.
- v6.2: `Security:RegistrationsPerIpPerDay` (5) — contas novas por IP por dia.
- v6.2: `Security:AdminRequireUnlock` (true) — o painel /admin pede a senha de novo (e o código de 2 etapas) e fica liberado 30 min por sessão.
- v6.2: `Security:AdminAllowedIps` — lista de redes que podem usar o painel (vazio = qualquer uma). No /etc/vyron.env: `Security__AdminAllowedIps__0=189.40.0.0/16`.
- v6.2: `Legal:Controller`, `Legal:ContactEmail`, `Legal:DpoName`, `Legal:SecurityContact` — aparecem nos Termos e em `/.well-known/security.txt`.

## 6.1 O que o VYRON já faz sozinho (v6.2)

- **Sessões:** cada login vira uma sessão (aparelho) que a pessoa vê e encerra; a versão web guarda o login num cookie `__Host-vyron`
  HttpOnly + Secure + SameSite=Strict (um script injetado não consegue ler) e todo pedido que muda algo exige o cabeçalho `X-Vyron-Version`
  e a mesma origem (anti-CSRF). O tempo real só aceita o cookie vindo do próprio site.
- **Cabeçalhos:** CSP restrita (sem script de fora, `connect-src` só o site e o LiveKit), HSTS, `X-Frame-Options: DENY`, `nosniff`,
- **v6.95 — avisos da CSP:** o que a CSP barra vai para os relatórios de erro do painel (origem "Segurança (CSP)", sem ?consulta nem #fragmento). Regra seguinte só avisando: nenhum `<style>` embutido (`style-src-elem 'self'`); passa a valer quando os avisos ficarem limpos.
  `Referrer-Policy: no-referrer`, `Cross-Origin-Opener-Policy`, `Permissions-Policy`, sem cabeçalho `Server`, API sem cache.
- **Limites:** login 10/min por IP, contas novas por IP/dia, escrita, envio, admin, desbloqueio do admin, exportar dados e 60 chamadas/10 s por conexão no tempo real.
- **Entradas:** caracteres de controle e de direção do texto (usados para disfarçar nomes e links) são removidos de tudo que chega.
  SQL só pelo Entity Framework com parâmetros; o servidor nunca devolve HTML com texto do usuário; app e web escapam tudo.
- **Admin:** desbloqueio com senha + TOTP (Google/Microsoft Authenticator), 5 erros = 15 min bloqueado, lista de IPs opcional,
  registro de cada ação (1 ano). Apagar relatórios de erro também exige o painel desbloqueado.
- **Páginas:** 404 no estilo do VYRON, `robots.txt` (não indexa admin/API) e `/.well-known/security.txt`.

## 7. LGPD (resumo prático, não é aconselhamento jurídico)

- Os **Termos de uso** (seção 8) já dizem o que é guardado, a base legal, por quanto tempo e com quem é compartilhado. Preencha o
  controlador e o contato do encarregado em `/etc/vyron.env` (`Legal__Controller`, `Legal__ContactEmail`, `Legal__DpoName`).
- **Direitos do titular (art. 18)** pelo próprio app/web: baixar os dados (JSON) e excluir a conta (apaga os dados pessoais na hora;
  mensagens ficam como "usuário excluído"; pagamentos e registro de acesso ficam só pelo prazo legal).
- **Marco Civil (art. 15):** IP completo + porta + data/hora de cada login ficam na tabela `AccessLog` por 6 meses (apagados sozinhos).
  Entregue só com ordem judicial. Sessões guardam só a rede (/24) e sessões antigas somem em 30 dias.
- **Idade mínima** 13 anos conferida no cadastro pela data de nascimento (que não aparece para ninguém).
- Não colete o que não precisa (o app não pede telefone, CPF ou endereço).

## 7.1 Webhooks e bots (v5.7)

- A URL do webhook é uma senha: quem tiver a URL consegue postar no canal. O servidor guarda só o hash (SHA-256);
  se vazar, use **Gerar nova URL** nas Integrações do canal.
- Bots só recebem comandos em endereços `https` públicos (nunca a rede interna da VPS) e cada envio é assinado
  (cabeçalho `X-Vyron-Signature`, HMAC-SHA256). Confira a assinatura no seu bot (exemplo em `WEBHOOKS.md`).
- Criar, editar, gerar URL e excluir webhooks fica no registro de auditoria do servidor.

## 8. Checklist antes de abrir para o público

- [ ] HTTPS funcionando e `ServerConfig.Url` com `https://`
- [ ] `TRTC__SecretKey` só no servidor; `Data/jwt.key` com permissão 600
- [ ] Porta 5080 fechada no firewall; SSH só com chave
- [ ] Backup diário testado (restaure uma vez para ter certeza)
- [ ] App publicado em **Release** (`publish-release.ps1` já faz isso)
- [ ] Verificação em duas etapas ligada no painel (/admin › 🔐 Segurança)
- [ ] `Legal__Controller`, `Legal__ContactEmail` e `Legal__DpoName` preenchidos em /etc/vyron.env

## v6.98 — Checklist dos 20 itens de segurança antes de lançar

| # | Item | Como está no VYRON |
|---|------|--------------------|
| 1 | Esconder chaves de API | Nenhuma chave na página nem no APK: TRTC, LiveKit, FCM, Mercado Pago, JWT só no servidor (`/etc/vyron.env`, `Data/`). O app recebe só passes curtos assinados pelo servidor. O GitHub barra segredo no código (job `seguranca`). |
| 2 | Limpar segredos do git | Histórico inteiro (todos os branches) conferido na v6.98: nenhuma chave privada, token, keystore, `.env` ou `google-services.json` versionado. Keystore e Firebase só nos Secrets do GitHub. |
| 3 | Chave pública do banco | Não se aplica: o banco (SQLite/PostgreSQL) não fica exposto — só o servidor fala com ele; a página e os apps só usam a API. |
| 4 | RLS (segurança por linha) | Feito na API: cada rota confere se você é membro do servidor, tem acesso ao canal privado ou participa da conversa (`ServerPermissionService`, `CanAccessChannel`, `Conversation`). |
| 5 | Criptografia de dados | HTTPS (TLS) sempre; senhas com bcrypt; segredo do 2FA do admin cifrado (`SecretBox`); cookie de sessão sem o token no navegador; `Data/` com acesso só do serviço (`chmod 700`), `vyron.env` `600`; backup do app desligado no Android. |
| 6 | Autenticação no servidor | JWT/cookie validados no servidor; sessões revogáveis (sair de todos os aparelhos); nada de "logado" decidido pela página. |
| 7 | Restringir acessos | Toda rota exige login, menos uma lista conferida. **Novo:** o GitHub gera a lista real das rotas sem login e compara com `tools/security/anonymous-routes.txt` — rota aberta sem querer derruba o build. Painel admin com desbloqueio por senha + código. |
| 8 | Bloquear mass assignment | A API só recebe DTOs (`record`) com os campos permitidos; **novo:** o GitHub barra entidade do banco como entrada de rota. |
| 9 | Proteger cookies | `__Host-vyron`: `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`; anti-CSRF (cabeçalho próprio + mesma origem). |
| 10 | Hash nas senhas | bcrypt com fator configurável; senhas antigas ganham o fator novo no login; mesma demora quando a conta não existe. |
| 11 | Rate limit | Geral 600/min por pessoa/IP + limites próprios: login/cadastro, contas por IP por dia, mensagens, envios, relatórios, desafio anti-robô. Conta bloqueada 15 min após 5 senhas erradas. |
| 12 | Proteção contra robôs | **Novo:** cadastro com desafio de trabalho (SHA-256, `Security:RegisterPowBits`, padrão 16 ≈ 1 s no celular, vale 5 min e uma vez) + campo-isca invisível. Soma-se ao limite de contas por IP. Sem serviço de fora, sem rastrear ninguém. |
| 13 | Queries parametrizadas | Entity Framework (sempre parametrizado); SQL na mão só nas migrações com texto fixo. **Novo:** o GitHub barra SQL montado com interpolação. |
| 14 | Validação das entradas | Tamanho máximo de mensagem, nomes, bio, e-mail, senha; filtro de caracteres de controle/direção em todo texto (`InputSanitizer`); tipos de arquivo pela assinatura (não pelo nome). |
| 15 | Vazamento de conteúdo | Erros sem pilha para o usuário; relatórios sem conteúdo de mensagem; CSP avisa o painel do que barrar (v6.95); `X-Content-Type-Options: nosniff`; arquivos baixados como anexo. |
| 16 | Restringir uploads | Limite de tamanho por plano, extensões perigosas bloqueadas, imagens conferidas pelos primeiros bytes, nome aleatório no disco, tipo seguro na resposta. |
| 17 | Respostas da API | Só o necessário: e-mail, nascimento e hash nunca saem nas listas/perfis; busca de pessoas não revela quem não tem nada em comum com você. |
| 18 | Cabeçalhos de segurança | CSP, HSTS, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, COOP/CORP, `Permissions-Policy`. |
| 19 | Forçar HTTPS | Caddy com certificado e redireciona http→https; HSTS; app Android só https (`cleartext=false`, network security config). |
| 20 | Scan de dependências | **Novo:** job `seguranca` (NuGet `--vulnerable` e `npm audit`: grave/crítica derruba o build) e Dependabot semanal (NuGet, npm, Actions). |
