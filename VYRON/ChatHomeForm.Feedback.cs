using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.18 — "💬 fale-com-o-vyron" no topo de todos os servidores: perguntas, reclamações e opiniões para a equipe do VYRON
/// (conversa particular). A resposta da equipe acende uma bolinha vermelha no canal e pisca o VYRON na barra de tarefas.
/// </summary>
public sealed partial class ChatHomeForm
{
    FeedbackDialog? _feedbackDialog;

    void InitFeedback()
    {
        _sidebar.Channels.FeedbackRequested += OpenFeedback;
        ServerLimits.FeedbackChanged += OnFeedbackConfig;
        FormClosed += (_, _) => ServerLimits.FeedbackChanged -= OnFeedbackConfig;
    }

    void OnFeedbackConfig() { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(SyncFeedbackRow)); } catch { } }

    void RegisterFeedbackHandlers(HubConnection hub)
    {
        hub.On<FeedbackEvent>("FeedbackChanged", e => BeginInvoke(new Action(async () =>
        {
            if (_feedbackDialog is { IsDisposed: false } open) { await open.Reload(); SetFeedbackUnread(0); return; }
            if (e.FromStaff)
            {
                SetFeedbackUnread(Math.Max(1, e.Unread));
                if (!ContainsFocus) TaskbarAttention.Flash(this);
            }
        })));
        hub.On<ServerLimits.FeedbackInfo>("FeedbackConfigChanged", f => BeginInvoke(() => ServerLimits.ApplyFeedback(f)));
    }

    void SetFeedbackUnread(int n) => _sidebar.Channels.FeedbackUnread = Math.Max(0, n);

    /// <summary>Mostra (ou esconde) o canal no topo da lista conforme o painel /admin.</summary>
    void SyncFeedbackRow() => _sidebar.Channels.FeedbackName = ServerLimits.FeedbackEnabled && _server != null ? ServerLimits.FeedbackName : null;

    async Task LoadFeedbackUnread()
    {
        if (!ServerLimits.FeedbackEnabled) return;
        try { SetFeedbackUnread(await _api.FeedbackUnread()); } catch { /* sem rede: fica para a próxima resposta */ }
    }

    void OpenFeedback()
    {
        if (_feedbackDialog is { IsDisposed: false } open) { open.Activate(); return; }
        using var d = new FeedbackDialog(_api, _server?.Id);
        _feedbackDialog = d;
        SetFeedbackUnread(0);
        try { d.ShowModal(this); }
        finally { _feedbackDialog = null; }
    }
}
