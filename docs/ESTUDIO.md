# Estúdio do VYRON — guia para quem vai mexer no código

O Estúdio grava a tela, transmite ao vivo, lê o chat da live (TikTok, Twitch, YouTube, Kick), fala os comentários, tem
um personagem 3D, uma IA que responde e jogos que o chat joga. **Quase tudo é uma página só** (`VYRON/Web/studio.html`);
o app em C# dá o que a página não consegue (arquivos, janelas, chaves, voz do Windows, ffmpeg).

## Mapa dos arquivos

| Arquivo | Papel |
|---|---|
| `VYRON/Web/studio.html` | A página inteira: painel, canvas de saída, cenas, gravação, ao vivo, chat, voz, IA, jogos. Começa com um **mapa comentado** do que tem em cada bloco |
| `VYRON/StudioForm.cs` | A janela do Estúdio: abre o WebView2, recebe as mensagens da página (`OnWebMessage`) e faz o trabalho do lado do PC |
| `VYRON/StudioChatSources.cs` | Leitores de chat de **Twitch** (IRC), **YouTube** (API v3) e **Kick** (Pusher) → eventos no mesmo formato do TikTok |
| `VYRON/TikTokChat.cs` + `Web/tiktokchat.js` | Janela escondida com a live do TikTok e o script que lê comentários/presentes/seguidores |
| `VYRON/StudioAI.cs` | Chamada ao OpenRouter, chave (DPAPI), contador diário, marca de emoção |
| `VYRON/StudioPrompts.cs` | **Monta o prompt** da IA (pergunta, boas-vindas, agradecimento, piada). Sem dependências: é testado em `tests/` |
| `VYRON/StudioVoice.cs`, `StudioTts.cs` | Voz do Windows e vozes Piper/Azure/ElevenLabs: texto → áudio WAV |
| `VYRON/StudioLive.cs` | Destinos do ao vivo (YouTube, Twitch, Kick, TikTok, Facebook, personalizado) e o ffmpeg que transmite |
| `VYRON/StudioPack.cs`, `StudioPackCore.cs` | O Estúdio como complemento baixado (zip + SHA-256) |
| `VYRON/StudioGiftIcons.cs` | Baixa figurinhas de presente (só dos servidores do TikTok) |
| `VYRON/Web/boom/` | Jogos do chat: BOOM (TikTok), Sumô de Slimes, Futebol 3D (HTML5 em quadro escondido) |
| `VYRON/Web/city/`, `vendor3d.js` | Cidade 3D e bibliotecas 3D (three.js, VRM) |

## Fluxo de um comentário (do chat até a tela e a voz)

```
Plataforma ──► leitor no app (TikTokChat / Twitch / YouTube / Kick)
                  │  limpa e limita (40 eventos/s), põe src = "tiktok|twitch|youtube|kick"
                  ▼
        app → página:  { type: "tt", ev: { kind, name, text, gift, count, diamonds, src } }
                  ▼
        onTT(ev) em studio.html
          kind = "chat"  → hostChat (boas-vindas) → jogos (boomEvent, jgChat) → comandos (!pula…)
                         → pergunta para a IA? (aiQuestion/aiAsk) → lista no vídeo → voz (say)
          kind = "gift"  → ranking/meta → ações do personagem → agradecimento (IA) ou fala fixa
          kind = "follow"→ aceno do personagem → agradecimento (IA) ou fala fixa
```

`ev.kind` é `chat`, `gift` ou `follow`. Presentes de outras plataformas (bits, inscrição, Super Chat, Kicks) viram `gift`
com `diamonds` proporcional ao valor — assim o ranking e os bônus dos jogos funcionam igual em todas.

## Mensagens página ⇄ app

Todas são JSON `{ type: "...", ... }`. Lista tirada do código (se acrescentar uma, atualize esta tabela).

**Página → app** (`OnWebMessage` em `StudioForm.cs`)

| Grupo | `type` |
|---|---|
| Início e configuração | `ready`, `save` (grava o `cfg`), `studioRemove` (tirar o complemento), `programs`, `needBlur`, `logo` |
| Pastas e arquivos | `chooseFolder`, `openFolder`, `bgPick`, `bgClear`, `charPick`, `charClear`, `animAdd`, `animRemove`, `musicAdd`, `musicRemove`, `cityFolder`, `cityFolderClear` |
| Gravação | `recStart`, `recChunk`, `recStop`, `recAbort`, `recording`, `countdown`, `marks` |
| Ao vivo | `destSave`, `destToggle`, `liveStart`, `liveChunk`, `liveStop`, `living`, `liveLog`, `ffmpegDownload`, `ffmpegPick`, `shareRoom` |
| Tela e captura | `pcAudio`, `screenPicked`, `trackCursor`, `inkStart`, `inkStop`, `inkClear`, `inkCfg` |
| Câmera do celular | `phoneStart`, `phoneStop`, `phoneAnswer`, `phoneState` |
| Chat | `ttConnect`, `ttDisconnect`, `ttWindow`, `ttLog`, `srcConnect`, `srcDisconnect`, `srcLog`, `ytKey` (chave só entra), `giftIcon` |
| Voz | `voices`, `tts`, `piperDownload`, `piperVoice`, `elevenKey`, `elevenVoices`, `azureKey` |
| IA | `aiKey` (chave só entra), `ask` (pergunta, boas-vindas, agradecimento ou piada: campo `host.kind`) |

