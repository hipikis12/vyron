using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.3 — Notificações no estilo Discord: aviso do Windows para menções e DMs, som, botão da barra de
/// tarefas piscando com o número de menções, ícone na bandeja e "fechar" que só esconde a janela.
/// No status "Não perturbe" nada pisca nem toca (o contador continua).
/// </summary>
public sealed partial class ChatHomeForm
{
    readonly NotifyIcon _tray = new() { Text = "VYRON" };
    bool _trayGone;   // v7.83: ícone da bandeja já descartado
    ToolStripMenuItem? _trayMute;
    bool _exiting;
    List<ServerItem> _serverList = new();
    Func<Task>? _toastAction;
    DateTime _toastAt;   // v7.38: quando o último aviso apareceu (clicado depois, pela central de notificações)

    /// <summary>
    /// v7.38: o Windows abriu o VYRON de novo. Traz esta janela; com um convite no comando, entra nele; e se o último aviso
    /// do Windows é recente (até 30 min — o clique veio da central de notificações), abre o que ele mostrava.
    /// </summary>
    async Task OpenedAgain(string[] args)
    {
        if (IsDisposed) return;
        RestoreFromTray();
        var invite = args.Select(a => a.Contains("convite", StringComparison.OrdinalIgnoreCase) ? InviteBus.ParseCode(a) : null).FirstOrDefault(c => c != null);
        if (invite != null) { await JoinByCode(invite); return; }
        var go = _toastAction;
        if (go != null && DateTime.UtcNow - _toastAt < TimeSpan.FromMinutes(30)) { _toastAction = null; try { await go(); } catch { } }
    }

