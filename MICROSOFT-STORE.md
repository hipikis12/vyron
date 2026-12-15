# VYRON na Microsoft Store (MSIX) — v6.93

O mesmo VYRON do Setup.exe, empacotado como **MSIX**. Na Store:
- a **Store assina** o pacote (não precisa comprar certificado), **hospeda** e **atualiza** sozinha;
- o atualizador do Velopack fica **desligado** nessa versão (em Configurações › "Procurar atualizações" ela avisa
  que é a versão da Store e abre a Store);
- os arquivos do app (configurações, registros, Estúdio, ffmpeg, Piper, TV…) ficam na pasta do pacote:
  `%LocalAppData%\Packages\<família do pacote>\LocalCache\Local\VYRON`. Desinstalar pela Store apaga tudo.
  (A versão do Setup.exe continua em `%LocalAppData%\VYRON`. As duas são separadas: quem instalar as duas
  entra de novo na conta.)
- a regra do Firewall (voz e tela chegando direto) vai dentro do pacote, sem pedir administrador.

## 1. Uma vez: reservar o nome no Partner Center

1. Entre em <https://partner.microsoft.com/dashboard> com a conta Microsoft e crie a conta de desenvolvedor
   (pessoa física é gratuita).
2. **Apps e jogos › Novo produto › Aplicativo MSIX ou PWA** → reserve o nome **VYRON** (ou o que estiver livre).
3. No app criado: **Gerenciamento de produtos › Identidade do produto**. Copie três valores para o
   `msix\store.json`:
   - `Package/Identity/Name` → `identityName`
   - `Package/Identity/Publisher` (começa com `CN=`) → `publisher`
   - `Package/Properties/PublisherDisplayName` → `publisherDisplayName`
   - e o nome reservado → `displayName`

## 2. A cada versão

```powershell
.\publish-release.ps1 -Version 6.93.0 -NoObfuscate -Msix
.\deploy-server.ps1 -Server root@IP_DO_SERVIDOR -WithReleases     # ANTES de enviar à Store (o Estúdio baixa do servidor)
```
O pacote sai em `publish\store\VYRON-6.93.0.0-x64.msix`. No Partner Center: **Envios › Pacotes**, arraste o .msix.
Ele vai **sem assinatura** (a Store assina). A versão da Store é sempre a do app com `.0` no fim.

## Testar no seu PC antes

```powershell
.\publish-release.ps1 -Version 6.93.0 -NoObfuscate -MsixTestSign
# uma vez, PowerShell como administrador (confiar no certificado de teste):
Import-Certificate -FilePath .\publish\store\VYRON-teste.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```
Depois dê dois cliques no `.msix`. Para tirar: Configurações do Windows › Aplicativos › VYRON › Desinstalar.
(Use o teste com o `store.json` de teste ou com o da Store — tanto faz; só o certificado muda.)

O que vale conferir no teste: entrar na conta, sala de voz com tela nativa, câmera, Estúdio (baixar e abrir),
TV, gravação do Estúdio (pasta Vídeos) e "Abrir a pasta dos registros".

## Página da loja (dicas para a revisão)

- **Descrição**: chat, voz, vídeo e transmissão de tela; servidores e amigos.
- **Conteúdo do usuário**: deixe claro que listas de TV (IPTV) são do próprio usuário e que o app não fornece canais.
- **Estúdio com IA**: personagens e vozes só originais ou com licença; vozes clonadas só com o consentimento do dono.
- **Assinatura Premium**: paga pelo site (Mercado Pago). Pelas regras que conheço, apps que não são jogos podem usar o
  próprio meio de pagamento — confira as Políticas da Microsoft Store (seção de compras no app) antes de enviar.
- **Classificação etária**: o questionário da IARC no envio (chat com estranhos → normalmente 12+).
- **Política de privacidade**: o link da página de privacidade do site.

O CI (job **msix**) já gera o pacote, instala com um certificado de teste, abre o VYRON por ele e roda o Kit de
Certificação de Apps do Windows (os avisos aparecem no resumo do GitHub).
