# VYRON nas lojas (v7.76)
- **Android:** [Google Play](https://play.google.com/store/apps/details?id=br.com.vyronbr.app)
- **Windows:** [Microsoft Store](https://apps.microsoft.com/detail/9NKD5NVW05XS?hl=pt-BR&gl=BR) (ID 9NKD5NVW05XS) ou o instalador em https://vyronbr.com.br/baixar/

# VYRON v7.51 — Documentação e testes do Estúdio
Guias em português (arquitetura, Estúdio, testes, como contribuir), mapa comentado no código do Estúdio e testes
automáticos novos: C# (prompt da IA e leitores de chat da Twitch, YouTube e Kick) e funções da página. Sem mudança
para quem usa. Detalhes: `V7.51-CHANGES.txt`.

**Documentação:** [`docs/ARQUITETURA.md`](docs/ARQUITETURA.md) · [`docs/ESTUDIO.md`](docs/ESTUDIO.md) ·
[`docs/TESTES.md`](docs/TESTES.md) · [`CONTRIBUINDO.md`](CONTRIBUINDO.md) · [`SEGURANCA.md`](SEGURANCA.md)

# VYRON v6.92 — Câmera que abre no celular
Corrige "Não foi possível ligar a câmera: Could not start video source": a câmera abre com tentativas, solta a anterior
antes e explica quando outro app está usando. Detalhes: `V6.92-CHANGES.txt`.

# VYRON v6.91 — Correção: web nova com APK antigo
Com um APK mais antigo que a web do servidor, o app dava erro ("Native.haptic is not a function"). Agora cada recurso
nativo só aparece se o APK instalado tiver. Detalhes: `historico/V6.91-CHANGES.txt`.

# VYRON v6.90 — Segurança do app Android
Bloqueio com digital ou senha do celular, login/senha/pagamento sem print, conversas escondidas nos apps recentes e um
script para criar a chave de assinatura da Play Store. Detalhes: `historico/V6.90-CHANGES.txt`.

# VYRON v6.89 — Barra de navegação embaixo no celular
Servidores, Mensagens, Notificações e Você embaixo; servidores dentro da gaveta; tela Notificações com menções, DMs,
pedidos e novidades; lista de mensagens mais leve. Detalhes: `historico/V6.89-CHANGES.txt`.

# VYRON v6.88 — Mais bonito no celular
Esqueletos no lugar de "Carregando...", Configurações do servidor e janelas largas em tela cheia no celular e vibração
leve no app Android. Detalhes: `historico/V6.88-CHANGES.txt`.

# VYRON v6.87 — Ícone do VYRON no Android e abertura mais rápida
Ícone e tela de abertura próprios no app Android; a web abre sem travar nos scripts e guarda os arquivos que não mudam
no aparelho; versões travadas e CI com o mínimo de permissão. Detalhes: `historico/V6.87-CHANGES.txt`.

# VYRON v6.86 — Configurações no celular e avisos "entrou na sala" no app Android
Configurações em tela cheia no celular (lista → página, sem texto espremido) e os avisos de sala/DM/menção pelo
Android com o app em segundo plano, como no PC. Detalhes: `historico/V6.86-CHANGES.txt`.

# VYRON v6.85 — Tela do celular sem travar
A transmissão da tela do app Android continua com o VYRON em segundo plano e com a tela parada, e ficou mais leve
(até 720p, sem VP9). Novo "Diagnóstico da conexão" no app. Detalhes: `historico/V6.85-CHANGES.txt`.

# VYRON v6.84 — Transmitir a tela do celular (app Android)
Na sala de voz e na chamada, o botão 🖥️ agora funciona no app Android (Android 10+): a tela vai para todos, como no PC.
Detalhes: `historico/V6.84-CHANGES.txt`.

# VYRON v6.83 — Sala de voz com a tela desligada e chamada que toca como ligação (Android)
Aviso fixo "Na sala de voz" com Sair mantém o som com a tela apagada; chamada recebida com Atender/Recusar, toque e tela
cheia por cima da tela bloqueada. Detalhes: `historico/V6.83-CHANGES.txt`. Play Console: `ANDROID.md`.

# VYRON v6.82 — Avisos no celular (app Android)
Mensagem direta, menção, chamada e sala de voz chegam com o app fechado (Firebase Cloud Messaging). A chave que manda os
avisos fica só no servidor e cada celular fica preso à sessão de login. Como ligar: `ANDROID.md`. Detalhes: `historico/V6.82-CHANGES.txt`.

# VYRON v6.81 — App para Android
Casca do Capacitor 8 (pasta `VYRON.Mobile`) que abre a versão web do servidor, com microfone/câmera, anexos salvos em
Download/VYRON e o botão Voltar do Android. Nenhum segredo no app. Como gerar e assinar: `ANDROID.md`.
Detalhes: `historico/V6.81-CHANGES.txt`.

# VYRON v6.15 — Transmissão na qualidade escolhida
Modo Jogo segura a resolução (antes ficava em 540p) e o bloco da sua tela mostra o que está saindo de verdade.
Detalhes: `V6.15-CHANGES.txt`.

# VYRON v6.14 — Voltar para a sala de voz depois de queda ou atualização
O app volta sozinho para a sala em que você estava depois de atualizar, reiniciar ou de uma queda de internet; na web,
"Voltar para a sala" ao recarregar. Detalhes: `historico/V6.14-CHANGES.txt`.

# VYRON v6.13 — App que conecta em rede ruim
DNS seguro de reserva, IPv4/IPv6 ao mesmo tempo, botão "Testar conexão" e o endereço antigo da VPS fora do app e da
publicação. Detalhes: `historico/V6.13-CHANGES.txt`.

# VYRON v6.12 — App mais leve no PC
Microfone fechado não é processado (a IA de ruído dorme no mudo), som do PC por memória compartilhada, chat libera
memória quando escondido e painel "Ver o que está pesando". Detalhes: `historico/V6.12-CHANGES.txt`.

# VYRON v6.11 — Servidor mais seguro e rápido
Cópia criptografada no Cloudflare R2 com teste de restauração, monitoramento com avisos no painel e por e-mail,
compactação e miniaturas das imagens, limpeza automática e espaço por servidor, sala Ausente sempre por último e
arrastar pessoas entre as salas de voz. Detalhes: `historico/V6.11-CHANGES.txt`.

# VYRON v6.10 — Transmitir gastando menos do PC
Modo Jogo em H.264 pela placa de vídeo (quando ela codifica), 60 fps desce para 30 sozinho quando o PC não dá conta e
câmeras que ninguém está vendo param de ser recebidas. Detalhes: `historico/V6.10-CHANGES.txt`.

# VYRON v6.9 — Transmissão de tela que não para sozinha, modo Texto/Jogo e 60 fps no Premium
Assistir uma tela com outra janela por cima não pausa mais; "Tela pausada" quando quem transmite minimiza a janela;
"Transmitir de novo" quando a captura acaba; tipo Texto (VP9, nítido) ou Jogo (fluido); 720p/1080p a 60 fps no Premium.
Detalhes: `historico/V6.9-CHANGES.txt`.

# VYRON v6.8 — Vídeo no celular: chamadas de DM na web, tela cheia e câmera da frente/traseira
Chamadas de voz e vídeo por DM pela web (inclusive com quem usa o app), vídeo em tela cheia no celular com a sua câmera
no canto, troca de câmera frente/traseira e controles que somem sozinhos. Detalhes: `historico/V6.8-CHANGES.txt`.

# VYRON v6.7 — Som da tela sempre separado da voz e VYRON instalável no celular, Mac e Linux
O som da transmissão nunca mais vai misturado na voz (tenta reconectar a sala de som) e a versão web pode ser instalada
como app no Android, iPhone/iPad, Mac e Linux (passo a passo em /baixar). Detalhes: `historico/V6.7-CHANGES.txt`.

# VYRON v6.6 — Miniatura da tela em todas as salas, janela flutuante e voltar para a sala pelo servidor
A miniatura da transmissão agora aparece também nas salas do servidor próprio (app e web), há um botão de janela flutuante
(por cima de tudo) e clicar no servidor da sala de voz volta para ela. Detalhes: `historico/V6.6-CHANGES.txt`.

# VYRON v6.5 — Várias VPS de voz, com prioridade para o Premium
Quantas VPS de voz quiser (`cluster.sh media-add`): cada sala fica inteira numa VPS, sala nova vai para a mais folgada e,
se uma VPS cair, as salas dela passam sozinhas para outra. Os últimos 20% de cada VPS ficam só para o Premium (ajustável no
painel); o Grátis entra no que sobra. Guia: `INFRA-3VPS.md` (seção 9) • Detalhes: `historico/V6.5-CHANGES.txt`.

# VYRON v6.4 — 3 VPS com segurança, PostgreSQL, Cloudflare, "esqueci a senha" e página de download
Servidor, banco (PostgreSQL) e voz/vídeo em VPS separadas, ligadas por rede privada WireGuard e montadas pelo
`deploy/cluster.sh` (firewall, SSH só com chave, fail2ban, backups). Site atrás do Cloudflare Tunnel, e-mail para recuperar
a senha e download oficial do app em /baixar. Guia: `INFRA-3VPS.md` • Detalhes: `historico/V6.4-CHANGES.txt`.

# VYRON v6.3 — Moderação em dois níveis, acolhimento, IA, mensagens do VYRON e equipe no admin
Denúncias com prova, filtro de palavras (global e por servidor), silenciar/suspender com pontos e escada automática,
acolhimento em caso de risco de suicídio (nunca pune), moderação por IA como segunda camada (OpenAI + Claude Haiku),
funções da equipe no painel (dono, moderação, planos/promoções, suporte técnico), manutenção e avisos gerais,
mensagens e promoções na caixa 📣 VYRON da barra de servidores, ocultar IP como recurso de plano (conferido no servidor)
e passo a passo da API da Tencent na Central de ajuda. Detalhes em `historico/V6.3-CHANGES.txt`.

# VYRON v6.2 — Segurança e LGPD

Sessões por aparelho com cookie protegido na web, anti-CSRF, cabeçalhos e limites novos, 404/robots/security.txt,
painel admin com desbloqueio por senha + verificação em duas etapas e registro de ações, data de nascimento no cadastro,
baixar os meus dados e excluir a conta. Detalhes em `historico/V6.2-CHANGES.txt` e `SEGURANCA.md`.

# VYRON v6.1 — Permissões protegidas no Tencent e visual Premium

Câmera e tela travadas no próprio Tencent pelo plano (PrivateMapKey, controle avançado de permissões do TRTC)
e visual personalizado do Premium (cores e fonte, no app e na web). Detalhes em `historico/V6.1-CHANGES.txt`.

# VYRON v6.0 — Planos: Grátis, Premium (Mercado Pago) e servidor com Tencent próprio

Planos configuráveis no painel, compra do Premium pelo 💎 na barra de servidores (Mercado Pago), servidores com o
Tencent do próprio dono e consumo do Tencent no painel. Detalhes em `historico/V6.0-CHANGES.txt`.

# VYRON v5.11.1 — Sem a barrinha do navegador ao transmitir a tela

Detalhes no topo de `historico/V5.10-CHANGES.txt`.

# VYRON v5.11 — Controles da transmissão no servidor próprio e uso das VPS no painel

Detalhes no topo de `historico/V5.10-CHANGES.txt`.

# VYRON v5.10 — Vídeo no servidor próprio, configurações no painel e som só da tela na DM

Painel de administração com limites de envio e escolha de onde rodam as salas (automático, tudo no servidor
próprio — inclusive câmera e tela —, ou tudo no Tencent). Detalhes em `historico/V5.10-CHANGES.txt`.

# VYRON v5.9.2 — Som só da tela transmitida e salas de voz compatíveis entre versões

Detalhes no topo de `historico/V5.9-CHANGES.txt`.

# VYRON v5.9.1 — Selects no tema do app e botões com spinner enquanto executam

Detalhes no topo de `historico/V5.9-CHANGES.txt`.

# VYRON v5.9 — Versão web completa, Termos de uso e Central de ajuda

Termos de uso em `/termos/` com aceite obrigatório no cadastro (app e web), Central de ajuda em `/ajuda/` com guia
de bots e webhooks, e na web: configurações do servidor, cargos, integrações, busca, fixadas, mensagens temporárias,
bloqueio e salas de voz por áudio. Detalhes em `historico/V5.9-CHANGES.txt`.

# VYRON v5.8.1 — Tela grande com duplo clique, miniatura flutuante e correções da versão web

Detalhes no topo de `historico/V5.8-CHANGES.txt`.

# VYRON v5.8 — Versão web, painel de administração e e-mail nas contas

O VYRON pelo navegador em `/app/` (mesma conta e mesmo tempo real do app), painel de administração separado em
`/admin/` (usuários, servidores, erros e números do servidor), e-mail obrigatório no cadastro (contas antigas
adicionam em Configurações), seletor de emojis novo no campo de mensagem e transmissão em tela inteira com duplo clique.
Detalhes em `historico/V5.8-CHANGES.txt`.

# VYRON v5.7.1 — Seletor de emojis com fundo próprio e sem moldura amarela na tela compartilhada

Detalhes no topo de `historico/V5.7-CHANGES.txt`.

# VYRON v5.7 — Tópicos, emojis do servidor, webhooks e bots

Tópicos (threads) nos canais com gaveta própria, emojis personalizados por servidor (:nome: em mensagens e reações),
webhooks para outros sistemas avisarem num canal (GitHub, Slack/Discord, texto puro) e bots que respondem a comandos
("!clima"). Detalhes em `historico/V5.7-CHANGES.txt`; exemplos de integração em `WEBHOOKS.md`.

# VYRON v5.6.1 — Revisão do chat, arquivos e parte social

Correções de privacidade (expulso/banido parava de receber mensagens só ao reconectar), limpeza de arquivos de
canais/servidores excluídos, não lidas e DMs mais rápidas e mensagens recuperadas depois de queda de internet.
Detalhes em `historico/V5.6.1-CHANGES.txt`.

# VYRON v5.6 — Tela em 1080p 30 fps, relatórios de erro e voz que aguenta internet ruim

Seletor de qualidade da tela (540p a 1080p 30 fps), captura de erros do app, das páginas e do servidor
(Configurações › Diagnóstico), reconexão sem desistir, tolerância de 20 s para quedas, TURN e troca automática
para o Tencent para quem não alcança o servidor de voz próprio, e ferramentas de teste de carga
(`tools/VYRON.LoadTest` e `deploy/loadtest-livekit.sh`). Detalhes em `V5.6-CHANGES.txt`.

# VYRON v5.5 — Menções, volumes salvos e mensagens temporárias

Detalhes em `V5.5-CHANGES.txt`.

# VYRON v5.4 — Sair da transmissão, quem está assistindo e atualização na última versão

Detalhes em `V5.4-CHANGES.txt`.

# VYRON v5.3 — Sons das salas e salas de voz blindadas

Som de entrar/sair nas salas de voz e guarda no servidor que tira quem não está mais na sala. Detalhes em `V5.3-CHANGES.txt`.

# VYRON v5.2 — IP oculto, som das telas separado e sala Ausente

Chamadas de DM com IP oculto para quem não é amigo, som da tela só para quem assiste (começa mudo) e sala Ausente automática. Detalhes em `V5.2-CHANGES.txt`.

# VYRON v5.1 — Aviso de atualização e "Jogando agora"

Barra de cima própria com ícone de atualização ao lado de minimizar e ícone do jogo ao lado do nome (salas, membros e amigos). Detalhes em `V5.1-CHANGES.txt`.

# VYRON v5.0.1 — Voz sem cortes e volume com barra

Corte de sons de fundo refeito (a voz não corta mais com a sala escondida), som das telas com silenciar/volume sobre a própria tela e barra de volume por pessoa. Detalhes em `V5.0.1-CHANGES.txt`.

# VYRON v5.0 — Servidor de voz próprio

Salas de voz só de áudio no servidor da VYRON (LiveKit), com supressão de ruído por IA, DTX e RED; vão para o Tencent só quando alguém liga câmera ou tela. Detalhes em `V5.0-CHANGES.txt`.

# VYRON v4.2 — Som da transmissão de tela

Som do PC junto com a tela (sem o som do próprio VYRON), com silenciar e volume para quem assiste. Detalhes em `V4.2-CHANGES.txt`.

# VYRON v4.1 — Chamadas de DM em P2P e avatares animados

DM com áudio, câmera e tela direto entre os dois (WebRTC), TURN próprio na VPS e GIF animado no avatar e no ícone do servidor. Detalhes em `V4.1-CHANGES.txt`.

# VYRON v4.0 — Nome novo em tudo, "manter conectado" e tela de carregamento

App `VYRON\` (VYRON.exe) e servidor `VYRON.Server\`. Entra direto quando a conta foi lembrada neste computador
e só abre a janela depois de carregar tudo. Detalhes e passo a passo de instalação em `V4.0-CHANGES.txt`
(as versões anteriores estão em `historico\`).

# VYRON v3.7 — Instalador assinado

`publish-release.ps1 -CertThumbprint ...` assina instalador, atualizações e app. Guia completo em `ASSINATURA.md`;
detalhes em `historico/V3.7-CHANGES.txt`.

# VYRON v3.6 — App mais leve e código ofuscado

Um WebView2 só (busca e fixadas viraram gaveta lateral do chat), publicação com ReadyToRun e ofuscação
automática com Obfuscar no `publish-release.ps1`. Detalhes em `V3.6-CHANGES.txt`.

# VYRON v3.5 — Segurança no app e no servidor

Proteção contra força bruta e spam, bloqueio de conta, revogação de sessões, troca de senha, uploads seguros,
cabeçalhos de segurança, registro de auditoria e app Release sem SecretKey. Detalhes em `V3.5-CHANGES.txt`;
como colocar no ar com HTTPS, firewall e backup em `SEGURANCA.md`.

# VYRON v3.4 — Login sem URL, avatar/ícone por imagem, categorias, cargos e instalador

Endereço do servidor fixo em `VYRON/ServerConfig.cs`; avatar e ícone do servidor enviados como imagem;
categorias de canais com arrastar para reordenar; cargos personalizados com cor, grupo separado e permissões;
Setup.exe e atualização automática (Velopack, script `publish-release.ps1`). Detalhes em `V3.4-CHANGES.txt`.

# VYRON v3.3 — Notificações, arquivos, fixadas, busca e configurações de voz

Avisos do Windows para menções e DMs com som, selo de menções na barra de tarefas e ícone na bandeja;
Ctrl+V de imagem, arrastar arquivos e anexos nas DMs; mensagens fixadas; busca com filtros (from:, in:, has:)
e pulo para mensagens antigas; Configurações de usuário com dispositivos de áudio, teste de microfone,
pressionar para falar e supressão de ruído. Detalhes em `V3.3-CHANGES.txt`.

# VYRON v3.2 — Responder, editar, excluir, reações e não lidas

Respostas com prévia da mensagem original, edição direto na mensagem (seta para cima edita a última),
exclusão com confirmação, reações com seletor de emoji e canais/servidores marcados como não lidos com
contador de menções. Detalhes em `V3.2-CHANGES.txt`.

# VYRON v3.1 — Amigos/DMs na janela principal + Moderação de voz

Home com lista de DMs e página Amigos dentro da janela principal, chamadas de DM com toque,
silenciar/volume por pessoa só para você e silenciar/ensurdecer/desconectar no servidor para moderadores.
Detalhes em `V3.1-CHANGES.txt`.

# VYRON v3.0 — Sala de voz e vídeo estilo Discord

Palco com grade automática de blocos arredondados, avatar quando a câmera está desligada, anel verde em quem fala,
telas compartilhadas "AO VIVO" com "Assistir transmissão", controles redondos e a lista de quem está em cada sala
visível para todo o servidor. Detalhes em `V3.0-CHANGES.txt`.

# VYRON v2.9 — Mensagens estilo Discord + Convites para canal/sala

Lista de mensagens renderizada em WebView2 (avatar, agrupamento, markdown, código com realce, imagens/vídeos,
YouTube no clique, "digitando...", linha NOVO, rolagem infinita) e convites que levam direto a um canal ou sala de voz.
Detalhes em `V2.9-CHANGES.txt`.

# VYRON v2.8 — Discord Shell

Nova shell no layout do Discord (server rail com ícones redondos, coluna de canais com cabeçalho do servidor e categorias,
painel do usuário com mic/fone/configurações, lista de membros com presença), tema escuro em todas as telas, modais escuros
no lugar de MessageBox e mensagens com o nome do autor. Detalhes em `V2.8-CHANGES.txt`.

# VYRON v2.6 — Modern Discord UI

Esta versão preserva os recursos da v2.5 e reorganiza o cliente WinForms em uma interface moderna inspirada na ergonomia de apps de comunidade: barra de servidores, canais, chat central, painel de membros e painel do usuário.

# VYRON v2.3 — Rich Chat + Files + YouTube + Code

Base: v2.2 Voice Channels + TRTC, preservando o Register/Login Fix.

## WinForms
- .NET 8 Windows (`net8.0-windows`) e C# 12.
- `ApiClient.cs` inclui `using System.Net.Http;`.
- `TRTCVideoRender.cs` usa aliases explícitos para `System.Windows.Point` e `System.Windows.HorizontalAlignment`.
- SignalR Client 8.0.10.

## Chat rico
- Texto e links clicáveis.
- Reconhecimento de links do YouTube com miniatura e ação Reproduzir.
- Blocos de código cercados por ``` com fonte monoespaçada e botão Copiar.
- Upload HTTP autenticado com progresso.
- Download HTTP autenticado com progresso e suporte a range no servidor.
- Imagens/vídeos/arquivos recebem tipos de mensagem próprios.
- SignalR continua sendo usado para eventos em tempo real, não para transportar arquivos grandes.

## Servidor
Configure `VYRON.Server/appsettings.json` e execute:

    dotnet run --urls "http://0.0.0.0:5080"

No cliente local use `http://localhost:5080`.

## Observação YouTube
Nesta versão o chat exibe a miniatura do vídeo dentro do aplicativo e abre a reprodução pelo player/navegador padrão ao clicar. Uma futura versão pode incorporar WebView2 para playback inline completo.


## v2.3.1 — Embedded YouTube + Code Viewer
- YouTube reproduz dentro do chat usando Microsoft.Web.WebView2.
- Anexos de código mostram exatamente as primeiras 5 linhas no card.
- Botão Abrir código abre visualizador completo, somente leitura.
- Botão Baixar preserva o arquivo original.
- Histórico retorna metadados do anexo para reconstruir os cards após reiniciar.
- Arquivos de código são servidos como texto apenas para membros autorizados do canal e limitados a 2 MB no visualizador; arquivos maiores continuam disponíveis por download.
- Cliente WinForms: net8.0-windows, C# 12, using System.Net.Http/System.IO no ApiClient e System.IO no ChatHomeForm.

### WebView2
O pacote NuGet Microsoft.Web.WebView2 é restaurado pelo projeto. O computador precisa do Microsoft Edge WebView2 Runtime para o player embutido.

## v2.4 — Administração, Permissões e Convites

Novidades desta versão:
- cargos Owner, Admin, Moderator e Member validados no backend;
- administração de membros no WinForms (botão direito no servidor > Administração);
- criação de convites com expiração e limite de usos no backend;
- entrada por código de convite (botão direito na lista de servidores > Entrar com convite);
- expulsão e banimento de membros;
- alteração de cargos, impedindo promoção manual para Owner;
- criação/exclusão de canais protegida por permissão;
- canais privados e tabela de acesso por usuário;
- SignalR e sessão TRTC respeitam o acesso a canais privados;
- upgrade aditivo do SQLite v2.3.x: as novas tabelas/coluna são criadas sem apagar os dados existentes.

### Permissões padrão
- Owner: controle total e gestão de Admins.
- Admin: canais, cargos abaixo de Owner e moderação.
- Moderator: membros, convites e moderação.
- Member: chat, arquivos e voz nos canais permitidos.

### Banco existente
Ao iniciar o servidor v2.4, `SchemaUpgrade` cria `ServerBans`, `ServerInvites`, `ChannelAccesses` e a coluna `Channels.IsPrivate` quando necessário. Faça backup da pasta `Data` antes de qualquer atualização de produção.

### Observação de validação
O pacote foi preparado e verificado estruturalmente neste ambiente. O SDK `dotnet` não está instalado no ambiente de geração, portanto execute `dotnet restore` e `dotnet build` no Windows antes de publicar.

## v2.6 - Profiles, Friends, DM & Presence
Abra **Social / DMs** na tela principal para editar perfil/status, procurar usuários, administrar solicitações de amizade e conversar por DM. Dê duplo clique em um amigo para abrir/criar uma DM. Dentro de uma DM, o botão **Chamada privada TRTC** usa uma sala exclusiva da conversa e o UserSig continua sendo emitido pelo servidor.

O banco existente é atualizado de forma aditiva em `SchemaUpgrade`; não é necessário excluir o SQLite da v2.4. Os estados sociais persistentes ficam no SQLite, enquanto presença, digitação e notificações são propagados pelo SignalR.

## v2.7 - Unified Voice/Video + Modern Forms
Voice/video channels are hosted inside the main application window. The existing TRTC engine is reused as a borderless child form in the central content host, so entering a voice room no longer opens a second top-level window. Login/register and channel creation were also redesigned with the shared dark UI.
