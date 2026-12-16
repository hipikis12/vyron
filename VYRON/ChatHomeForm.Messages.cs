using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.2 — Ações nas mensagens (responder, editar, excluir, reagir) em canais e DMs,
/// e canais/servidores com mensagens não lidas e menções.
/// </summary>
public sealed partial class ChatHomeForm
{
    long? _replyTo;
    readonly Dictionary<int, (int ServerId, int Mentions)> _unread = new();
    long _latestInChannel;

    void InitMessageActions()
    {
        _view.NameOf = uid => _members.Members.FirstOrDefault(m => m.UserId == uid)?.Name ?? (_dm != null && _dm.OtherUserId == uid ? _dm.Name : $"Usuário {uid}");
        _view.ReplyRequested += StartReply;
        _view.EditRequested += async (id, content) =>
        {
            try { if (InDm) await _api.EditDm(id, content); else await _api.EditMessage(id, content); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Editar mensagem", ex.Message); }
        };
        _view.DeleteRequested += async m => await DeleteMessage(m);
        _view.ReactRequested += async (id, emoji) =>
        {
            try { if (InDm) await _api.ReactDm(id, emoji); else await _api.React(id, emoji); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Reação", ex.Message); }
        };
        _composer.ReplyCancelled += () => { _replyTo = null; _view.SetReplying(null); };
        _composer.EnableMentions(() => !_homeMode && !InDm ? _channelId : 0, cid => _api.Mentionable(cid));   // v6.60: "@" em canais
        if (_composer.Mentions != null) _composer.Mentions.CanMentionAll = () => !_homeMode && !InDm && Can(Perm.ManageMessages);   // v7.75: @all
        _composer.EditLastRequested += () => _view.EditLast();
        Activated += (_, _) =>
        {
            if (!_homeMode && _channelId != 0 && _unread.ContainsKey(_channelId) && _latestInChannel > 0) MarkChannelRead(_channelId, _latestInChannel);
        };
    }

    void RegisterMessageHandlers(HubConnection hub)
    {
        hub.On<ChatMessage>("MessageUpdated", m => BeginInvoke(() =>
        {
            if (_homeMode || m.ChannelId != _channelId) return;
            if (m.ThreadId != null && m.ThreadId != _view.ThreadRootId) return;   // v5.7: resposta de um tópico que não está aberto
            _view.UpdateMessage(ToView(m, _view.FindAny(m.Id)?.Attachment));
        }));
        hub.On<int, long>("MessageDeleted", (cid, id) => BeginInvoke(() => { if (!_homeMode && cid == _channelId) { _view.RemoveMessage(id); if (_replyTo == id) CancelReply(); } }));
        hub.On<int, long, List<ReactionItem>>("ReactionsChanged", (cid, id, list) => BeginInvoke(() => { if (!_homeMode && cid == _channelId) _view.SetReactions(id, list); }));
        hub.On<DirectMessageItem>("DirectMessageUpdated", m => BeginInvoke(() => { if (InDm && m.ConversationId == _dmId) _view.UpdateMessage(ToView(m)); }));
        hub.On<long, long>("DirectMessageDeleted", (conv, id) => BeginInvoke(() => { if (InDm && conv == _dmId) { _view.RemoveMessage(id); if (_replyTo == id) CancelReply(); } }));
        hub.On<long, long, List<ReactionItem>>("DirectReactionsChanged", (conv, id, list) => BeginInvoke(() => { if (InDm && conv == _dmId) _view.SetReactions(id, list); }));
        hub.On<int, int, long, List<int>>("ChannelActivity", (sid, cid, mid, mentioned) => BeginInvoke(() =>
        {
            bool viewing = !_homeMode && cid == _channelId;
            if (viewing) _latestInChannel = Math.Max(_latestInChannel, mid);
            if (viewing && (ContainsFocus || Form.ActiveForm == this)) { MarkChannelRead(cid, mid); return; }
            var cur = _unread.TryGetValue(cid, out var u) ? u : (sid, 0);
            _unread[cid] = (sid, cur.Item2 + (mentioned.Contains(ClientSession.UserId) ? 1 : 0));
            RefreshUnreadUi();
        }));
    }

    // ── responder ──────────────────────────────────────────────
    void StartReply(ViewMessage m)
    {
        _replyTo = m.Id;
        _composer.ShowReply(m.AuthorName);
        _view.SetReplying(m.Id);
    }

    void CancelReply()
    {
        _replyTo = null;
        _composer.HideReply();
        _view.SetReplying(null);
    }

    long? TakeReply()
    {
        var r = _replyTo;
        if (r != null) CancelReply();
        return r;
    }

    async Task DeleteMessage(ViewMessage m)
    {
        var preview = m.Attachment?.OriginalName ?? m.Content;
        if (preview.Length > 160) preview = preview[..160] + "…";
        if (!ModernDialog.Confirm(this, "Excluir mensagem", $"Tem certeza de que deseja excluir esta mensagem?\n\n{m.AuthorName}: {preview}", "Excluir", danger: true)) return;
        try { if (InDm) await _api.DeleteDm(m.Id); else await _api.DeleteMessage(m.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Excluir mensagem", ex.Message); }
    }

    // ── não lidas ──────────────────────────────────────────────
    async Task LoadUnread()
    {
        List<UnreadItem> list;
        try { list = await _api.Unread(); } catch { return; }
        _unread.Clear();
        foreach (var u in list) if (!(u.ChannelId == _channelId && !_homeMode)) _unread[u.ChannelId] = (u.ServerId, u.Mentions);
        RefreshUnreadUi();
    }

    void MarkChannelRead(int channelId, long messageId)
    {
        if (messageId <= 0) return;
        _unread.Remove(channelId);
        InAppToast.Dismiss($"ch-{channelId}");   // v7.87: abriu → o aviso desta sala some
        RefreshUnreadUi();
        _ = _api.MarkRead(channelId, messageId).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    void RefreshUnreadUi()
    {
        var list = _sidebar.Channels;
        list.UnreadChannels.Clear(); list.Mentions.Clear();
        foreach (var (cid, info) in _unread)
        {
            if (_server?.Id != info.ServerId) continue;
            list.UnreadChannels.Add(cid);
            if (info.Mentions > 0) list.Mentions[cid] = info.Mentions;
        }
        list.Invalidate();
        _rail.SetServerUnread(_unread.Values.GroupBy(x => x.ServerId).ToDictionary(g => g.Key, g => (true, g.Sum(x => x.Mentions))));
        UpdateAttention();
    }

    // ── permissões e dados da mensagem ─────────────────────────
    static readonly string[] AttachmentTypes = { "File", "Image", "Video" };

    bool CanDeleteChannelMessage(int authorId) => authorId == ClientSession.UserId || Can(Perm.ManageMessages);

    (string Color, string Avatar) LookOf(int userId)
    {
        var member = _members.Members.FirstOrDefault(x => x.UserId == userId);
        var color = member == null ? ModernTheme.Text : MemberColor(member);
        return (ColorTranslator.ToHtml(Color.FromArgb(color.R, color.G, color.B)), member?.AvatarUrl ?? "");
    }
}