**App → página** (`switch (m.type)` no fim de `studio.html`)

| Grupo | `type` |
|---|---|
| Início | `init` (traz o `cfg` salvo e o que o PC tem), `toast`, `closing`, `hotkey`, `quick`, `folder`, `programs`, `cursor`, `blurReady` |
| Gravação | `recOpened`, `recSaved`, `pcAudioFailed` |
| Ao vivo | `dests`, `destError`, `liveStarted`, `liveStatus`, `liveWarn`, `liveFailed`, `liveEnded`, `liveNeedFfmpeg`, `ffmpegProgress`, `ffmpegReady`, `ffmpegFailed` |
| Chat | `tt` (comentário/presente/seguidor), `ttStatus`, `srcStatus`, `ytKey` (só diz se tem chave) |
| Voz | `voices`, `ttsInfo`, `ttsAudio` (WAV em base64), `piperProgress`, `elevenVoices` |
| IA | `aiKey` (só diz se tem chave), `aiAnswer` (`text`, `emotion`, `error`, `today`) |
| Arquivos | `charModel`, `charNoHandle`, `bgVideo`, `bgNoHandle` |
| Câmera do celular | `phoneQr`, `phoneOffer`, `phoneExpired`, `phoneError` |

> **Regra de ouro:** a página nunca recebe uma chave de volta. `aiKey`, `ytKey`, `elevenKey`, `azureKey` só *entram*;
> o app responde apenas "tem/não tem".

## Adicionar uma plataforma de chat nova

1. Em `StudioChatSources.cs`, crie `class XChatSource : StudioChatSource` com `Src` (`"x"`), `Start()` e uma função que
   transforma cada mensagem crua em `Emit(new JsonObject { ["kind"]="chat", ["name"]=…, ["text"]=… })`.
   Use `Clean(texto, tamanho)`. Presentes: `["kind"]="gift"` com `gift`, `count`, `diamonds` (500 ≈ uma inscrição).
2. Em `StudioForm.cs`, acrescente a plataforma em `SourceConnect`, `GetSource` e `SetSource`.
3. Em `studio.html`, acrescente em `SRC`, `SRC_ICON`, na UI (`srcUi`) e em `fix748` (config).
4. **Testes:** em `tests/VYRON.Tests/` um arquivo `XChatTests.cs` com mensagens reais de exemplo; em `test_pages.py` o
   caso "mostra a situação" e "comentário aparece no vídeo".
5. Nota na `VX.YY-CHANGES.txt` dizendo se é caminho oficial ou não (Kick, por exemplo, **não é oficial** e pode quebrar).

## IA: pergunta, boas-vindas, agradecimento e piada

- A página decide **quando** (limites por minuto/dia, fila, silêncio do chat — `aiAsk`, `hostTick`) e manda `ask`.
- O app decide **o quê**: `StudioPrompts.Build` junta instrução do personagem + tom + canal + pedido extra e, **por último**,
  as regras fixas (sem política/religião/saúde, sem pedir presente, diz que é IA, marca de emoção). Nomes de espectadores
  são limpos (só letras, números, espaço e `. _ -`).
- A resposta volta em `aiAnswer`; a página fala (`say`) e mostra o cartão no vídeo.
- Para mudar o jeito da apresentadora, edite `AI_PERSONA` (padrão) em `studio.html` e/ou os textos de `StudioPrompts.cs`
  — e **atualize os testes** em `tests/VYRON.Tests/StudioPromptsTests.cs`.

## Jogos do chat

A página abre `boom/tiktok.html`, `sumo.html` ou `futebol.html` num `iframe` escondido (1 px). Como o navegador não
anima um quadro escondido, `boom/tiktok-boot.js` troca `requestAnimationFrame` por uma fila que o Estúdio dispara a cada
quadro (`__vyFrame()`); o desenho do jogo é copiado para o vídeo e o som entra na mistura (`__vyBoomAudio`).
Ligação com o Estúdio (igual nos três jogos): `window.BoomTikTok.event / setConfig / demo / statusText / state` e
`window.BoomArenaGame.tiktok.status`.

## Antes de enviar uma mudança

1. `dotnet test tests/VYRON.Tests -c Release` (se mexeu em C#).
2. Testes das páginas (`tools/page-tests`, veja [TESTES.md](TESTES.md)).
3. Nova versão: `VX.YY-CHANGES.txt`, `<Version>` nos dois `.csproj`, branch novo, CI verde.
