# Testes de unidade (C#)

Testes automáticos (xUnit) da lógica do Estúdio que **não depende de tela**. Eles compilam os **mesmos arquivos** do app
(`VYRON/StudioPrompts.cs`, `StudioAI.cs`, `StudioChatSources.cs`), então testam o código de verdade, sem WinForms.

| Arquivo | O que confere |
|---|---|
| `StudioPromptsTests.cs` | prompt da IA: ordem do texto, regras fixas sempre por último, limpeza de nomes/pedido extra, boas-vindas, agradecimento, piada |
| `StudioAiTests.cs` | marca de emoção (`[feliz]`…), nome de modelo, chave do YouTube recusada quando não parece chave |
| `TwitchChatTests.cs` | linhas do IRC → eventos (comentário, bits, inscrições, presente em massa), limite de 40/s, nome do canal |
| `YouTubeChatTests.cs` | link/id/@ → vídeo ou canal; Super Chat, Super Sticker, membros → eventos |
| `KickChatTests.cs` | mensagens do Pusher → eventos (emotes, inscrições, Kicks), número da sala, nome do canal |

Rodar (precisa do .NET 8 SDK; no Windows, Linux ou macOS):

```
dotnet test tests/VYRON.Tests -c Release
```

No GitHub eles rodam no job `servidor-e-app` (veja `.github/workflows/build.yml`). Os testes das páginas (HTML/JavaScript)
ficam em `tools/page-tests/` — veja `docs/TESTES.md` para o mapa completo.

## Como acrescentar um teste

1. Funções puras (texto entra, texto sai) ficam fora de classes que usam tela, janelas ou o Windows — como `StudioPrompts`.
2. Se o arquivo novo só depende de .NET básico, acrescente `<Compile Include="..\..\VYRON\SeuArquivo.cs" Link="App\SeuArquivo.cs" />` em `VYRON.Tests.csproj`.
3. Se ele usa `AppPaths`, o teste já tem uma versão simples em `Stubs.cs` (pasta temporária).
4. Nome do teste em português, dizendo o que deve acontecer: `Comentario_vira_chat_com_o_nome_de_exibicao`.

## Testes do servidor (v7.82)

`tests/VYRON.Server.Tests` usa o **projeto do servidor de verdade** e um **banco de verdade** — hoje cobre o
recebimento do Mercado Pago (`Services/MercadoPagoPayments.cs`): assinatura dos avisos, falhas da API (5xx/429/tempo
esgotado → 503), entrega e estorno **uma vez só** com pedidos em paralelo, valor/moeda, situações atrasadas e a chave de
repetição da preferência. A API do Mercado Pago é de mentira (`FakeMp`), nada sai para a internet.

```
dotnet test tests/VYRON.Server.Tests -c Release                      # SQLite (arquivo temporário por teste)
VYRON_TEST_PG="Host=127.0.0.1;Port=5432;Username=postgres;Password=pg" \
  dotnet test tests/VYRON.Server.Tests -c Release                      # PostgreSQL (um banco novo por teste, apagado no fim)
```

No GitHub: SQLite no job `servidor-e-app` e PostgreSQL no job `supabase`.
