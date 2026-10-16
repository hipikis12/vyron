using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.3 — Busca de mensagens (from:, in:, has:), mensagens fixadas e "pular para a mensagem"
/// (resultado da busca, fixada, resposta antiga ou notificação), carregando o trecho do histórico ao redor.
/// </summary>
public sealed partial class ChatHomeForm
{
    ResultsDrawer _results = null!;   // v3.6: gaveta dentro da mesma página do chat (um WebView2 só)
    string _searchQuery = "";
    bool _membersBeforeResults;

    void InitSearch()
    {
        _results = new ResultsDrawer(_view);
        _header.SearchSubmitted += async q => await RunSearch(q, 0);
        _header.SearchCleared += () => { if (_results.Mode == "search") CloseResults(); };
        _header.PinsButton.Click += async (_, _) => { if (_results.Visible && _results.Mode == "pins") CloseResults(); else await ShowPins(); };
        _results.CloseRequested += CloseResults;

        // download, código, convites e "pular" de dentro da gaveta já usam os eventos normais do _view
        _view.ResultJumpRequested += async (id, cid) =>
        {
            // v5.7: resposta dentro de um tópico → abre a mensagem do tópico e o tópico
            if (_view.LookupAny(id)?.ThreadId is long root) await JumpToThread(root, cid == 0 ? null : cid);
            else await JumpToMessage(id, cid == 0 ? null : cid);
        };
        _view.UnpinRequested += async id => await SetPinned(id, false);
        _view.ResultsPageRequested += async skip => await RunSearch(_searchQuery, skip);

        _view.JumpRequested += async id => await JumpToMessage(id, null);
        _view.JumpPresentRequested += async () => await ReloadLatest();
        _view.OpenPinsRequested += async () => await ShowPins();
        _view.PinRequested += async (m, pin) => await SetPinned(m.Id, pin);
    }

    void RegisterSearchHandlers(HubConnection hub)
    {
        hub.On<int>("PinsChanged", cid => BeginInvoke(new Action(async () =>
        {
            if (_results.Visible && _results.Mode == "pins" && !_homeMode && cid == _channelId) await ShowPins();
        })));
        hub.On<long>("DirectPinsChanged", conv => BeginInvoke(new Action(async () =>
        {
            if (_results.Visible && _results.Mode == "pins" && InDm && conv == _dmId) await ShowPins();
        })));
    }

    // ── painel lateral ─────────────────────────────────────────
    void OpenResults(string mode, string title)
    {
        if (!_results.Visible)
        {
            _membersBeforeResults = _members.Visible;
            _members.Visible = false;
        }
        _results.Open(mode, title);
        _header.SetPinsActive(mode == "pins");
    }

    void CloseResults()
    {
        if (!_results.Visible) return;
        _results.Visible = false;
        _header.SetPinsActive(false);
        if (!_homeMode && _surface == Surface.Chat) _members.Visible = _membersBeforeResults;
    }

    string ChannelLabel(int channelId) => "# " + (_sidebar.Channels.Items.FirstOrDefault(x => x.Id == channelId)?.Name ?? "canal");

    async Task RunSearch(string query, int skip)
    {
        query = query.Trim();
        if (query.Length == 0) { CloseResults(); return; }
        if (!InDm && _server == null) return;
        _searchQuery = query;
        OpenResults("search", "Resultados da busca");
        _results.View.ShowResultsLoading("search");
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim('"'));
        const string empty = "Nenhum resultado. Tente outras palavras ou filtros: from:usuario, in:canal, has:imagem, has:arquivo, has:link, has:fixada.";
        try
        {
            if (InDm)
            {
                var dm = _dmId;
                var r = await _api.SearchDm(dm, query, skip);
                if (dm != _dmId || _searchQuery != query) return;
                _results.View.SetResults("search", Count(r.Total), r.Total, r.Messages.Select(m => (ToView(m), "")), skip, terms, empty);
            }
            else
            {
                var sid = _server!.Id;
                var r = await _api.Search(sid, query, skip);
                if (_server?.Id != sid || _searchQuery != query) return;
                _results.View.SetResults("search", Count(r.Total), r.Total, r.Messages.Select(m => (ToView(m), ChannelLabel(m.ChannelId))), skip, terms, empty);
            }
        }
        catch (Exception ex)
        {
            _results.View.SetResults("search", "Erro na busca", 0, Array.Empty<(ViewMessage, string)>(), 0, null, ex.Message);
        }

