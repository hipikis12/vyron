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
