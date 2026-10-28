# VYRON para Android (v6.81)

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
  Downloads/VYRON** (com limite de tamanho, nome limpo e sem caminho).

## O que já funciona no app (v6.81)

* Tudo da versão web: chat, DMs, servidores, sala de voz, chamadas de voz e vídeo (câmera da frente/traseira).
* Permissão de microfone e câmera do Android pedida na hora de usar.
* Enviar arquivo/foto pelo seletor do Android.
* **Baixar anexos** e "Baixar meus dados": salvos em `Download/VYRON` (o WebView não baixa `blob:` sozinho; a página
  manda os bytes para o app em pedaços — a sessão nunca sai do WebView e o anexo é baixado do servidor uma vez só,
  então "some depois de baixado" continua certo).
* Botão **Voltar**: fecha a janela aberta → sai da tela cheia → fecha tópico/painel → volta para a lista de canais →
  minimiza o app (não fecha no meio de uma sala de voz).
* Teclado não cobre o campo de mensagem (Android 15+ de ponta a ponta).
* Sem internet: tela "Sem conexão com o VYRON" com "Tentar de novo".

**Ainda não (próximas versões):** notificações com o app fechado (FCM — a chave da conta de serviço vai ficar só no
servidor), sala de voz continuar com a tela desligada por muito tempo (serviço em primeiro plano de microfone),
transmitir a tela do celular.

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
Depois do primeiro `npm install`, **envie o `package-lock.json`** para o Git (versões travadas no CI também).
A pasta `android/` é gerada e não vai para o Git; mudanças nativas ficam em `VYRON.Mobile/native` e no
`scripts/patch-android.mjs`.

Apontar um build para outro servidor (ex.: teste): `VYRON_SERVER_URL=https://teste.vyronbr.com.br npm run android:sync`
(precisa ser https e só o endereço).

## Versão de lançamento assinada (Play Store)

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
- [ ] Mandar foto pela galeria e pela câmera; baixar um anexo (aparece em Download/VYRON)
- [ ] Teclado aberto: o campo de mensagem fica visível
- [ ] Voltar: fecha janela → lista de canais → minimiza
- [ ] Modo avião: aparece "Sem conexão" e o "Tentar de novo" volta quando a internet volta
- [ ] Link externo no chat abre no navegador do celular
