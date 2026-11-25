# VYRON para Android (v6.90)

O app Android é uma casca do **Capacitor 8** (pasta `VYRON.Mobile`) que abre a versão web do próprio servidor
(`VYRON.Server/wwwroot/app`). Toda mudança na web chega no app na hora, sem publicar app novo.

## Por que Capacitor (e não Tauri)

| | Capacitor 8 | Tauri 2 |
|---|---|---|
| Microfone/câmera no WebView | o Capacitor já pede a permissão do Android quando a página chama `getUserMedia` | precisa de código Kotlin próprio para a 2ª camada de permissão do WebView |
| Ferramentas | Node + Android Studio (o que já usamos na web) | Node + Rust + NDK |
| Abrir o site do servidor | `server.url` com a ponte nativa injetada no início da página | possível, mas a ponte para páginas remotas é mais restrita |

## Como o app abre a web — e por que isso é seguro

* `server.url = https://vyronbr.com.br` (**só o endereço**, sem `/app/`, porta, `?` ou `#`). O servidor já manda `/` para `/app/`.
  Com só o endereço, o Android injeta a ponte do Capacitor pelo `addDocumentStartJavaScript`: a página chega **direto do
  servidor, com a CSP e os outros cabeçalhos de segurança**. Com caminho/porta/`#`, o Capacitor cai no modo antigo, que
  repassa a página sem esses cabeçalhos — o `scripts/patch-android.mjs` recusa esse tipo de endereço.
* A sessão continua no cookie `__Host-vyron` (HttpOnly, Secure, SameSite=Strict) **dentro do WebView**. Nada de token
  no JavaScript nem no app. `CapacitorHttp` e `CapacitorCookies` ficam desligados (o `fetch` é o do próprio WebView).
* A origem das páginas é `https://vyronbr.com.br`, então o anti-CSRF do servidor (cabeçalho `X-Vyron-Version` + origem)
  continua valendo sem mudança nenhuma no servidor.
* **Nenhum segredo no app**: chave do TRTC, chave do JWT, VAPID privada, Mercado Pago… tudo continua só no servidor
  (`/etc/vyron.env`). O CI confere que não entrou nada parecido com segredo no app.
* Sem backup do app (`allowBackup=false` + `dataExtractionRules`): o cookie da sessão não vai para o Google Drive nem
  para outro celular. Trocou de celular → é só entrar de novo.
* Só HTTPS (`networkSecurityConfig`, `usesCleartextTraffic=false`) e só certificados do sistema.
* Links para outros sites (CVV, links do chat) abrem no navegador do celular, fora do app.
* Depurar pelo `chrome://inspect` só funciona no APK de teste (debug); na versão de lançamento fica desligado.
* A ponte nativa só existe nas páginas de `vyronbr.com.br`, e o único recurso nativo próprio é **salvar arquivo em
  Downloads** (v7.58.2; antes Downloads/VYRON) (com limite de tamanho, nome limpo e sem caminho).

## O que já funciona no app (v6.81)

* Tudo da versão web: chat, DMs, servidores, sala de voz, chamadas de voz e vídeo (câmera da frente/traseira).
* Permissão de microfone e câmera do Android pedida na hora de usar.
* Enviar arquivo/foto pelo seletor do Android.
* **Baixar anexos** e "Baixar meus dados": salvos direto em `Download` (v7.58.2; antes `Download/VYRON`), gravados aos poucos (streaming), sem carregar o arquivo inteiro na memória (o WebView não baixa `blob:` sozinho; a página
  manda os bytes para o app em pedaços — a sessão nunca sai do WebView e o anexo é baixado do servidor uma vez só,
  então "some depois de baixado" continua certo).
* Botão **Voltar**: fecha a janela aberta → sai da tela cheia → fecha tópico/painel → volta para a lista de canais →
  minimiza o app (não fecha no meio de uma sala de voz).
* Teclado não cobre o campo de mensagem (Android 15+ de ponta a ponta).
* Sem internet: tela "Sem conexão com o VYRON" com "Tentar de novo".
* **v6.82 — avisos com o app fechado** (Firebase Cloud Messaging): mensagem direta, menção (e resposta/tópico), chamada
  recebida e aviso de sala de voz. Tocar no aviso abre a conversa, o canal na mensagem ou entra na sala. Com o app aberto
  na tela, o Android não mostra o aviso (o próprio app avisa). Abrir a conversa tira os avisos dela da barra.
  Três canais no Android (Mensagens e menções, Chamadas, Salas de voz) — cada pessoa liga/desliga nas configurações.

