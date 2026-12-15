# Testes do VYRON

Tudo roda sozinho no GitHub (`.github/workflows/build.yml`) a cada envio. Aqui está **o que cada teste protege** e como
rodar no seu PC.

## Mapa

| Camada | Onde | O que protege | Roda no job |
|---|---|---|---|
| Unidade em C# (xUnit) | `tests/VYRON.Tests/` | Prompt da IA, marca de emoção, leitores de chat Twitch/YouTube/Kick, limpeza de nomes e canais | `servidor-e-app` |
| Unidade da página do Estúdio | `tools/page-tests/test_studio_units.py` | Filtro de palavrão, nome falado, texto da voz, o que é pergunta para a IA, configuração da apresentadora | `web` |
| Páginas inteiras (Chromium) | `tools/page-tests/test_pages.py` e vizinhos | Sala, chamada, Estúdio completo (gravar, live, chat, IA, jogos, personagem 3D), celular | `web` |
| Instalação do Estúdio | `tools/packcheck` | O zip do complemento só instala se o SHA-256 bater | `servidor-e-app` |
| Push, criptografia | `tools/pushcheck` | Criptografia do Web Push contra a biblioteca de referência | `push` |
| Voz Piper, tela nativa | `tools/pipercheck`, `tools/nativecheck` | Modelo de voz e módulo de captura | `voz-piper`, `tela-nativa` |
| Servidor | `tools/servercheck/*.py` | Amigos, itens, chamadas, banco, Steam, push do app | `friends`, `push-app`, `supabase` |
| Segurança | `tools/security/`, job `seguranca` | Dependências com falha, rotas sem login, segredos, SQL na mão, `eval` | `seguranca`, `friends` |
| Android | jobs `android`, `android-emulador` | App compila e abre em Android 10 e 15 | `android*` |

## Rodar no seu PC

**C# (precisa do .NET 8 SDK):**
```
dotnet test tests/VYRON.Tests -c Release
```

**Páginas (precisa de Python e Chromium do Playwright):**
```
pip install playwright
python -m playwright install chromium

# testes de unidade da página do Estúdio
mkdir /tmp/studio && cp VYRON/Web/studio.html /tmp/studio/
python tools/page-tests/test_studio_units.py /tmp/studio

# teste completo do Estúdio: precisa dos arquivos do CI (veja o job "web" em build.yml para a lista) 
```

No GitHub, um teste de página falho aparece como anotação em vermelho com a frase do teste (`::error title=Teste de página::…`).

## Como escrever um teste bom aqui

- **Diga o comportamento, em português:** `Super_Chat_vira_presente_proporcional_ao_valor`, "isBlocked: palavrão com números no lugar de letras".
- **Um assunto por teste;** entradas boas **e ruins** (vazio, enorme, caracteres de controle, tipo desconhecido). Quase todo
  bug de chat ao vivo vem de entrada estranha.
- **Sem internet e sem relógio real:** o app de verdade fala com Twitch/Kick/OpenRouter; os testes alimentam o código com
  mensagens de exemplo (copie uma mensagem real de um registro e cole no teste).
- **Espere pela condição, não por tempo:** nos testes das páginas use `until(pg, "condição", ms)`; o servidor do GitHub é
  mais lento que o seu PC (a v7.50 falhou uma vez por causa disso).
- **Segurança é teste:** se a regra é "nunca pedir presente", há um teste que lê o prompt e confere a frase.

## O que ainda NÃO é testado (para quem quiser ajudar)

- Plataformas de verdade (Twitch, YouTube, Kick, TikTok): o ambiente do CI não acessa; só as mensagens de exemplo.
- IA de verdade (o tom das respostas e das piadas).
- Desempenho com GPU e uma live real; o login do TikTok.
- Janelas do WinForms (`*Form.cs`): só compilam; a lógica deveria sair para classes testáveis, como foi feito com `StudioPrompts`.
