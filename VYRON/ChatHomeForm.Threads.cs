using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v5.7 — Tópicos (threads) nos canais, emojis personalizados do servidor e integrações (webhooks e bots).
/// • Tópico: conversa paralela a partir de uma mensagem, numa gaveta à direita do chat; as respostas não lotam o canal
///   e embaixo da mensagem aparece "N respostas".
/// • Emojis do servidor: :nome: nas mensagens e nas reações; botão de emojis no campo de mensagem.
/// </summary>
public sealed partial class ChatHomeForm
{
    List<EmojiItem> _emojis = new();
    int _emojiServer;
    static readonly string[] CommonEmojis = { "😀", "😂", "🤣", "😊", "😍", "😎", "🤔", "😅", "😭", "😡", "🥳", "😴", "👍", "👎", "👏", "🙏", "🙌", "💪", "🤝", "👀", "❤️", "🔥", "💯", "✅", "❌", "⭐", "🎉", "🚀", "🎮", "☕", "🍕", "💀" };

    void InitThreads()
    {
        _view.ThreadRequested += async id => await OpenThread(id);
        _view.ThreadSendRequested += async (root, content, replyTo) =>
        {
            if (content.Length > 4000) { ModernDialog.ShowError(this, "Tópico", "A mensagem pode ter no máximo 4000 caracteres."); return; }
            try { await _api.SendThread(root, content, replyTo); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Responder no tópico", ex.Message); }
        };
        _view.ThreadOlderRequested += async (root, before) =>
        {
            int cid = _channelId;
            try
            {
                var page = await _api.GetThread(root, before);
                if (cid == _channelId) _view.PrependThread(root, page.Messages.Select(m => ToView(m)), page.HasMore);
            }
            catch (Exception ex) { _view.PrependThread(root, Array.Empty<ViewMessage>(), false); ErrorReporter.Crumb("chat", "tópico: carregar anteriores falhou: " + ex.Message); }
        };
        // v5.7.2: o botão de emojis abre o seletor da própria página do chat (emojis coloridos, fundo claro nos quadradinhos);
        // o menu antigo fica só para quando a página não está visível
        _composer.EmojiRequested += anchor => { if (_view.Visible && _surface == Surface.Chat) _view.ToggleEmojiPicker(); else ShowEmojiMenu(anchor); };
        _view.EmojiInsertRequested += text => _composer.InsertAtCaret(text);
        // v7.68: figurinhas (canal ou conversa direta, conforme o que está aberto)
        StickerBridge.Attach(this, _api, _view, _composer, async key =>
        {
            var reply = TakeReply();
            if (InDm) await _api.SendDmSticker(_dmId, key, reply);
            else if (_channelId != 0) await _api.SendSticker(_channelId, key, reply);
        }, () => _view.Visible && _surface == Surface.Chat && (InDm || _channelId != 0));
    }

    void RegisterThreadHandlers(HubConnection hub)
    {
        hub.On<ThreadMessageEvent>("ThreadMessageCreated", e => BeginInvoke(() =>
        {
            var m = e.Message;
            if (_homeMode || m.ChannelId != _channelId || m.ThreadId is not long root) return;
            _view.AppendThread(root, ToView(m, e.Attachment));
        }));
        hub.On<int, long, int, DateTime?>("ThreadUpdated", (cid, root, count, last) => BeginInvoke(() =>
        {
            if (!_homeMode && cid == _channelId) _view.SetThreadInfo(root, count, last);
        }));
        hub.On<int>("EmojisChanged", sid => BeginInvoke(new Action(async () =>
        {
            if (_server?.Id == sid) await LoadEmojis(sid, force: true);
        })));
    }

    /// <summary>Abre o tópico de uma mensagem do canal atual (cria na primeira resposta).</summary>
    async Task OpenThread(long rootId)
    {
        if (_homeMode || _channelId == 0) return;
        int cid = _channelId;
        try
        {
            var page = await _api.GetThread(rootId);
            if (cid != _channelId || _homeMode) return;
            var root = ToView(page.Root);
            var text = (root.Attachment?.OriginalName ?? root.Content).Replace("\r", " ").Replace('\n', ' ').Trim();
            if (text.Length > 60) text = text[..60] + "…";
            if (_surface != Surface.Chat) ShowTextSurface();
            _view.ShowThread(root, page.Messages.Select(m => ToView(m)), page.HasMore, text.Length > 0 ? text : "Tópico");
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Tópico", ex.Message); }
    }

    /// <summary>Busca/menção de uma resposta de tópico: abre o canal na mensagem do tópico e o próprio tópico.</summary>
    async Task JumpToThread(long rootId, int? channelId)
    {
        await JumpToMessage(rootId, channelId);
        if (channelId == null || channelId == _channelId) await OpenThread(rootId);
    }

    // ── emojis do servidor ─────────────────────────────────────
    async Task LoadEmojis(int serverId, bool force = false, Task<List<EmojiItem>>? pre = null)
    {
        if (pre == null && !force && _emojiServer == serverId) { _view.SetEmojis(_emojis); return; }
        try
        {
            var list = await (pre ?? _api.Emojis(serverId));
            if (_server?.Id != serverId) return;
            _emojis = list; _emojiServer = serverId;
            foreach (var e in list) AvatarCache.Get(e.Url);   // já baixa as imagens para o menu de emojis
        }
        catch (Exception ex) { _emojis = new(); _emojiServer = 0; ErrorReporter.Crumb("chat", "emojis do servidor: " + ex.Message); }
        _view.SetEmojis(_emojis);
    }

    void ShowEmojiMenu(Control anchor)
    {
        var menu = ModernTheme.Menu();
        var common = new ToolStripMenuItem("Emojis") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var e in CommonEmojis)
        {
            var it = new ToolStripMenuItem(e) { Padding = new Padding(2, 3, 2, 3), Font = new Font("Segoe UI Emoji", 12f) };
            it.Click += (_, _) => _composer.InsertAtCaret(e);
            common.DropDownItems.Add(it);
        }
        EmojiGridRenderer.Apply(common, 8);   // v5.7.1: grade de emojis com fundo próprio (diferente do resto do menu)
        menu.Items.Add(common);
        bool inChannel = !_homeMode && !InDm && _server != null;
        if (inChannel && _emojis.Count > 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            foreach (var em in _emojis.OrderBy(x => x.Name).Take(50))
            {
                var name = em.Name;
                var it = ModernTheme.Item(menu, $":{name}:", (_, _) => _composer.InsertAtCaret($":{name}:"));
                var img = AvatarCache.Get(em.Url);
                if (img != null) { it.Image = img; it.ImageScaling = ToolStripItemImageScaling.SizeToFit; }
            }
        }
        else if (inChannel && Can(Perm.ManageServer))
        {
            menu.Items.Add(new ToolStripSeparator());
            ModernTheme.Item(menu, "Adicionar emojis do servidor...", (_, _) => { if (_server != null) OpenServerSettings(_server, "emojis"); });
        }
        menu.Show(anchor, new Point(anchor.Width, 0), ToolStripDropDownDirection.AboveLeft);
    }

    // ── integrações ────────────────────────────────────────────
    void ShowWebhooks(ChannelItem c)
    {
        using var d = new WebhooksDialog(c);
        d.ShowModal(this);
    }
}
