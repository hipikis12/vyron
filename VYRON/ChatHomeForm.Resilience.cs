using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v5.6 — Resistência a internet ruim e a portas bloqueadas.
/// • Tempo real (SignalR): tenta reconectar PARA SEMPRE (antes desistia depois de ~40 s e o app ficava "surdo":
///   sem avisos de troca de modo da sala, sem lista de quem está na sala — a origem de salas "partidas").
///   Se nem a primeira conexão deu certo, continua tentando em segundo plano.
/// • Sala só de áudio (servidor próprio) que não conecta para você → a sala passa para o Tencent (funciona até pela porta 443)
///   em vez de te tirar da sala com uma mensagem de erro.
/// • Conexão de voz que cai depois de conectada → entra de novo sozinho (3 quedas em 3 minutos = vai para o Tencent).
/// • Tudo isso deixa rastro nos relatórios de erro (ErrorReporter).
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _appClosing;
    bool _hubLoopRunning;
    DateTime _liveKitBlockedUntil = DateTime.MinValue;   // o servidor de mídia não funcionou para você há pouco
    readonly List<DateTime> _voiceDrops = new();
    bool _rejoining;
    int _enterFailures;

    bool LiveKitBlocked => DateTime.UtcNow < _liveKitBlockedUntil;

    /// <summary>Reconecta o tempo real para sempre: 0 s, 2 s, 5 s, 10 s e depois a cada 15–30 s.
    /// v7.40: com espera aleatória (1ª entre 0 e 3 s, depois ±30%) — servidor reiniciado não recebe todos os apps no mesmo segundo.</summary>
    sealed class ForeverRetry : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext ctx)
        {
            if (ctx.PreviousRetryCount == 0) return TimeSpan.FromMilliseconds(Random.Shared.Next(0, 3000));
            double s = ctx.PreviousRetryCount switch { 1 => 2, 2 => 5, 3 => 10, < 10 => 15, _ => 30 };
            return TimeSpan.FromSeconds(s * (0.7 + Random.Shared.NextDouble() * 0.6));
        }
    }

    void InitResilience()
    {
        FormClosed += (_, _) => _appClosing = true;   // registrado antes de fechar o tempo real: o laço de reconexão para
        ErrorReporter.State = DescribeState;
    }

    /// <summary>O que o app está fazendo (vai junto com cada relatório de erro).</summary>
    string DescribeState()
    {
        var voice = _voice switch { LiveRoomForm => "servidor próprio (só áudio)", MainForm => "Tencent (vídeo)", P2PCallForm => "chamada de DM", null => "nenhuma", _ => _voice.GetType().Name };
        var q = AppSettings.Current.ScreenQuality;
        // v7.21: tela pela placa de vídeo → a qualidade que está saindo de verdade (antes aparecia a escolha do jeito antigo)
        if (Vyron.NativeShare.NativeScreenShare.Current is { IsLive: true } ns)
            q = "placa de vídeo: " + (ns.Quality.Length > 0 ? ns.Quality : "começando") + (ns.ReliefLevel > 0 ? $", escada degrau {ns.ReliefLevel}" : "");
        return $"voz: {voice}; sala {_voiceChannel?.Id.ToString() ?? "-"}; tempo real: {_hub?.State.ToString() ?? "sem"}; câmera: {_video}; tela: {_streaming} ({q}); " +
               $"servidor próprio bloqueado: {LiveKitBlocked}; quedas recentes: {_voiceDrops.Count}";
    }

    void RegisterResilienceHandlers(HubConnection hub)
    {
        hub.Reconnecting += ex => { ErrorReporter.Crumb("tempo-real", "reconectando: " + (ex?.Message ?? "sem detalhe")); return Task.CompletedTask; };
        hub.Reconnected += id => { ErrorReporter.Crumb("tempo-real", "reconectado"); return Task.CompletedTask; };
        hub.Closed += ex =>
        {
            if (_appClosing || _signingOut) return Task.CompletedTask;
            ErrorReporter.Crumb("tempo-real", "fechado: " + (ex?.Message ?? "sem detalhe"));
            try { BeginInvoke(new Action(() => _ = KeepHubAlive())); } catch { }
            return Task.CompletedTask;
        };
    }

    /// <summary>O tempo real caiu de vez (ou não conectou ao abrir o app): tenta de novo em segundo plano até conseguir.</summary>
    async Task KeepHubAlive()
    {
        if (_hubLoopRunning || _hub == null) return;
        _hubLoopRunning = true;
        try
        {
            int attempt = 0;
            while (!_appClosing && !_signingOut && !IsDisposed && _hub != null && _hub.State == HubConnectionState.Disconnected)
            {
                var wait = attempt switch { 0 => 3, 1 => 5, 2 => 10, 3 => 15, _ => 30 };
                attempt++;
                await Task.Delay(TimeSpan.FromSeconds(wait));
                if (_appClosing || _signingOut || IsDisposed || _hub == null || _hub.State != HubConnectionState.Disconnected) break;
                try
                {
                    await _hub.StartAsync();
                    ErrorReporter.Crumb("tempo-real", $"conectado de novo (tentativa {attempt})");
                    await RejoinAfterReconnect();
                    break;
                }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { ErrorReporter.Crumb("tempo-real", $"tentativa {attempt} falhou: {ex.Message}"); }
            }
        }
        catch (Exception ex) { ErrorReporter.Capture("erro", "tempo-real:reconectar", ex); }
        finally { _hubLoopRunning = false; }
    }

    /// <summary>
    /// v5.6.1 — Depois que o tempo real volta: busca as mensagens que chegaram enquanto ele estava fora
    /// (antes elas só apareciam ao trocar de canal) e atualiza não lidas e a lista de DMs.
    /// </summary>
    async Task CatchUpMessages()
    {
        try
        {
            if (!_homeMode && _channelId != 0)
            {
                int cid = _channelId;
                var recent = await _api.History(cid);
                if (cid == _channelId && !_homeMode)
                {
                    var missing = recent.Where(m => _view.Find(m.Id) == null && (_latestInChannel == 0 || m.Id > _latestInChannel)).OrderBy(m => m.Id).ToList();
                    foreach (var m in missing) { _view.Append(ToView(m)); _latestInChannel = Math.Max(_latestInChannel, m.Id); }
                    if (missing.Count > 0) ErrorReporter.Crumb("tempo-real", $"{missing.Count} mensagem(ns) recuperada(s) no canal {cid}");
                }
            }
            if (InDm && _dmId != 0)
            {
                long dm = _dmId;
                var recent = await _api.DmHistory(dm);
                if (InDm && dm == _dmId)
                    foreach (var m in recent.Where(m => _view.Find(m.Id) == null).OrderBy(m => m.Id)) _view.Append(ToView(m));
            }
            await LoadUnread();
            await LoadDms();
        }
        catch (Exception ex) { ErrorReporter.Crumb("tempo-real", "recuperar mensagens falhou: " + ex.Message); }
    }

    // ── sala só de áudio que não conecta / cai ─────────────────
    /// <summary>Não deu para entrar no servidor de mídia próprio: pede o Tencent para a sala (enquanto você estiver nela).</summary>
    async Task OnLiveKitFailed(LiveRoomForm v, string msg)
    {
        if (!ReferenceEquals(_voice, v) || _voiceChannel == null || _voiceChannel.Id <= 0) return;
        var c = _voiceChannel;
        _liveKitBlockedUntil = DateTime.UtcNow.AddMinutes(30);
        ErrorReporter.Crumb("voz", $"servidor próprio falhou na sala {c.Id} ({msg}) → pedindo Tencent");
        if (await AskTrtc(c, msg))
        {
            Toast("Sua internet não alcança o servidor de voz da VYRON: a sala passou para o servidor alternativo.");
            if (ReferenceEquals(_voice, v)) await SwitchVoiceMode();   // normalmente o aviso de troca já chegou; se não, troca agora
            return;
        }
        if (!ReferenceEquals(_voice, v)) return;
        CloseVoice();
        ModernDialog.ShowError(this, "Sala de voz", "Não foi possível conectar ao servidor de voz da VYRON.\n\n" + msg +
            "\n\nSe continuar, peça ao dono do servidor para conferir se as portas 7881 (TCP), 7882 (UDP) e 3478 (TURN) estão liberadas.");
    }

    /// <summary>Pede ao servidor para a sala ficar no Tencent por causa da sua rede. false = sem tempo real agora.</summary>
    async Task<bool> AskTrtc(ChannelItem c, string reason)
    {
        if (_hub == null || _hub.State != HubConnectionState.Connected) return false;
        try
        {
            await _hub.InvokeAsync("VoiceJoin", c.Id);   // garante o lugar na sala (não faz nada se já está)
            await _hub.InvokeAsync("VoiceNeedsTrtc", c.Id, reason);
            return true;
        }
        catch (Exception ex) { ErrorReporter.Crumb("voz", "pedido do Tencent recusado: " + ex.Message); return false; }
    }

    /// <summary>A conexão de voz caiu depois de conectada: entra de novo sozinho.</summary>
    async Task OnVoiceDropped(Form v, string reason)
    {
        if (!ReferenceEquals(_voice, v) || _voiceChannel == null || _voiceChannel.Id <= 0) return;
        if (reason == LiveRoomForm.ElsewhereReason) { VoiceTakenElsewhere(); return; }   // v6.18: não é queda (não conta para ir ao Tencent)
        var now = DateTime.UtcNow;
        _voiceDrops.RemoveAll(t => (now - t).TotalMinutes > 3);
        _voiceDrops.Add(now);
        ErrorReporter.Crumb("voz", $"conexão de voz caiu ({reason}); quedas em 3 min: {_voiceDrops.Count}");
        // caiu 3 vezes em 3 minutos no servidor próprio: a rede não aguenta → Tencent
        if (v is LiveRoomForm lr && _voiceDrops.Count >= 3)
        {
            _voiceDrops.Clear();
            await OnLiveKitFailed(lr, "a conexão caiu várias vezes");
            return;
        }
        Toast("A conexão de voz caiu. Entrando de novo...");
        await Task.Delay(1500);
        // um moderador desconectou você (o aviso chega pelo tempo real e fecha a sala) → não volta
        if (!ReferenceEquals(_voice, v)) return;
        await RejoinVoice();
    }

    /// <summary>Reabre a sala atual (passe de entrada novo), mantendo você "na sala" para os outros.</summary>
    async Task RejoinVoice()
    {
        if (_rejoining || _voice == null || _voiceChannel == null || _voiceChannel.Id <= 0) return;
        _rejoining = true;
        try
        {
            // sem tempo real, o servidor não te considera na sala (e a guarda tiraria você de novo): espera até 30 s por ele
            for (int i = 0; i < 30 && _hub != null && _hub.State != HubConnectionState.Connected && _voice != null; i++) await Task.Delay(1000);
            if (_voice == null || _voiceChannel == null) return;
            if (_switchingMode) { _modeDirty = true; return; }
            _switchingMode = true;
            try { await ConnectVoice(_voiceChannel, _voiceServer, _voiceServerName, switching: true, force: true); }
            finally { _switchingMode = false; }
        }
        catch (Exception ex) { ErrorReporter.Capture("erro", "voz:entrar-de-novo", ex); }
        finally { _rejoining = false; }
    }

    /// <summary>O Tencent recusou a entrada (código negativo) ou tirou você da sala sem você pedir.</summary>
    async Task OnTrtcTrouble(MainForm v, int code, bool exited)
    {
        if (!ReferenceEquals(_voice, v) || _voiceChannel == null) return;
        if (_voiceChannel.Id <= 0) { CloseVoice(); return; }   // chamada de DM antiga pelo Tencent: só fecha
        // motivo da saída (Tencent): 0 = nós mesmos saímos; 1 = o servidor tirou (ex.: a mesma conta entrou em outro computador);
        // 2 = sala encerrada; 3 = problema no servidor → entra de novo
        if (exited && code == 0) return;
        if (exited && code == 1)
        {
            CloseVoice();
            ModernDialog.ShowInfo(this, "Sala de voz", "O servidor de vídeo desconectou você desta sala (a sua conta pode ter entrado nela em outro computador).");
            return;
        }
        if (++_enterFailures > 2)
        {
            _enterFailures = 0;
            CloseVoice();
            ModernDialog.ShowError(this, "Sala de voz", $"Não foi possível entrar na sala de vídeo (código {code}). Confira sua internet e tente de novo.");
            return;
        }
        Toast(exited ? "A sala de vídeo desconectou. Entrando de novo..." : "Não deu para entrar na sala de vídeo. Tentando de novo...");
        await Task.Delay(2000 * _enterFailures);
        if (ReferenceEquals(_voice, v)) await RejoinVoice();
    }
}
