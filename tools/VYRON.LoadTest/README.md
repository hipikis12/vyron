# VYRON — teste de carga e de internet ruim (v5.6)

Ferramenta de linha de comando que cria várias contas de teste ("robôs"), coloca todas numa sala de voz e
estressa o servidor do jeito que os apps fazem de verdade. Mede o tempo de cada operação e confere se o
servidor se comportou como esperado.

## O que ela testa

| Cenário      | O que faz | O que confere |
|--------------|-----------|---------------|
| `entrar`     | todos conectam o tempo real e entram na sala ao mesmo tempo | tempo de conexão e de `VoiceJoin` |
| `voz`        | durante N minutos cada robô liga/desliga o microfone e pede "como entrar na sala" | latência do hub e da API com a sala cheia |
| `modo`       | um robô "liga a câmera" (sala → vídeo), todos reconectam juntos; depois desliga | aviso de troca chega para todos; a sala volta para só áudio em ~20 s |
| `quedas`     | derruba a conexão de 1/3 dos robôs **sem avisar** (como a internet caindo) e volta em 5 s | **ninguém "sai da sala" falsamente** (tolerância de 20 s); quem não volta sai em ~20 s |
| `mensagens`  | cada robô manda 5 mensagens num canal de texto | quanto tempo leva para chegar nos outros |
| `tudo`       | todos acima, em sequência (padrão) | |

## Como usar

Precisa do .NET 8 SDK (o mesmo usado para publicar o VYRON).

1. Crie (ou escolha) um servidor de teste no VYRON com uma sala de voz e um canal de texto.
   Pegue o **número** da sala de voz e do canal (clique com o botão direito → Copiar ID, ou veja na URL de convite).
2. Gere um convite desse servidor (sem limite de usos).
3. Rode:

```powershell
cd tools\VYRON.LoadTest
dotnet run -c Release -- --server https://vps71979.publiccloud.com.br --channel 12 --text-channel 10 --bots 20 --invite ABC123 --register
```

Opções:

- `--bots N` quantos robôs (padrão 10, máximo 500)
- `--register` cria as contas `vyronbot01`, `vyronbot02`... se ainda não existirem (o cadastro precisa estar aberto)
- `--prefix nome` / `--password senha` muda o nome/senha das contas de teste
- `--minutes N` duração do cenário `voz` (padrão 1)
- `--scenario tudo|entrar|voz|modo|quedas|mensagens`
- `--admin-user USUARIO --admin-pass SENHA` no fim mostra o **estado do servidor** (pessoas online, salas, memória, erros da última hora)

O servidor só deixa fazer **10 logins por minuto por IP**: na primeira vez, com 20 robôs, a ferramenta espera sozinha (≈2 min).
As sessões ficam guardadas em `tokens-*.json` ao lado do programa, então as próximas rodadas começam na hora.

## Como ler o resultado

```
operação                               ok  erros    p50 ms    p95 ms    máx ms
hub: VoiceJoin                         20      0        45        90       130
aviso de troca → vídeo                 20      0        60       110       140
...
Conferências:
  [OK]    quedas de 5 s: 0 "saiu da sala" falsos vistos pelos outros (esperado 0; v5.5 dava 6)
```

- **p95** abaixo de ~500 ms no hub e ~1 s na API = tranquilo.
- Qualquer `[FALHOU]` nas conferências indica um comportamento errado do servidor — mande o resultado.
- Depois do teste, veja **Configurações › Diagnóstico › Ver erros do servidor** no app (conta administradora):
  erros do servidor durante a carga aparecem lá, e chamadas lentas (> 3 s) aparecem como "Lento".

## Teste do servidor de mídia (LiveKit)

O áudio das salas só de áudio passa pelo LiveKit na VPS. Para medir quantas pessoas falando/ouvindo a VPS aguenta,
rode na VPS:

```bash
sudo bash /opt/vyron/loadtest-livekit.sh            # 8 falando + 24 ouvindo, 1 minuto
sudo bash /opt/vyron/loadtest-livekit.sh escada     # 10, 25, 50 e 100 pessoas, 30 s cada
```

## Limpeza

Os robôs ficam como membros do servidor de teste. Use um servidor só para teste e exclua-o depois
(ou expulse as contas `vyronbot..`).
