# Jogos no VYRON (v7.43)

Jogos de navegador hospedados **na sua VPS de jogos** (com o banco de dados dela) abrem **no meio do VYRON** —
web, app Android e app do Windows — numa janela isolada (iframe com `sandbox`). O jogo:

- **não** lê a página do VYRON, **não** vê a sessão, o e-mail nem o id real da conta;
- recebe um **passe** (JWT ES256, 5 min) com o id da pessoa **só para aquele jogo** (`pid`), nome, foto e a partida;
- mexe em **pérolas só de servidor para servidor**, com a **chave do jogo** (só o hash fica no VYRON).

## 1. Cadastrar o jogo

`/admin › 🕹️ Jogos › + Novo jogo`: endereço curto (ex.: `rodada`), nome, endereço **https://** do jogo, o que ele pode
usar (sala, dar pérolas, cobrar pérolas) e os limites. A **chave do servidor do jogo** aparece **uma vez**: guarde só
no servidor do jogo (variável de ambiente). "Chave nova" troca na hora (a antiga para de valer).

Só endereços de jogos **ligados** entram na regra de segurança da página do VYRON (CSP `frame-src`).

## 2. Na página do jogo

```html
<script src="vyron-games.js"></script>
<script>
  const v = await VyronGames.connect();   // { ticket, me: {pid, name, avatarUrl}, instance, room, balance, allowance, canSpend, canEarn }
  // mande v.ticket para o SEU servidor
  VyronGames.on("participants", list => …);   // [{ pid, name, avatarUrl, muted, me }] — quem está na sala de voz
  VyronGames.on("ticket", t => …);            // passe novo a cada 4 min
  VyronGames.on("balance", b => …);           // saldo de pérolas
</script>
```

- `instance`: o código da **partida**. Jogo aberto **com a sala de voz** → todos daquela sala recebem o **mesmo**
  `instance` (use como sala/lobby do seu servidor de tempo real). Aberto sozinho → `solo-…` único.
- Confira as origens oficiais em `VYRON_ORIGINS` no começo do `vyron-games.js`.

## 3. No servidor do jogo: conferir o passe

- Chave pública: `GET https://vyronbr.com.br/.well-known/vyron-games-jwks.json` (guarde por 1 h; troque se aparecer outro `kid`).
- Confira: `alg = ES256`, assinatura, `iss = "vyron"`, `aud = <endereço curto do jogo>`, `exp`/`nbf`.
- `sub` = `pid` (id da pessoa neste jogo). `name`, `avatar`, `instance`, `room` (`"1"` = com a sala).
- Exemplo completo sem dependências (Node 20): `exemplo/server.mjs`.

## 4. Pérolas (servidor → VYRON)

Todas com `Authorization: Bearer <chave do jogo>` e JSON. Limite: 600 pedidos/min por jogo.

| Pedido | O quê |
|---|---|
| `GET /api/game-server/me` | o jogo e as permissões |
| `GET /api/game-server/players/{pid}` | `balance`, `allowance` (limite diário autorizado), `spentToday`, `earnedToday`, `earnLeftToday` |
| `POST /api/game-server/spend` `{pid, amount, ref, reason}` | **cobrar** |
| `POST /api/game-server/earn` `{pid, amount, ref, reason}` | **dar** (até o limite diário por pessoa do painel; acima, `status: "limit"`/`"partial"`) |
| `GET /api/game-server/requests/{code}` | situação de uma cobrança que pediu confirmação |

- **`ref`**: código único da operação (4 a 80 caracteres). **Mandar o mesmo `ref` de novo não cobra/paga de novo**
  (resposta `repeated: true`) — use isso para repetir com segurança quando a rede falhar.
- **Cobrança constante sem incomodar:** na primeira vez, o VYRON pergunta à pessoa até quanto o jogo pode gastar
  **por dia sem perguntar** (a sugestão vem do painel). Dentro desse limite, `spend` desconta **na hora**
  (`status: "ok"`, `balance`).
- **Acima do limite** (ou "sempre perguntar"): `202 { status: "needs_approval", request: "r…" }`. Na página do jogo:
  `const r = await VyronGames.confirmSpend(request)` → o VYRON mostra "Usar N pérolas?" **na tela dele** (o jogo não
  consegue clicar por ela). Depois **o servidor** confere `GET /requests/{code}` = `approved` antes de entregar.
  O pedido vale 10 min.
- Erros: `402` pérolas insuficientes, `400` quantidade/ref, `403` permissão desligada no painel, `404` jogador, `401` chave.
- Tudo aparece no extrato de pérolas da pessoa como "🎮 <jogo>: <motivo>".

## Regras

- Nada de caixa-surpresa paga com pérolas: o que se compra com pérolas tem resultado **fixo e conhecido** antes de pagar.
  Sorteio só no que é **de graça** (como no exemplo: a rodada é grátis e o prêmio vem pelo `earn`; a dica custa 5 e é
  sempre a mesma coisa).
- Quem decide prêmio e preço é o **servidor do jogo**, nunca o navegador.
- A chave do jogo nunca vai para a página, o app ou o GitHub.