    void InitNotifications()
    {
        Icon = AppIcon.Get();
        _tray.Icon = AppIcon.Small();
        var menu = ModernTheme.Menu(); menu.MinimumSize = new Size(220, 0);
        var open = ModernTheme.Item(menu, "Abrir o VYRON", (_, _) => RestoreFromTray());
        open.Font = ModernTheme.Semibold(10f);
        _trayMute = ModernTheme.Item(menu, "Silenciar notificações", (_, _) =>
        {
            var s = AppSettings.Current.Clone(); s.DesktopNotifications = !s.DesktopNotifications; s.NotificationSound = s.DesktopNotifications; AppSettings.Save(s);
        });
        ModernTheme.Item(menu, "Configurações", (_, _) => { RestoreFromTray(); OpenSettings(); });
        ToolStripItem? updItem = null;
        updItem = ModernTheme.Item(menu, "Procurar atualizações", async (_, _) =>
        {
            // v5.9.1: bloqueia enquanto procura (o item fica cinza com "Procurando...")
            if (updItem == null || !updItem.Enabled) return;
            updItem.Enabled = false; updItem.Text = "Procurando atualizações...";
            try { RestoreFromTray(); await AppUpdater.CheckAsync(this, userAsked: true); }
            finally { updItem.Enabled = true; updItem.Text = "Procurar atualizações"; }
        });
        menu.Items.Add(new ToolStripSeparator());
        ModernTheme.Item(menu, "Sair do VYRON", (_, _) => ExitApp(), danger: true);
        menu.Opening += (_, _) => { if (_trayMute != null) _trayMute.Text = AppSettings.Current.DesktopNotifications ? "Silenciar notificações" : "Reativar notificações"; };
        _tray.ContextMenuStrip = menu;
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        _tray.BalloonTipClicked += async (_, _) =>
        {
            RestoreFromTray();
            var go = _toastAction; _toastAction = null;
            if (go != null) { try { await go(); } catch { } }
        };

        FormClosing += (_, e) =>
        {
            if (_exiting || e.CloseReason != CloseReason.UserClosing || !AppSettings.Current.CloseToTray) return;
            e.Cancel = true;
            Hide();
            if (!AppSettings.Current.TrayHintShown)
            {
                _tray.ShowBalloonTip(5000, "O VYRON continua aberto", "Ele fica aqui na bandeja para avisar de mensagens e chamadas. Clique com o botão direito no ícone para sair.", ToolTipIcon.Info);
                var s = AppSettings.Current.Clone(); s.TrayHintShown = true; AppSettings.Save(s);
            }
        };
        FormClosed += (_, _) => { _trayGone = true; _tray.Visible = false; _tray.Dispose(); SingleInstance.SetHandler(null); };
        // v7.38: abriram o VYRON de novo (atalho, menu Iniciar, ou o aviso clicado na central de notificações do Windows):
        // esta janela vem para a frente e abre o que o aviso mostrava, em vez de nascer uma segunda janela
        SingleInstance.SetHandler(args => BeginInvoke(new Action(async () => await OpenedAgain(args))));
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) _restoreState = WindowState; };   // v7.13
        Activated += (_, _) => TaskbarAttention.StopFlash(this);
        VisibleChanged += (_, _) => { TaskbarAttention.Invalidate(); if (Visible) BeginInvoke(new Action(UpdateAttention)); };
    }

    void RegisterNotificationHandlers(HubConnection hub)
    {
        hub.On<MentionNotificationItem>("MentionNotification", n => BeginInvoke(() => OnMention(n)));
        hub.On<string, long, long>("ReadSync", (kind, id, _) => { try { BeginInvoke(() => OnReadSync(kind, id)); } catch { } });   // v7.87
    }

    bool WindowFocused => Visible && WindowState != FormWindowState.Minimized && (Form.ActiveForm == this || ContainsFocus);
    bool DoNotDisturb => _myStatus.Equals("Busy", StringComparison.OrdinalIgnoreCase);

    FormWindowState _restoreState = FormWindowState.Maximized;
    void RestoreFromTray()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = _restoreState;   // v7.13: volta do jeito que estava (antes sempre maximizava)
        Activate();
        TaskbarAttention.StopFlash(this);
    }

    /// <summary>v7.42: abriu com o Windows — fica só na bandeja (as chamadas tocam e a janela abre por cima).</summary>
    internal void HideToTrayAtStartup()
    {
        _restoreState = FormWindowState.Maximized;
        Hide();
        if (!AppSettings.Current.TrayStartHintShown)
        {
            _tray.ShowBalloonTip(6000, "O VYRON abriu com o Windows", "Ele fica aqui na bandeja para tocar nas chamadas e avisar de mensagens. Dá para desligar em Configurações › Notificações.", ToolTipIcon.Info);
            var s = AppSettings.Current.Clone(); s.TrayStartHintShown = true; AppSettings.Save(s);
        }
    }

    void ExitApp()
    {
        ClearVoiceResume();   // v6.14: saiu do VYRON de propósito
        _exiting = true;
        _tray.Visible = false;
        Close();
    }

    // ── v7.87: lido aqui ou em outro aparelho → o "não lida" e o aviso somem na hora ──
    void OnReadSync(string kind, long id)
    {
        if (IsDisposed) return;
        var key = kind + "-" + id;
        InAppToast.Dismiss(key);
        if (kind == "ch")
        {
            if (_unread.Remove((int)id)) RefreshUnreadUi();
        }
        else if (kind == "dm")
        {
            if (_dms.Any(d => d.Id == id && d.Unread > 0))
            {
                _dms = _dms.Select(d => d.Id == id ? d with { Unread = 0 } : d).ToList();
                _dmList.SetItems(_dms);
                UpdateHomeBadge();
            }
        }
    }

    // ── chegadas ───────────────────────────────────────────────
    void OnMention(MentionNotificationItem n)
    {
        if (n.AuthorId == ClientSession.UserId) return;
        bool viewing = !_homeMode && n.ChannelId == _channelId;
        if (viewing && WindowFocused && (n.ThreadId == null || n.ThreadId == _view.ThreadRootId)) return;
        // v5.7: resposta num tópico abre o tópico
        Alert($"{n.AuthorName} (#{n.ChannelName}, {n.ServerName})", n.Preview, viewing, async () =>
        {
            if (n.ThreadId is long root) { await OpenFromNotification(n.ServerId, n.ChannelId, root); if (n.ChannelId == _channelId) await OpenThread(root); }
            else await OpenFromNotification(n.ServerId, n.ChannelId, n.MessageId);
        }, key: $"ch-{n.ChannelId}");
    }

    void OnDirectNotification(DirectNotificationItem n)
    {
        bool viewing = InDm && n.ConversationId == _dmId;
        if (!(viewing && WindowFocused))
        {
            var name = !string.IsNullOrWhiteSpace(n.SenderName) ? n.SenderName : _dms.FirstOrDefault(d => d.Id == n.ConversationId)?.Name ?? "Mensagem direta";
            Alert(name, n.Preview, viewing, async () =>
            {
                await LoadDms();
                var d = _dms.FirstOrDefault(x => x.Id == n.ConversationId);
                if (d != null) { await OpenDm(d); await JumpToMessage(n.MessageId, null); }
            }, "dm", key: $"dm-{n.ConversationId}");
        }
        _ = LoadDms();
    }

    /// <summary>Som + aviso do Windows + piscar, conforme as configurações e o status.</summary>
    void Alert(string title, string text, bool sameConversation, Func<Task> open, string sound = "notify", string? key = null)
    {
        var s = AppSettings.Current;
        if (DoNotDisturb) return;
        bool focused = WindowFocused;
        if (s.NotificationSound && (!focused || !sameConversation)) NotifySound.Play(sound);   // v6.22: som escolhido no painel
        // v7.13: com o VYRON na frente, mas em outra conversa: aviso dentro do app (antes só tocava o som)
        if (focused) { if (!sameConversation && s.DesktopNotifications) InAppToast.Show(this, title, text, open, key); return; }
        if (s.TaskbarFlash) TaskbarAttention.Flash(this);
        if (s.DesktopNotifications)
        {
            _toastAction = open; _toastAt = DateTime.UtcNow;
            _tray.ShowBalloonTip(6000, title, string.IsNullOrWhiteSpace(text) ? " " : text, ToolTipIcon.None);
        }
    }

    async Task OpenFromNotification(int serverId, int channelId, long messageId)
    {
        if (_homeMode || _server?.Id != serverId)
        {
            var s = _serverList.FirstOrDefault(x => x.Id == serverId);
            if (s == null) { await LoadServers(serverId); s = _serverList.FirstOrDefault(x => x.Id == serverId); }
            if (s != null && (_homeMode || _server?.Id != serverId)) await SelectServer(s);
        }
        await JumpToMessage(messageId, channelId);
    }

    /// <summary>Contador de menções (canais + DMs): título da janela, selo na barra de tarefas e ícone da bandeja.
    /// v7.81: em chamada, o título, o selo, o texto da miniatura e o da bandeja mostram a sala, e a miniatura
    /// ganha os botões de microfone, fone e sair (ver ChatHomeForm.CallTaskbar.cs).</summary>
    void UpdateAttention()
    {
        if (_trayGone || IsDisposed || Disposing) return;   // v7.83: o app está fechando (a janela da chamada fecha depois do ícone da bandeja)
        int count = _unread.Values.Sum(x => x.Mentions) + _dms.Sum(d => d.Unread);
        var call = CallTaskbarInfo();
        var title = (count > 0 ? $"({count}) " : "") + (call is { } ci ? $"🔊 {ci.Short} — VYRON" : "VYRON");
        if (Text != title) Text = title;
        TaskbarAttention.SetBadge(this, count, call?.Kind, call?.Long);
        TaskbarAttention.SetTooltip(this, call is { } c2 ? "VYRON — " + c2.Long + (count > 0 ? $" • {count} menç{(count == 1 ? "ão" : "ões")}" : "") : null);
        TaskbarAttention.SetThumbButtons(this, call != null, MicOff || _serverMuted, _deafened || _serverDeafened);
        try { _tray.Icon = count > 0 ? AppIcon.Get(true) : AppIcon.Small(); } catch (NullReferenceException) { return; } catch (ObjectDisposedException) { return; }
        var tray = call is { } c3 ? "VYRON — " + c3.Long : count > 0 ? $"VYRON — {count} menç{(count == 1 ? "ão" : "ões")} não lida{(count == 1 ? "" : "s")}" : "VYRON";
        _tray.Text = tray.Length > 120 ? tray[..119] + "…" : tray;
    }

    // ── configurações ──────────────────────────────────────────
    /// <summary>v3.9/v6.1: as cores são lidas quando as janelas são criadas — trocar de tema/visual reinicia o app.</summary>
    public void RestartForTheme()
    {
        _exiting = true; _keepVoiceOnRestart = true;   // v6.14: volta para a sala depois de reiniciar
        try { CloseVoice(); } catch { }
        _tray.Visible = false;
        SingleInstance.Release();   // v7.38: a cópia nova precisa poder abrir
        Application.Restart();
    }

    void OpenSettings(string section = "voice")
    {
        bool inCall = _voice != null || TrtcEngine.InCall;   // v3.8: inclui chamada aberta em outra janela
        DialogResult result;
        AppSettings chosen;
        string action;
        using (var d = new SettingsDialog(inCall, section))
        {
            result = d.ShowModal(this);
            chosen = d.Result;
            action = d.AccountAction;
        }
        if (result != DialogResult.OK && result != DialogResult.Retry) return;
        var oldTheme = ModernTheme.CurrentTheme;
        if (result == DialogResult.OK) { AppSettings.Save(chosen); AutoStart.Apply(); }   // v7.42: abrir junto com o Windows   // a sala de voz (embutida ou em outra janela) reaplica pelo evento AppSettings.Changed
        if (result == DialogResult.OK && chosen.HideIpAlways != PrivacyState.HideIp)   // v6.3: ocultar IP fica na conta (o servidor confere o plano)
            BeginInvoke(new Action(async () => { if (await PrivacyState.SetAsync(_api, chosen.HideIpAlways) is string err) ModernDialog.ShowError(this, "Ocultar meu IP", err); }));
        // v3.9: tema novo só vale depois de reiniciar (as cores são lidas quando as janelas são criadas)
        if (result == DialogResult.OK && chosen.Theme != oldTheme && !ModernTheme.PremiumActive &&
            ModernDialog.Confirm(this, "Tema da VYRON", SavedSession.Exists ? "Reiniciar o VYRON agora para aplicar o novo tema?" : "Reiniciar o VYRON agora para aplicar o novo tema? Você vai precisar entrar de novo (marque \"Manter conectado\" para entrar direto).", "Reiniciar agora"))
        {
            RestartForTheme();
            return;
        }
        if (result != DialogResult.Retry) return;
        BeginInvoke(new Action(async () =>
        {
            switch (action)
            {
                case "profile": await OpenProfileSettings(); break;
                case "premium": OpenPremium(); await PlanState.RefreshAsync(_api); await PrivacyState.RefreshAsync(_api); break;   // v6.3
                case "password": await ChangePassword(); break;
                case "logout": SignOut(null); break;
                case "logoutAll": await LogoutEverywhere(); break;
                case "sessions": { using var d = new SessionsDialog(_api); d.ShowModal(this); if (d.EndedCurrent) SignOut(null); } break;   // v6.2
                case "mydata": await ExportMyData(); break;
                case "deleteAccount": await DeleteAccount(); break;
                case "deactivate": await DeactivateAccount(); break;
                case "theme": RestartForTheme(); break;   // v6.1: salvou o visual Premium e pediu para reiniciar
            }
        }));
    }
}
