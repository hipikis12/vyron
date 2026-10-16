# Mandar o servidor para o Ubuntu 24.04 pelo SSH

## Jeito rápido (scripts prontos)

No Windows, na pasta do projeto (PowerShell):
```powershell
.\deploy-server.ps1 -Server usuario@IP_DO_SERVIDOR
```
Isso publica o servidor para Linux (já com o .NET dentro), compacta, envia por `scp` e roda o
`deploy/server-setup.sh` no Ubuntu com `sudo`: cria o usuário `vyron`, a pasta `/opt/vyron`,
o serviço systemd e o arquivo de segredos `/etc/vyron.env`.

Na primeira vez, coloque as chaves do TRTC no servidor:
```bash
ssh usuario@IP_DO_SERVIDOR
sudo nano /etc/vyron.env        # TRTC__SdkAppId e TRTC__SecretKey
sudo systemctl restart vyron
```

Com domínio apontando para o servidor (registro A no DNS), o mesmo comando já liga HTTPS (Caddy):
```powershell
.\deploy-server.ps1 -Server usuario@IP -Domain chat.seudominio.com.br
```
Para enviar também as atualizações do app geradas pelo `publish-release.ps1`: `-WithReleases`.

Atualizar depois = rodar o mesmo comando. Banco, arquivos enviados, Releases, `/etc/vyron.env`
e `appsettings.Production.json` não são apagados, e o banco ganha uma cópia de segurança antes.

## Jeito manual (para entender o que o script faz)

```powershell
# 1) Windows: publicar e compactar
dotnet publish VYRON.Server\VYRON.Server.csproj -c Release -r linux-x64 --self-contained true -o publish\server
tar -czf publish\vyron-server.tgz -C publish\server .

# 2) Windows: enviar
scp publish\vyron-server.tgz deploy\server-setup.sh usuario@IP:/tmp/
```
```bash
# 3) Ubuntu: instalar
ssh usuario@IP
sudo bash /tmp/server-setup.sh /tmp/vyron-server.tgz
```

## Comandos úteis no servidor

```bash
sudo systemctl status vyron          # está rodando?
sudo journalctl -u vyron -f          # logs ao vivo
sudo systemctl restart vyron         # reiniciar
sudo nano /opt/vyron/appsettings.Production.json   # ajustes só deste servidor (ex.: fechar cadastro)
```
Exemplo de `appsettings.Production.json`:
```json
{ "Security": { "AllowRegistration": false } }
```

## Firewall (faça depois de confirmar que o SSH funciona)

```bash
sudo ufw allow OpenSSH        # se o SSH usa outra porta: sudo ufw allow 2222/tcp
sudo ufw allow 80,443/tcp
sudo ufw enable
```
A porta 5080 fica fechada: o servidor só escuta em 127.0.0.1 e quem atende a internet é o Caddy.

**v5.0 — servidor de voz próprio (LiveKit):** o script já libera no ufw `7881/tcp` e `7882/udp`
(e o TURN `3478` e `49160-49400/udp` das DMs). Se o provedor da VPS tiver firewall no painel, libere lá também.
As salas só de áudio exigem domínio com HTTPS (`-Domain`); sem isso elas continuam no Tencent.
Conferir: `sudo systemctl status livekit` e `curl -s http://127.0.0.1:7880` (responde `OK`).

**v5.6 — internet ruim / portas bloqueadas:** quem não alcança o LiveKit pelas portas 7881/7882 passa pelo TURN
(`3478` TCP/UDP e `49160-49400/udp`, as mesmas das DMs). Se nem assim, a sala vai para o Tencent enquanto a pessoa estiver nela.

## Relatórios de erro e testes de carga (v5.6)

- No app (conta administradora): **Configurações › Diagnóstico › Ver erros do servidor** — erros de todos os apps,
  páginas de voz e do servidor, e o estado do servidor agora.
- Administrador = conta nº 1. Outras contas: no `/etc/vyron.env`
  ```
  Diagnostics__AdminUserIds__0=1
  Diagnostics__AdminUserIds__1=7
  ```
  e `sudo systemctl restart vyron`.
- Versão mínima nas salas de voz (opcional): `Clients__MinVersion=5.6.0` no `/etc/vyron.env`.
- Direto no banco (se precisar): `sudo sqlite3 /opt/vyron/Data/vyron.db "select LastAt,Count,Source,Area,Message from ErrorReports order by LastAt desc limit 20"`
- Teste de carga do LiveKit na VPS: `sudo bash /opt/vyron/loadtest-livekit.sh` (ou `escada`).
- Teste de carga do servidor (tempo real/API): `tools/VYRON.LoadTest/README.md`.

## Compilação automática no GitHub (v6.18)
Com o projeto num repositório do GitHub (pode ser privado), cada envio (`git push`) compila o **servidor** e o **app para
Windows** e confere os scripts da web e de instalação — arquivo `.github/workflows/build.yml`. Veja em **Actions** no
GitHub: verde = compilou; vermelho = clique para ver o erro (arquivo e linha). Dá para rodar na hora em
Actions › Compilar VYRON › **Run workflow**. Em repositório privado, o plano grátis do GitHub inclui uma cota mensal de minutos
(o Windows conta em dobro); cada compilação leva poucos minutos.

## Problemas comuns

- **"Permission denied (publickey)"**: o servidor só aceita chave. No Windows: `ssh-keygen` e depois
  `type $env:USERPROFILE\.ssh\id_ed25519.pub | ssh usuario@IP "cat >> ~/.ssh/authorized_keys"` (enquanto ainda tiver acesso por senha).
- **"ssh não é reconhecido"**: Configurações › Aplicativos › Recursos opcionais › adicionar **Cliente OpenSSH**.
- **Resposta diferente de 401 no fim**: veja `sudo journalctl -u vyron -n 50 --no-pager` (geralmente
  SecretKey do TRTC vazia ou porta 5080 já em uso).
- **Salas de voz não conectam (v5.0)**: `sudo journalctl -u livekit -n 30 --no-pager`; portas 7881/tcp e 7882/udp
  abertas no painel do provedor; o domínio tem que estar no `-Domain` do deploy (o app só usa `wss://`).
- **Caddy sem certificado**: o domínio precisa apontar para o IP do servidor e as portas 80/443 abertas.