        static string Count(int n) => n == 1 ? "1 resultado" : $"{n:N0} resultados";
    }

    async Task ShowPins()
    {
        if (!InDm && _channelId == 0) return;
        OpenResults("pins", "Mensagens fixadas");
        _results.View.ShowResultsLoading("pins");
        try
        {
            if (InDm)
            {
                var dm = _dmId;
                var list = await _api.DmPins(dm);
                if (dm != _dmId) return;
                _results.View.SetResults("pins", "Mensagens fixadas", list.Count, list.Select(m => (ToView(m), "")), 0, null,
                    "Esta conversa ainda não tem mensagens fixadas. Clique com o botão direito numa mensagem para fixá-la.");
            }
            else
            {
                var cid = _channelId;
                var list = await _api.Pins(cid);
                if (cid != _channelId) return;
                bool canPin = Can(Perm.ManageMessages);
                _results.View.SetResults("pins", "Mensagens fixadas", list.Count, list.Select(m => (ToView(m), "")), 0, null,
                    canPin ? "Este canal não tem nenhuma mensagem fixada... ainda. Clique com o botão direito numa mensagem e escolha \"Fixar mensagem\"."
                           : "Este canal não tem nenhuma mensagem fixada... ainda.");
            }
        }
        catch (Exception ex)
        {
            _results.View.SetResults("pins", "Mensagens fixadas", 0, Array.Empty<(ViewMessage, string)>(), 0, null, ex.Message);
        }
    }

    async Task SetPinned(long id, bool pinned)
    {
        try { if (InDm) await _api.PinDm(id, pinned); else await _api.Pin(id, pinned); }
        catch (Exception ex) { ModernDialog.ShowError(this, pinned ? "Fixar mensagem" : "Desafixar mensagem", ex.Message); }
    }

    // ── pular para uma mensagem ────────────────────────────────
    /// <summary>Abre o canal (se for outro), carrega o trecho ao redor da mensagem e destaca.</summary>
    async Task JumpToMessage(long id, int? channelId)
    {
        if (InDm)
        {
            if (_view.Has(id)) { _view.FocusMessage(id); return; }
            var dm = _dmId;
            try
            {
                var rows = await _api.DmHistory(dm, around: id);
                if (dm != _dmId) return;
                ApplyAround(rows.Select(m => ToView(m)).ToList(), rows.Count(x => x.Id <= id), rows.Count(x => x.Id > id), id);
            }
            catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem", ex.Message); }
            return;
        }
        if (channelId is int cid && cid != _channelId)
        {
            var c = _sidebar.Channels.Items.FirstOrDefault(x => x.Id == cid);
            if (c == null) { ModernDialog.ShowInfo(this, "Mensagem", "Você não tem acesso a esse canal."); return; }
            await OpenText(c, around: id);
            return;
        }
        if (_channelId == 0) return;
        if (_surface != Surface.Chat) ShowTextSurface();
        if (_view.Has(id)) { _view.FocusMessage(id); return; }
        await LoadAround(_channelId, id);
    }

    async Task LoadAround(int channelId, long id)
    {
        try
        {
            var rows = await _api.History(channelId, around: id);
            if (_channelId != channelId) return;
            ApplyAround(rows.Select(m => ToView(m)).ToList(), rows.Count(x => x.Id <= id), rows.Count(x => x.Id > id), id);
            if (rows.Count > 0) _latestInChannel = Math.Max(_latestInChannel, rows[^1].Id);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem", ex.Message); }
    }

    void ApplyAround(List<ViewMessage> rows, int olderCount, int newerCount, long focus)
    {
        int half = ApiClient.PageSize / 2;
        _hasMore = olderCount >= half; _loadingOlder = false;
        _oldestId = rows.Count > 0 ? rows[0].Id : 0;
        _view.SetHistory(rows, _hasMore, detached: newerCount >= half, focus: focus);
    }

    /// <summary>"Ir para o presente": recarrega as mensagens mais recentes.</summary>
    async Task ReloadLatest()
    {
        try
        {
            if (InDm)
            {
                var dm = _dmId;
                var rows = await _api.DmHistory(dm);
                if (dm != _dmId) return;
                _hasMore = rows.Count >= ApiClient.PageSize; _loadingOlder = false;
                _oldestId = rows.Count > 0 ? rows[0].Id : 0;
                _view.SetHistory(rows.Select(m => ToView(m)), _hasMore);
            }
            else if (_channelId != 0)
            {
                var cid = _channelId;
                var rows = await _api.History(cid);
                if (cid != _channelId) return;
                _hasMore = rows.Count >= ApiClient.PageSize; _loadingOlder = false;
                _oldestId = rows.Count > 0 ? rows[0].Id : 0;
                _view.SetHistory(rows.Select(m => ToView(m)), _hasMore);
                if (rows.Count > 0) { _latestInChannel = rows[^1].Id; ReadState.Set(ReadKey(cid), rows[^1].Id); MarkChannelRead(cid, rows[^1].Id); }
            }
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagens", ex.Message); }
    }
}

/// <summary>
/// v3.6: estado do painel de busca/fixadas. Antes era um segundo WebView2 (outro Chromium, dezenas de MB);
/// agora é uma gaveta lateral desenhada pela própria página do chat (Web/chat.html).
/// </summary>
internal sealed class ResultsDrawer
{
    bool _visible;
    public MessageView View { get; }
    public string Mode { get; private set; } = "";
    public event Action? CloseRequested;

    public ResultsDrawer(MessageView view)
    {
        View = view;
        view.ResultsClosed += () => { if (_visible) CloseRequested?.Invoke(); };   // X ou Esc na gaveta
    }

    public bool Visible
    {
        get => _visible;
        set { if (_visible && !value) View.CloseResults(); _visible = value; }
    }

    public void Open(string mode, string title) { Mode = mode; _visible = true; }
}
