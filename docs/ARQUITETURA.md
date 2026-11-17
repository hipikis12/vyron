# Arquitetura do VYRON

O VYRON é um "Discord" próprio: chat de texto, salas de voz e vídeo, chamadas, servidores de amigos, jogos e um
**Estúdio** para gravar e fazer lives. Este guia mostra as peças e como elas conversam. Para mexer no Estúdio, continue em
[ESTUDIO.md](ESTUDIO.md); para rodar e criar testes, [TESTES.md](TESTES.md); para contribuir, [../CONTRIBUINDO.md](../CONTRIBUINDO.md).

## Visão geral

```
                      ┌──────────────────────────────┐
  Windows (WinForms)  │  VYRON/        cliente PC    │──┐  páginas HTML/JS dentro de WebView2
                      └──────────────┬───────────────┘  │  (chat, salas, chamadas, Estúdio)
  Celular (Capacitor) │  VYRON.Mobile  app Android   │──┤
                      └──────────────┬───────────────┘  │
  Navegador           │  wwwroot/app   versão web    │──┘
                      └──────────────┬───────────────┘
                                     │  HTTPS (REST) + SignalR (tempo real)
                      ┌──────────────▼───────────────┐
                      │  VYRON.Server  ASP.NET Core  │── SQLite / Supabase (Postgres)
                      └──────────────┬───────────────┘
                                     │  voz e vídeo: LiveKit (e Tencent TRTC como reserva)
```

| Pasta | O que é | Tecnologia |
|---|---|---|
| `VYRON/` | Cliente do Windows: janelas, áudio, captura de tela, Estúdio | C# .NET 8, WinForms, WebView2 |
| `VYRON/Web/` | Páginas que o cliente abre dentro de si (sala, chamada, Estúdio, jogos) | HTML + JavaScript puro |
| `VYRON.Server/` | API, SignalR, banco, anexos, push, loja | ASP.NET Core (.NET 8) |
| `VYRON.Server/wwwroot/` | Versão web e o que é compartilhado com o app (`shared/`) | HTML + JavaScript puro |
| `VYRON.Mobile/` | App Android (empacota a versão web) | Capacitor 8 |
| `VYRON.Desktop/` | Cliente para Linux e macOS: uma janela que abre a versão web do servidor | Electron (Node 22) |
| `tools/` | Ferramentas de conferência do CI e dos testes das páginas | C#, Python, Node |
| `tests/` | Testes de unidade em C# (xUnit) | C# |
| `deploy/`, `*.ps1` | Publicação do servidor e do instalador | PowerShell |
| `historico/` | Notas de cada versão antiga (`VX.YY-CHANGES.txt`) | texto |

## Como as peças conversam

- **Cliente ⇄ servidor:** REST para pedidos comuns e **SignalR** para o que é em tempo real (mensagens, quem está online,
  salas). Login com sessão do servidor; senhas com PBKDF2.
- **Cliente C# ⇄ páginas HTML:** o app abre cada página num WebView2 e troca mensagens JSON
  (`window.chrome.webview.postMessage` da página → `OnWebMessage` no C#; `PostWebMessageAsJson` do C# → página).
  Toda página recebe só o que precisa; **segredos (chaves de IA, YouTube, ElevenLabs, Azure, sessão) ficam do lado do C#.**
- **Voz e vídeo:** LiveKit (SFU) com TURN próprio; o Tencent TRTC entra como alternativa. A captura de tela usa um
  módulo nativo (`livekit_ffi.dll`, fixado por SHA-256).
- **Atualização:** o instalador usa Velopack; o servidor entrega os pacotes em `/updates`. O **Estúdio é um complemento
  à parte** (`studio-pack.zip`), baixado quando a pessoa quer usar, com o SHA-256 gravado dentro do app.

## Onde cada coisa fica (atalhos)

| Quero mexer em… | Vá para |
|---|---|
| Rotas e regras do servidor | `VYRON.Server/Program.cs`, `Services/`, `Hubs/` |
| Janelas e painéis do cliente | `VYRON/*Form.cs`, `ModernPanels.cs`, `ChatHomeForm.cs` |
| Sala de voz / chamada (página) | `VYRON/Web/room.html`, `call.html` |
| **Estúdio** (gravar, live, chat, IA, jogos) | `VYRON/Web/studio.html`, `VYRON/Studio*.cs`, `TikTokChat.cs` — veja [ESTUDIO.md](ESTUDIO.md) |
| Jogos do chat (BOOM, Sumô, Futebol) | `VYRON/Web/boom/` |
| Versão web / celular | `VYRON.Server/wwwroot/app/` |
| Compilação e testes do GitHub | `.github/workflows/build.yml` |

## Versões e histórico

- Número em `VYRON/VYRON.csproj` e `VYRON.Server/VYRON.Server.csproj` (`<Version>`), sempre iguais.
- Cada versão tem um `VX.YY-CHANGES.txt` na raiz (a atual) explicando **o que mudou e por quê**; as antigas vão para `historico/`.
- Cada versão sai de um branch `claude/vX.YY` (ou o nome que o time usar), e o GitHub só fica verde se tudo passar
  (veja [TESTES.md](TESTES.md)).

## Segurança — regras que valem em todo o projeto

Resumo; o texto completo está em [../SEGURANCA.md](../SEGURANCA.md).

- Nenhum segredo na página, no repositório ou em log. Chaves ficam no servidor ou, no PC, criptografadas com DPAPI.
- Texto de fora (chat, nome, link) é limpo e limitado antes de aparecer, ser falado ou ir para a IA.
- Rotas sem login ficam numa lista conferida pelo CI (`tools/security/anonymous-routes.txt`).
- Sem `eval`/`new Function` nas páginas; política de conteúdo (CSP) mínima.
- Dados pessoais só o necessário (CPF só mascarado/hash); menores de 18 não veem o que é restrito.
- A live interativa nunca pede presente nem promete prêmio por presente e se identifica como conteúdo de IA.
