# Página de manutenção na Cloudflare (v7.86)

Quando o servidor do VYRON cai (túnel fora = **erro 1033**, 502, 504, 52x), em vez da tela de erro da Cloudflare aparece a
página **"VYRON fora do ar"**, no visual do VYRON, que confere sozinha a cada 20 s e volta para o VYRON quando ele estiver
no ar. Também serve para **manutenção programada** (um clique no painel). Funciona no **plano grátis** da Cloudflare.

| Quem | O que vê com o servidor fora do ar |
|---|---|
| Site e página do app (navegador, app Android) | a página de manutenção (volta sozinha) |
| App Windows, web e Android (chamadas da API) | o aviso de manutenção que eles já têm (503 + `X-Vyron-Maintenance`, igual à manutenção do servidor) |
| `/api/status` | `maintenance: true` — os apps esperam e entram sozinhos quando o servidor volta |
| Servidor no ar | nada muda: o Worker só repassa (inclusive o tempo real/WebSocket) |

Arquivos desta pasta: `worker.js` (o Worker, com a página dentro), `worker.test.mjs` (testes — rodam no CI),
`wrangler.toml` (só para quem publica pela linha de comando).

---

## 1. Criar o Worker (uns 5 minutos, pelo painel)

1. Cloudflare › **Workers e Pages** (Compute › Workers) › **Criar** › **Worker** (comece pelo "Hello World").
   Nome: `vyron-manutencao` › **Implantar**.
2. **Editar código** › apague tudo › cole o conteúdo de `deploy/cloudflare-manutencao/worker.js` › **Implantar**.
3. **Configurações › Variáveis e segredos** › Adicionar:
   - `CHAVE_ADMIN` — tipo **Segredo**. Uma chave longa só sua (no PowerShell:
     `-join ((48..57)+(97..102) | Get-Random -Count 32 | % {[char]$_})`). Serve para você passar pela manutenção programada.
   - `MANUTENCAO` — tipo Texto, valor `0`.
   - (opcional) `MENSAGEM` e `PREVISAO` — veja o item 4.
4. **Configurações › Domínios e rotas** › **Adicionar › Rota**:
   - Rota `vyronbr.com.br/*` — zona `vyronbr.com.br`.
   - Rota `www.vyronbr.com.br/*` — zona `vyronbr.com.br` (se o www estiver em uso).
   - **Modo de falha: "Falhar aberto" (Fail open)** ← importante: se um dia passar do limite grátis do Worker, o
     site continua funcionando normal (só sem a página de manutenção), em vez de dar erro.
   - **Não** coloque rota em `media.`, `media2.` (voz) nem `arquivos.` (R2): eles não passam pelo túnel.

Pronto. Com o servidor no ar, nada muda para ninguém.

## 2. Testar (sem derrubar o VYRON)

1. No Worker, mude `MANUTENCAO` para `1` › Implantar. Abra https://vyronbr.com.br numa aba anônima: aparece
   **"VYRON em manutenção"**.
2. Abra `https://vyronbr.com.br/?passe=SUA_CHAVE_ADMIN` — você passa direto (cookie por 12 h só no seu navegador).
3. Volte `MANUTENCAO` para `0` › Implantar. Em até 20 s a página da aba anônima volta sozinha para o VYRON.

Teste da queda de verdade (opcional, num horário calmo): na VPS do servidor, `systemctl stop cloudflared` por 1 minuto
→ a página "VYRON fora do ar" aparece no lugar do erro 1033 → `systemctl start cloudflared` → volta sozinho.

## 3. Manutenção programada (ex.: instalar uma versão nova)

1. No Worker: `MANUTENCAO` = `1`, `MENSAGEM` = "Atualizando para a versão 7.86." e, se quiser,
   `PREVISAO` = horário de volta em UTC (Brasília + 3 h), ex.: `2026-12-12T03:30:00Z` › **Implantar**.
2. Faça o deploy no servidor. Use `?passe=SUA_CHAVE_ADMIN` para conferir se ficou tudo certo antes de liberar.
3. `MANUTENCAO` = `0` › Implantar. Todo mundo volta sozinho em até 20 s.

(A manutenção pelo painel /admin do VYRON continua existindo — ela precisa do servidor no ar. A do Worker funciona até
com o servidor desligado.)

## 4. Variáveis

| Variável | Para quê |
|---|---|
| `MANUTENCAO` | `1` liga a página na hora (manutenção programada); `0` = só aparece se o servidor cair |
| `MENSAGEM` | texto da página (vazio = "O servidor do VYRON está fora do ar no momento. Já estamos cuidando disso." / "Estamos atualizando o VYRON. Volta em instantes.") |
| `PREVISAO` | horário de volta em UTC, ex.: `2026-12-12T03:30:00Z` → "Previsão de volta: 12/12 às 00:30 (Brasília)" |
| `CHAVE_ADMIN` | **segredo**; `?passe=CHAVE` deixa você usar o VYRON durante a manutenção programada |

## 5. Custo e limites

- Plano grátis de Workers: **100 mil pedidos por dia** (cada página, script, imagem e chamada da API conta; o tempo real
  conta uma vez por conexão). Com "Falhar aberto", passar do limite não derruba nada.
- Se o VYRON passar disso todo dia: **Workers Paid (US$ 5/mês, 10 milhões de pedidos)**.
- Depois de ligar, confira em /admin (sessões/IPs) que os IPs das pessoas continuam os de verdade.

## 6. Desligar

Workers › `vyron-manutencao` › Domínios e rotas › remova as rotas. O site volta a ser exatamente como antes.
