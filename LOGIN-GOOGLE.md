# Entrar com Google (versão web v7.77 e app do Windows v7.78)

O botão **"Entrar com Google"** aparece na tela de entrar/cadastrar da **versão web** e do **app do Windows** quando o
servidor tem as chaves do Google. O app Android continua com o login dele por enquanto.

**App do Windows (v7.78):** não precisa de nenhuma configuração a mais no Google — ele usa o MESMO cliente "Aplicativo da Web".
O app abre o navegador do sistema, o Google volta para o servidor (o mesmo `/api/auth/google/callback`) e o servidor manda o
navegador para um endereço local só do app (`http://127.0.0.1:porta/google`) com um código de uso único (2 min) que só vale
junto do verificador secreto do app (PKCE). A senha do Google nunca passa pelo app.

## 1. Google Cloud (uma vez)
1. https://console.cloud.google.com → crie um projeto (ex.: **VYRON**).
2. **APIs e serviços › Tela de consentimento OAuth** (ou *Google Auth Platform › Branding*):
   - Tipo de usuário: **Externo**. Nome do app: **VYRON**, e-mail de suporte, logotipo (opcional).
   - Domínios autorizados: `vyronbr.com.br`. Página inicial `https://vyronbr.com.br`, privacidade e termos
     `https://vyronbr.com.br/termos/`.
   - Escopos: só `openid`, `.../auth/userinfo.email` e `.../auth/userinfo.profile` (não precisam de verificação do Google).
   - **Publicar o app** (*Publishing status: In production*). Em "Testing", só os e-mails de teste conseguem entrar.
3. **APIs e serviços › Credenciais › Criar credenciais › ID do cliente OAuth**:
   - Tipo: **Aplicativo da Web**. Nome: `VYRON web`.
   - Origens JavaScript autorizadas: `https://vyronbr.com.br`
   - URIs de redirecionamento autorizados: **`https://vyronbr.com.br/api/auth/google/callback`** (exatamente assim).
   - Copie o **ID do cliente** e a **Chave secreta do cliente**.

## 2. Servidor
No `/etc/vyron.env` (com `nano`), no fim:
```
Google__ClientId=1234567890-xxxxxxxx.apps.googleusercontent.com
Google__ClientSecret=GOCSPX-xxxxxxxx
```
`App__PublicUrl=https://vyronbr.com.br` também precisa estar lá (o endereço de volta é montado com ele).
Depois: `systemctl restart vyron`. Desligar sem apagar as chaves: `Google__Enabled=false`.

## 3. Como funciona (segurança)
- Código de autorização com **PKCE (S256)**, **state** amarrado ao navegador por cookie cifrado (impede login forçado) e
  **nonce** (impede reaproveitar token). O código é trocado no Google pelo servidor, com a chave secreta.
- O `id_token` é conferido: assinatura RS256 com as chaves públicas do Google, emissor, público (o nosso Client ID), validade,
  nonce e **e-mail verificado pelo Google** (conta Google com e-mail não verificado não entra).
- A conta fica ligada pelo **"sub"** do Google (não muda nem se o e-mail mudar), não pelo e-mail.
- **Juntar contas:** se já existe conta do VYRON com o mesmo e-mail, só junta se o e-mail estiver **confirmado no VYRON** e
  verificado no Google. A pessoa recebe um e-mail de aviso. E-mail ainda não confirmado no VYRON → **não junta** (proteção
  contra quem cadastra o e-mail de outra pessoa antes); a mensagem explica como entrar com senha, confirmar e conectar.
- Conta nova pelo Google: escolhe o nome de usuário, informa a data de nascimento (idade mínima) e aceita os termos; o e-mail
  já nasce confirmado; a senha é aleatória (para ter senha: "Esqueci a senha").
- Configurações › Minha conta: **Conectar Google** (conta logada) e **Desconectar** (pede a senha; e-mail de aviso).
- Excluir a conta apaga a ligação com o Google.

## No app Android (v7.79)

O Google não deixa entrar pelo navegador embutido de apps (erro `disallowed_useragent`). No app, o botão abre o login numa
**aba do Chrome**. **Não precisa configurar nada novo no Google Cloud nem no Firebase**: a volta do Google continua sendo o
mesmo `/api/auth/google/callback` já cadastrado para a web.

Como funciona (o mesmo começo do app do Windows, com `target=android`):
1. A página do app cria um segredo de uso único (verificador) que nunca sai dela e abre, na aba do Chrome,
   `GET /api/auth/google/app?target=android&ac=<resumo S256>` — o fluxo fica amarrado àquela aba (cookie do fluxo).
2. Na volta, o servidor **não** cria sessão no Chrome: guarda o resultado por 2 minutos com um código de uso único e abre o
   app por `intent://google…#Intent;scheme=vyron;package=br.com.vyronbr.app;end` (só o app do VYRON abre).
3. A página do app troca código + verificador pela sessão em `POST /api/auth/google/app-exchange` (cookie, como no login
   normal). Conta nova: a página mostra a mesma tela de completar o cadastro da web. Sem o verificador, o código não vale.
4. "Conectar Google" numa conta logada: `POST /link` com `{ app: "android" }` devolve o começo com um bilhete cifrado de
   2 minutos daquela conta (a aba do Chrome não tem a sessão do app).

As regras de quem entra são as mesmas da web. O pacote do app pode ser trocado em `Android__Package` (padrão `br.com.vyronbr.app`).