* **v6.83 — sala de voz e chamada com a tela desligada:** ao entrar numa sala ou chamada aparece o aviso fixo
  "🔊 Sala de voz: …" / "📞 Chamada com …" com o botão **Sair**. Enquanto ele está lá, o Android não congela o app: o som
  continua com a tela apagada ou em outro app (CPU e Wi‑Fi seguros acordados, no máximo 6 h). Tirar o VYRON dos apps
  recentes encerra a sala.
* **v6.83 — chamada recebida de verdade:** com o app fechado ou no bolso, a chamada toca como uma ligação (nome de quem
  liga, **Atender**/**Recusar**, toque repetindo até 35 s) e, com a tela bloqueada, o VYRON abre por cima. Atender já
  entra na chamada; Recusar para o toque (com o app vivo em segundo plano, quem ligou fica sabendo na hora). Se quem
  ligou desistir, o celular para de tocar.

* **v6.94 — tela nativa:** nas salas do servidor próprio a tela do celular vai pelo SDK do LiveKit para Android
  (participante "….tela", como o app do Windows), codificada pelo chip de vídeo (H.264), até 1080p. Nada passa pela página.
  O passe vem do servidor e só publica a tela (1 h); o segredo do LiveKit fica no servidor. Salas no Tencent continuam
  pelo caminho da v6.84. Botão 🔈 na sala e na chamada: **saída do som** (alto-falante, fone, fone com fio, Bluetooth);
  os botões de volume mexem no volume da conversa. O build usa Kotlin e o JitPack (só o grupo `com.github.davidliu`).

* **v6.84 — transmitir a tela do celular** (Android 10+) na sala de voz e na chamada: botão 🖥️ → o Android pergunta
  ("tela inteira" ou "um app só") → todos veem. Aviso fixo "Transmitindo a sua tela" com **Parar**; o ícone de gravação do
  Android aparece na barra. Bloquear a tela para a transmissão (regra do Android). Até 720p e 15–30 quadros por segundo,
  conforme a qualidade escolhida. **Sem o som do celular** por enquanto.
  v6.85: continua com o VYRON em segundo plano e com a tela parada; no celular nunca VP9 e no máximo 720p/30.
  Travou? Ajuda e termos › **Diagnóstico da conexão** › Copiar, e mande o texto ao suporte.
  Como funciona: o Android captura (MediaProjection), cada quadro vai em JPEG para a página por um canal que só existe nas
  páginas do servidor do VYRON, e a página transmite como no PC (LiveKit ou Tencent, sem mudança no servidor).

* **v6.87 — ícone e abertura do VYRON:** ícone adaptativo com o "V" (também o monocromático dos ícones temáticos do
  Android 13+) no lugar do ícone padrão do Capacitor, e tela de abertura escura com o "V". Para trocar o desenho:
  edite `VYRON.Server/wwwroot/shared/vyron-mark.svg` e rode `node tools/android-icons/make-icons.mjs` (precisa do Playwright).

* **v6.88 — vibração leve** ao entrar na sala, atender, mutar, enviar e desligar (a vibração de toque do Android;
  desliga em Configurações › Notificações). Janelas em tela cheia e esqueletos no lugar de "Carregando...".

* **v6.90 — segurança do app:** Configurações › 🔒 Segurança — pedir a digital ou a senha do celular para abrir o
  VYRON (na hora, ou depois de 1/5/15 minutos fora), esconder as conversas na lista de apps recentes e bloquear prints.
  Login, troca de senha e pagamento ficam sempre sem print. Com o app bloqueado, "Atender" uma chamada só funciona
  depois do desbloqueio (a sala e a chamada já em andamento continuam tocando).

**Ainda não (próximas versões):** som do celular junto com a tela, câmera continuar com o app em segundo plano.

### Play Console (antes de publicar a v6.83)
* **Serviço em primeiro plano** (*Conteúdo do app › Serviços em primeiro plano*): declare **Microfone** e **Reprodução
  de mídia** — "Mantém a sala de voz/chamada de voz em andamento quando a pessoa bloqueia a tela ou troca de app; aviso
  fixo com botão Sair; começa só quando a pessoa entra na sala". Grave um vídeo curto entrando numa sala e bloqueando a tela.
* **v6.84 — Serviço em primeiro plano "Projeção de mídia"**: declare também — "Transmite a tela do celular para a sala de
  voz/chamada quando a pessoa toca em Compartilhar tela e aceita a pergunta do Android; aviso fixo com Parar".
* **Intenção de tela cheia** (*Conteúdo do app › Intenções de tela cheia*): o VYRON tem **chamadas de voz/vídeo**, que é
  um dos usos permitidos. Sem a aprovação, o Android 14+ mostra a chamada como aviso flutuante com Atender/Recusar (funciona,
  só não abre por cima da tela bloqueada). A pessoa pode ligar em *Configurações › Apps › VYRON › Intenções de tela cheia*.
* Celulares com economia de bateria agressiva (Xiaomi, Samsung, Motorola…) podem fechar o app mesmo assim: oriente a
  deixar o VYRON "Sem restrições" na bateria se a sala cair com a tela desligada.

## Ligar os avisos (Firebase) — uma vez

São **dois arquivos diferentes**. Não troque um pelo outro:

| Arquivo | O que é | Onde fica |
|---|---|---|
| `google-services.json` | identificadores **públicos** do projeto Firebase (o app precisa para receber) | `VYRON.Mobile/google-services.json` no seu PC (fora do Git) ou o Secret `GOOGLE_SERVICES_JSON_B64` no GitHub |
| conta de serviço (`...-firebase-adminsdk-....json`) | **chave privada** que permite mandar avisos | **só no servidor**: `/opt/vyron/Data/fcm-service-account.json`, `chmod 600`, dono `vyron` |

1. [console.firebase.google.com](https://console.firebase.google.com) → criar projeto (ex.: `vyron`) → **Adicionar app Android**
   com o pacote **`br.com.vyronbr.app`** → baixe o `google-services.json`.
2. App: copie para `VYRON.Mobile/google-services.json` e rode `npm run android:sync` (o script confere o pacote e recusa
   se você colocar a conta de serviço por engano). No GitHub: *Settings → Secrets → Actions* → `GOOGLE_SERVICES_JSON_B64`
   com `[Convert]::ToBase64String([IO.File]::ReadAllBytes("google-services.json"))`.
3. Servidor: Firebase → ⚙ Configurações do projeto → **Contas de serviço** → *Gerar nova chave privada*. Envie o arquivo
   para a VPS do app e:
   ```
   sudo mv ~/vyron-*.json /opt/vyron/Data/fcm-service-account.json
   sudo chown vyron:vyron /opt/vyron/Data/fcm-service-account.json
   sudo chmod 600 /opt/vyron/Data/fcm-service-account.json
   sudo systemctl restart vyron
   ```
   No log deve aparecer `FCM: notificações do app ligadas`. (Outro caminho: `Fcm__CredentialsFile=/caminho` no `/etc/vyron.env`.)
   Apague a cópia do seu PC depois. Se vazar: Firebase → Contas de serviço → apague a chave e gere outra.
4. No app: Configurações › Notificações › **Ligar neste celular** → **Mandar um teste** e feche o app.

Privacidade:
* O aviso mostra quem mandou e o começo da mensagem. Para mandar sem o texto ("Nova mensagem direta"):
  `Fcm__Previews=false` no `/etc/vyron.env`. Na tela bloqueada com senha o Android esconde o conteúdo (visibilidade privada).
* O aparelho fica preso à **sessão de login**: sair da conta naquele celular, encerrar a sessão em "Aparelhos conectados",
  trocar a senha ou "sair de todos" → o celular para de receber na hora. Sessão vencida também não recebe.
* Os Termos (seção 8, Compartilhamento) agora citam o Google/Firebase. Se quiser que todos aceitem de novo, suba
  `Legal:TermsVersion`.

## Gerar o APK

**Pelo GitHub (sem instalar nada):** cada envio roda o job `android` em *Actions*; o APK de teste fica em
*Artifacts → vyron-android-debug*.

**No seu PC** (Node 22+, JDK 21, Android Studio 2025.2.1+):
```
cd VYRON.Mobile
npm install
npm run android:setup      # 1ª vez: cap add android + patch do VYRON (depois: cap sync + patch)
npm run android:open       # abre no Android Studio (▶ para rodar no celular)
npm run android:apk        # ou só gera o APK de teste: android/app/build/outputs/apk/debug/
```
O `package-lock.json` (versões exatas) é criado pelo GitHub na primeira compilação e gravado no branch; depois disso
o CI usa `npm ci`. No seu PC, depois de `git pull`, prefira `npm ci` a `npm install` (mesmas versões do CI).
A pasta `android/` é gerada e não vai para o Git; mudanças nativas ficam em `VYRON.Mobile/native` e no
`scripts/patch-android.mjs`.

Apontar um build para outro servidor (ex.: teste): `VYRON_SERVER_URL=https://teste.vyronbr.com.br npm run android:sync`
(precisa ser https e só o endereço).

## Versão de lançamento assinada (Play Store)

**Jeito fácil (v6.90):** no PowerShell, na pasta do projeto: `.\tools\android-keystore.ps1`. Ele cria a chave em
`Documentos\VYRON-chave\vyron-release.jks` (a senha você digita no keytool), deixa o arquivo só para o seu usuário do
Windows, copia o conteúdo para colar no Secret `VYRON_KEYSTORE_B64` e mostra os outros 3 Secrets. Faça 2 cópias da chave.
Os passos manuais continuam abaixo.

1. Crie a chave **uma vez** e guarde fora do repositório (e com backup! sem ela não dá para atualizar o app na loja):
   ```
   keytool -genkeypair -v -keystore vyron-release.jks -alias vyron -keyalg RSA -keysize 4096 -validity 10000
   ```
2. No seu PC: defina `VYRON_KEYSTORE` (caminho do .jks), `VYRON_KEYSTORE_PASSWORD`, `VYRON_KEY_ALIAS`,
   `VYRON_KEY_PASSWORD` e rode `npm run android:release` (sai o `.aab` e o `.apk`).
3. Ou no GitHub: *Settings → Secrets and variables → Actions* com `VYRON_KEYSTORE_B64` (o .jks em base64:
   `[Convert]::ToBase64String([IO.File]::ReadAllBytes("vyron-release.jks"))` no PowerShell) e as três senhas/alias acima.
   O job `android` passa a gerar *vyron-android-release*.
4. Na Play Console, use a **Assinatura de apps do Google Play** (a chave acima vira só a chave de upload).

**Atenção antes de publicar na Play Store:** o Premium é vendido pelo Mercado Pago. A política de pagamentos do Google
Play exige o faturamento do Google Play (ou um programa de faturamento alternativo aprovado) para assinaturas digitais
vendidas dentro do app. Antes de publicar, confira a política atual para o Brasil — ou esconda a compra do Premium no
app (`VyNative.isApp`) e deixe a assinatura só pelo site. Fora da loja (APK direto pelo /baixar) isso não se aplica.

Versão do app = `version` do `VYRON.Mobile/package.json` (6.81.0 → versionCode 68100). Suba a cada versão nova do app.

## Testar no celular (lista rápida)

- [ ] Entrar, sair, "Lembrar de mim" (fechar e abrir o app)
- [ ] Sala de voz: falar e ouvir; mutar; câmera da frente e traseira
- [ ] Chamada de DM recebida toca com o app aberto
- [ ] Mandar foto pela galeria e pela câmera; baixar um anexo (aparece em Download; teste um arquivo grande com dados móveis)
- [ ] Teclado aberto: o campo de mensagem fica visível
- [ ] Voltar: fecha janela → lista de canais → minimiza
- [ ] Modo avião: aparece "Sem conexão" e o "Tentar de novo" volta quando a internet volta
- [ ] Link externo no chat abre no navegador do celular
- [ ] Avisos: ligar → teste com o app fechado; DM, menção, chamada e sala chegam; tocar abre o lugar certo
- [ ] Sair da conta no celular → mandar DM de outra conta → não chega aviso
- [ ] Sala de voz: bloquear a tela 5 min → continua ouvindo e falando; "Sair" no aviso fixo sai da sala
- [ ] Transmitir a tela: aceitar a pergunta do Android, abrir outro app → quem assiste vê; girar o celular; "Parar" no aviso
- [ ] Chamada com o app fechado e a tela bloqueada → toca como ligação; Atender entra; quem liga desistir → para de tocar
