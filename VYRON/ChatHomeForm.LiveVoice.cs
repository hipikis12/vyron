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
    bool _switchingMode;
    string? _pendingMedia;      // "camera"/"screen" para ligar quando a sala chegar ao modo vídeo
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
    async Task ConnectVoice(ChannelItem c, ServerItem? server, string where, bool switching, bool quiet = false, bool force = false)
    {
        int gen = ++_voiceGen;
        _modeWatchChannel = c.Id; _modeDirty = false;
        ErrorReporter.Crumb("voz", $"conectando na sala {c.Id}{(switching ? " (troca de modo)" : "")}{(force ? " (entrando de novo)" : "")}");
        try { gen = await ConnectVoiceCore(c, server, where, switching, gen, quiet, force); }
        finally { if (_modeWatchChannel == c.Id) _modeWatchChannel = 0; }
        // a sala mudou de modo enquanto você conectava: confere de novo (não faz nada se já está no modo certo)
        if (_modeDirty && gen == _voiceGen && _voice != null && _voiceChannel?.Id == c.Id)
        {
            _modeDirty = false;
            BeginInvoke(new Action(async () => await SwitchVoiceMode()));
        }
    }

    async Task<int> ConnectVoiceCore(ChannelItem c, ServerItem? server, string where, bool switching, int gen, bool quiet = false, bool force = false)
    {
        VoiceConnectInfo info;
        try { info = await _api.VoiceConnect(c.Id); }
        catch (Exception ex)
        {
            ErrorReporter.Crumb("voz", $"pedido de entrada na sala {c.Id} falhou: {ex.Message}");
            if (gen != _voiceGen) return -1;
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
        if (switching && (_voice == null || _voiceChannel?.Id != c.Id)) return -1;
        if (switching && !force && info.IsLiveKit == _voice is LiveRoomForm) return gen;   // já está no modo certo
        // v5.6: o servidor próprio não funcionou para você há pouco → pede o Tencent antes de abrir (sem ficar tentando de novo)
        if (info.IsLiveKit && LiveKitBlocked && !switching && _voice == null && await AskTrtc(c, "lembrado: o servidor de mídia falhou há pouco nesta conexão"))
        {
            try { info = await _api.VoiceConnect(c.Id); } catch { }
            if (gen != _voiceGen) return -1;
        }
        ErrorReporter.Crumb("voz", $"sala {c.Id}: abrindo {(info.IsLiveKit ? "servidor próprio (só áudio)" : "Tencent (vídeo)")}");
        bool show = !switching || _surface == Surface.Voice;
        var pending = _pendingMedia; _pendingMedia = null;
        try
        {
            _keepVoiceSeat = switching;
            if (info.IsLiveKit) StartLiveRoom(info, c, where, server, show);
            else
            {
                StartVoice(info.Trtc!, c, where, server, show, pending);
                if (_voice is MainForm mf) { mf.Plan = info.Ent; mf.OwnTencent = info.OwnTencent; mf.PremiumRequested += () => BeginInvoke(new Action(OpenPremium)); }   // v6.0
            }
        }
        finally { _keepVoiceSeat = false; }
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
