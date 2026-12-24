using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v5.0 — Salas de voz no servidor de mídia próprio.
/// • Sala só de áudio → LiveRoomForm (LiveKit na VPS da VYRON, sem custo por minuto).
/// • Alguém liga câmera ou tela → o servidor muda a sala para o modo vídeo (Tencent) e todos reconectam sozinhos.
/// • 20 s sem ninguém com câmera/tela → a sala volta para só áudio.
/// Na troca você continua "na sala" para os outros (não sai nem entra de novo na lista).
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _keepVoiceSeat;        // fechando a sala só para trocar de modo
    bool _roomHop;              // fechando a sala antiga porque você clicou em outra sala (a interface não volta ao chat)
    bool _switchingMode;
    string? _pendingMedia;      // "camera"/"screen" para ligar quando a sala chegar ao modo vídeo
    string? _pendingPageMedia;  // v7.92: "camera"/"screen" para ligar quando a sala reabrir com a voz pela página
    int _voiceGen;              // muda ao sair da sala: uma conexão em andamento que ficou velha é descartada
    int _modeWatchChannel;      // sala sendo conectada agora: aviso de troca que chegar no meio é guardado
    bool _modeDirty;            // chegou aviso de troca enquanto conectava → confere de novo no fim

    void RegisterVoiceModeHandlers(HubConnection hub)
    {
        hub.On<int, string>("VoiceModeChanged", (channelId, mode) => BeginInvoke(new Action(async () =>
        {
            if (channelId == _modeWatchChannel) { _modeDirty = true; return; }   // conectando agora: confere no fim
            if (_voice == null || _voiceChannel?.Id != channelId || _voiceChannel.Id <= 0) return;
            bool wantLive = mode == "livekit";
            if (wantLive == _voice is LiveRoomForm) return;
            // v5.11: estava com câmera/tela no servidor próprio e a sala foi para o Tencent (VPS no limite): retoma lá
            if (!wantLive && _voice is LiveRoomForm && (_streaming || _video)) _pendingMedia ??= _streaming ? "screen" : "camera";
            await SwitchVoiceMode();
        })));
    }

    /// <summary>Pergunta ao servidor como entrar na sala e abre a sala certa.</summary>
    async Task ConnectVoice(ChannelItem c, ServerItem? server, string where, bool switching, bool quiet = false, bool force = false,
        [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0)
    {
        await Vyron.NativeVoice.NativeVoiceLabForm.StopForPageJoin();   // v7.92: o teste da voz nativa sai antes (a mesma pessoa não entra duas vezes)
        int gen = ++_voiceGen;
        _modeWatchChannel = c.Id; _modeDirty = false;
        ErrorReporter.Crumb("voz", $"conectando na sala {c.Id}{(switching ? " (troca de modo)" : "")}{(force ? " (entrando de novo)" : "")} [chamado de {System.IO.Path.GetFileName(callerFile)}:{callerLine}]");
        try { gen = await ConnectVoiceCore(c, server, where, switching, gen, quiet, force); }
        finally { if (_modeWatchChannel == c.Id) _modeWatchChannel = 0; }
        // a sala mudou de modo enquanto você conectava: confere de novo (não faz nada se já está no modo certo)
        if (_modeDirty && gen == _voiceGen && _voice != null && _voiceChannel?.Id == c.Id)
        {
            _modeDirty = false;
            BeginInvoke(new Action(async () => await SwitchVoiceMode()));
        }
    }

    // ── v7.37: sem VPS de voz no ar (ou a sala caiu), tenta voltar sozinho: 2 s, 3 s, 5 s, 8 s e depois a cada 10 s ──
    sealed class VoiceRetryState { public required ChannelItem Channel; public ServerItem? Server; public string Where = ""; public int Tries; public System.Windows.Forms.Timer? Timer; }
    VoiceRetryState? _voiceRetry;

    void StopVoiceRetry() { var r = _voiceRetry; _voiceRetry = null; if (r?.Timer != null) { r.Timer.Stop(); r.Timer.Dispose(); } }

    void ScheduleVoiceRetry(ChannelItem c, ServerItem? server, string where, string why)
    {
        var r = _voiceRetry?.Channel.Id == c.Id ? _voiceRetry : null;
        if (r == null) { StopVoiceRetry(); r = _voiceRetry = new VoiceRetryState { Channel = c, Server = server, Where = where }; }
        r.Tries++;
        r.Timer?.Stop(); r.Timer?.Dispose();
        int wait = r.Tries switch { 1 => 2000, 2 => 3000, 3 => 5000, 4 => 8000, _ => 10000 };
        if (r.Tries == 1) Toast("🔄 " + why + " Tentando reconectar à sala sozinho…");
        else if (r.Tries % 6 == 0) Toast("🔄 Ainda tentando voltar para " + c.Name + "…");
        ErrorReporter.Crumb("voz", $"sala {c.Id}: nova tentativa em {wait / 1000} s ({r.Tries}ª)");
        var t = new System.Windows.Forms.Timer { Interval = wait };
        r.Timer = t;
        t.Tick += async (_, _) =>
        {
            t.Stop();
            if (!ReferenceEquals(_voiceRetry, r) || _voice != null || IsDisposed) return;
            await ConnectVoice(r.Channel, r.Server, r.Where, switching: false, quiet: true);
        };
        t.Start();
    }

    /// <summary>
    /// v7.37 (item 5): o Windows abaixa o resto do PC durante chamadas. Ao entrar numa sala: pede ao Windows para as sessões
    /// de som do VYRON não dispararem isso (vale o que ele aceitar) e, uma vez só, avisa com um clique para desligar de vez.
    /// </summary>
    /// <summary>v7.93: reabre o microfone da sala (o pedido "não abaixar os outros programas" passa a valer).</summary>
    void RestartRoomMic(string why)
    {
        try { BeginInvoke(new Action(() => { if (_voice is LiveRoomForm lr) { lr.RestartMicStream(); ErrorReporter.Crumb("audio", "microfone reaberto para o Windows não abaixar os outros sons (" + why + ")"); } })); } catch { }
    }

    /// <summary>v7.93: mudou a opção do Windows com você numa sala → vale já, sem sair e entrar.</summary>
    void OnWindowsDuckingChanged(bool off)
    {
        if (!off) return;
        _ = Task.Run(() => { if (AudioDucking.OptOutOwnSessions() > 0) RestartRoomMic("opção mudada"); });
    }

    void AfterVoiceOpened()
    {
        // v7.93: o pedido ao Windows só vale quando o som recomeça — na primeira vez (3 s) o microfone da sala é reaberto
        // (~0,2 s), só se o Windows ainda pode abaixar os outros programas nesta chamada
        _ = Task.Run(async () =>
        {
            bool restarted = false;
            foreach (var wait in new[] { 3000, 12000 })
            {
                await Task.Delay(wait);
                int n = AudioDucking.OptOutOwnSessions();
                if (!restarted && n > 0 && AudioDucking.WindowsMayDuck) { restarted = true; RestartRoomMic("entrada na sala"); }
            }
        });
        var s = AppSettings.Current;
        if (s.DuckingAsked || !AudioDucking.WindowsDucks) return;
        var st = s.Clone(); st.DuckingAsked = true; AppSettings.Save(st);
        Notice("🔉 O Windows abaixa os outros sons nas chamadas",
            "Jogo, música e vídeos ficam 80% mais baixos quando alguém fala. Clique para o VYRON desligar isso.",
            () =>
            {
                if (ModernDialog.Confirm(this, "Som dos outros programas",
                    "O Windows reduz o volume dos outros programas quando percebe uma chamada (Painel de som › Comunicações).\n\nDesligar agora? Vale para todos os programas e dá para voltar em Configurações › Voz e vídeo.", "Desligar"))
                {
                    if (AudioDucking.SetWindowsDucking(true)) Toast("✅ Pronto: o Windows não abaixa mais os outros sons.");
                    else ModernDialog.ShowError(this, "Som dos outros programas", "Não foi possível mudar a opção do Windows. Faça pelo Painel de som › Comunicações › \"Não fazer nada\".");
                }
                return Task.CompletedTask;
            }, "notify");
    }

    async Task<int> ConnectVoiceCore(ChannelItem c, ServerItem? server, string where, bool switching, int gen, bool quiet = false, bool force = false)
    {
        VoiceConnectInfo info;
        if (!quiet && _voiceRetry != null && _voiceRetry.Channel.Id != c.Id) StopVoiceRetry();   // v7.37: escolheu outra sala
        if (!switching) Vyron.NativeVoice.VyronCore.PageVoiceChannel = 0;   // v7.92: entrou numa sala → volta a voz nativa
        try { info = await _api.VoiceConnect(c.Id, Vyron.NativeVoice.VyronCore.RoomsWantedFor(c.Id)); }   // v7.92: voz nativa
        catch (Exception ex)
        {
            ErrorReporter.Crumb("voz", $"pedido de entrada na sala {c.Id} falhou: {ex.Message}");
            if (gen != _voiceGen) return -1;
            if (ex is VoiceRetryException)
            {
                // v7.37: servidores de voz se reconectando — sem janela de erro; tenta de novo sozinho
                if (switching) { _keepVoiceSeat = false; CloseVoice(); }
                ScheduleVoiceRetry(c, server, where, switching ? "A sala caiu." : "Os servidores de voz estão se reconectando.");
                return -1;
            }
            if (switching) { _keepVoiceSeat = false; CloseVoice(); ModernDialog.ShowError(this, "Canal de voz", "A sala mudou de modo e não foi possível reconectar: " + ex.Message); }
            else if (!quiet)
            {
                // v6.5: servidores de voz cheios — o Premium tem prioridade: oferece conhecer o plano
                if (ex.Message.Contains("Premium têm prioridade", StringComparison.Ordinal))
                { if (ModernDialog.Confirm(this, "Canal de voz", ex.Message, "Conhecer o Premium")) OpenPremium(); }
                else ModernDialog.ShowError(this, "Canal de voz", ex.Message);
            }
            return -1;
        }
        // enquanto perguntava: você desligou, foi desconectado ou abriu outra sala → não volta para esta
        if (gen != _voiceGen) return -1;
        if (_voiceRetry != null) { if (_voiceRetry.Tries > 1) Toast("✅ De volta à sala " + c.Name + "."); StopVoiceRetry(); }   // v7.37
        if (switching && (_voice == null || _voiceChannel?.Id != c.Id)) return -1;
        if (switching && !force && info.IsLiveKit == _voice is LiveRoomForm) return gen;   // já está no modo certo
        // v5.6: o servidor próprio não funcionou para você há pouco → pede o Tencent antes de abrir (sem ficar tentando de novo)
        if (info.IsLiveKit && LiveKitBlocked && !switching && _voice == null && await AskTrtc(c, "lembrado: o servidor de mídia falhou há pouco nesta conexão"))
        {
            try { info = await _api.VoiceConnect(c.Id, Vyron.NativeVoice.VyronCore.RoomsWantedFor(c.Id)); } catch { }
            if (gen != _voiceGen) return -1;
        }
        ErrorReporter.Crumb("voz", $"sala {c.Id}: abrindo {(info.IsLiveKit ? "servidor próprio (só áudio)" : "Tencent (vídeo)")}");
        // entrar numa sala por clique: o microfone começa mudo (antes herdava o estado e podia entrar aberto na frente de todos).
        // Troca de modo, reconexão e "voltar sozinho" (quiet) mantêm o estado de antes.
        if (!switching && !quiet && !_micMuted) { _micMuted = true; SyncAudioUi(); }
        bool show = !switching || _surface == Surface.Voice;
        var pending = _pendingMedia; _pendingMedia = null;
        try
        {
            _keepVoiceSeat = switching;
            // v7.87: pulou de uma sala para outra — a tela e a barra de voz ficam no lugar (sem piscar o chat nem tocar "saiu" + "entrou")
            _roomHop = !switching && _voice != null && _voiceChannel != null && _voiceChannel.Id != c.Id;
            if (info.IsLiveKit) StartLiveRoom(info, c, where, server, show);
            else
            {
                StartVoice(info.Trtc!, c, where, server, show, pending);
                if (_voice is MainForm mf) { mf.Plan = info.Ent; mf.OwnTencent = info.OwnTencent; mf.PremiumRequested += () => BeginInvoke(new Action(OpenPremium)); }   // v6.0
            }
        }
        finally
        {
            bool hopped = _roomHop;
            _keepVoiceSeat = false; _roomHop = false;
            // a sala nova não abriu (erro): termina a limpeza que o pulo adiou, para não ficar uma tela de voz vazia
            if (hopped && _voice == null) { _sidebar.Voice.SetGames(false); _sidebar.Voice.Visible = false; if (_surface == Surface.Voice) ShowTextSurface(); }
        }
        if (!switching) AfterVoiceOpened();   // v7.37
        gen = _voiceGen;
        try
        {
            if (_hub != null && _hub.State == HubConnectionState.Connected)
            {
                if (switching) { try { await _hub.InvokeAsync("WatchScreenReset"); } catch { } }   // v5.4: sala reaberta, ninguém assistindo
                await _hub.InvokeAsync("VoiceJoin", c.Id);   // na troca de modo o servidor só confirma (não sai da sala)
                if (gen != _voiceGen) return -1;   // saiu enquanto entrava (o "sair" foi depois, na mesma ordem)
                await PushVoiceState();
            }
        }
        catch { }
        return gen;
    }

    void StartLiveRoom(VoiceConnectInfo info, ChannelItem c, string where, ServerItem? server, bool show)
    {
        CloseVoice();
        var v = new LiveRoomForm(info, _myName, _myAvatar)
        {
            TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill,
            InitialMicMuted = _micMuted || IsAfk(server, c), InitialDeafened = _deafened, ResolveUser = ResolveTrtcUser
        };
        v.TileMenuRequested += (uid, pt) => BeginInvoke(() =>
        {
            if (!ReferenceEquals(_voice, v) || _voiceChannel == null) return;
            var w = ResolveTrtcUser($"u{uid}_");
            var u = FindVoiceUser(uid) ?? new VoiceUser { Name = w.Name, Seed = uid, AvatarUrl = w.Avatar };
            VoiceUserMenu(u, _voiceChannel).Show(pt);
        });
        v.VideoRequested += kind => BeginInvoke(new Action(async () => { if (ReferenceEquals(_voice, v)) await RequestVideoMode(kind); }));
        // v7.92: câmera ou tela pelo navegador com a voz nativa → reabre esta sala com a voz pela página e liga o que pediu
        if (_pendingPageMedia != null && _voiceChannel?.Id == c.Id && Vyron.NativeVoice.VyronCore.PageVoiceChannel == c.Id) v.PendingMedia = _pendingPageMedia;
        _pendingPageMedia = null;
        v.PageVoiceRequested += kind => BeginInvoke(new Action(async () =>
        {
            if (!ReferenceEquals(_voice, v) || _voiceChannel is not { Id: > 0 } ch) return;
            ErrorReporter.Crumb("voz", $"sala {ch.Id}: {kind} pela página — a voz sai do motor nesta sala");
            Vyron.NativeVoice.VyronCore.PageVoiceChannel = ch.Id;
            _pendingPageMedia = kind;
            Toast(kind == "camera" ? "Ligando a câmera..." : "Preparando a transmissão...");
            await RejoinVoice();
        }));
        // v5.6: não conectou → a sala passa para o Tencent (antes: você saía da sala com uma mensagem de erro)
        v.ConnectFailed += msg => BeginInvoke(new Action(async () => await OnLiveKitFailed(v, msg)));
        // v5.6: caiu depois de conectar → entra de novo sozinho
        v.Dropped += reason => BeginInvoke(new Action(async () => await OnVoiceDropped(v, reason)));
        v.IceProvider = () => _api.IceServers();   // v5.6: TURN do servidor para quem tem UDP bloqueado
        v.VideoCheck = kind => _api.VoiceVideoOk(c.Id, kind);   // v5.11: VPS no limite → câmera/tela vão para o Tencent (v6.0: e o plano)
        v.PremiumRequested += () => BeginInvoke(new Action(OpenPremium));
        // v5.10: vídeo no servidor próprio — avisa quem você está assistindo (para mostrar "N assistindo")
        v.WatchingChanged += (identity, on) => BeginInvoke(new Action(async () =>
        {
            if (MainForm.ParseUserId(identity) is not int sharer || _hub == null || _hub.State != HubConnectionState.Connected) return;
            try { await _hub.InvokeAsync("WatchScreen", sharer, on); } catch { }
        }));
        WireLivePip(v);   // v6.6: miniatura da tela ao ir para o chat
        WireRoomFullscreen(v);   // v7.03: tela cheia para quem assiste
        AttachCall(v, c, where, server, show);
    }

    /// <summary>Câmera ou tela numa sala só de áudio: pede ao servidor para passar a sala para o modo vídeo.</summary>
    async Task RequestVideoMode(string kind)
    {
        if (_voiceChannel == null || _voiceChannel.Id <= 0 || _hub == null || _hub.State != HubConnectionState.Connected)
        {
            ModernDialog.ShowInfo(this, "Câmera e tela", "Sem conexão com o servidor agora. Tente de novo em instantes.");
            return;
        }
        _pendingMedia = kind;
        try { await _hub.InvokeAsync("VoiceRequestVideo", _voiceChannel.Id); }
        catch (Exception ex) { _pendingMedia = null; ModernDialog.ShowError(this, "Câmera e tela", Clean(ex.Message)); return; }
        // o aviso "VoiceModeChanged" normalmente já chegou; se a sala já estava em vídeo, troca agora
        if (!_switchingMode && _voice is LiveRoomForm) await SwitchVoiceMode();
    }

    /// <summary>Reconecta a sala no modo que o servidor indicar agora (só áudio ↔ vídeo).</summary>
    async Task SwitchVoiceMode()
    {
        if (_switchingMode) { _modeDirty = true; return; }
        if (_voice == null || _voiceChannel == null || _voiceChannel.Id <= 0) return;
        _switchingMode = true;
        try { await ConnectVoice(_voiceChannel, _voiceServer, _voiceServerName, switching: true); }
        finally { _switchingMode = false; }
    }

    /// <summary>Depois de reconectar o tempo real: o servidor pode ter perdido o modo da sala (ex.: reiniciou).</summary>
    async Task VerifyVoiceMode()
    {
        if (_voice == null || _voiceChannel == null || _voiceChannel.Id <= 0 || _switchingMode) return;
        VoiceConnectInfo info;
        try { info = await _api.VoiceConnect(_voiceChannel.Id); } catch { return; }
        if (info.IsLiveKit == _voice is LiveRoomForm) return;
        // você está com câmera/tela no Tencent e o servidor voltou para só áudio: pede o modo vídeo de novo
        if (info.IsLiveKit && (_video || _streaming) && _hub != null)
        {
            try { await _hub.InvokeAsync("VoiceRequestVideo", _voiceChannel.Id); return; } catch { }
        }
        await SwitchVoiceMode();
    }
}
