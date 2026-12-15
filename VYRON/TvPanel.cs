using System.Globalization;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>
/// v6.24 — Canal de TV dentro da área central do VYRON: listas (a da pessoa e as abertas do canal), abas Ao vivo /
/// Filmes / Séries / Favoritos, capas dos filmes e séries, logos dos canais, categorias e busca. Clicar para assistir
/// abre o player em TELA CHEIA, numa janela própria (<see cref="TvPlayerForm"/>), que dá para transmitir na sala de voz.
/// </summary>
internal sealed class TvPanel : Panel
{
    sealed class SourceEntry
    {
        public string Key = "";
        public string Label = "";
        public TvStore.Account? Acc;
        public TvListInfo? List;
        public bool Add;
        public override string ToString() => Label;
    }

    sealed class CatEntry
    {
        public string Id = "";
        public string Label = "";
        public override string ToString() => Label;
    }

    readonly ApiClient _api;
    readonly ServerItem _server;
    readonly ChannelItem _channel;
    TvConfigInfo _cfg = new();
    readonly TvPlayerHost _host = TvPlayerHost.Instance;

    // ── controles ──────────────────────────────────────────────
    readonly Panel _head = new() { Dock = DockStyle.Top, Height = 112, BackColor = ModernTheme.Bg };
    readonly Label _status = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly ModernCombo _source = new();
    readonly IconButton _srcMenu = new(ModernTheme.Glyph.More, "Listas e opções", 34);
    readonly TvTabs _tabs = new("Ao vivo", "Filmes", "Séries", "★ Favoritos");
    readonly ModernCombo _category = new();
    readonly InputBox _search = new("Procurar");
    readonly TvListView _list = new() { Dock = DockStyle.Fill };
    readonly TvGrid _grid = new() { Dock = DockStyle.Fill, Visible = false };
    readonly Panel _now = new() { Dock = DockStyle.Bottom, Height = 58, BackColor = ModernTheme.Panel, Visible = false };
    readonly Label _nowText = new() { AutoSize = false, ForeColor = ModernTheme.Text, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly ModernButton _nowOpen = new("Abrir player", ButtonKind.Primary) { AutoSize = false, Size = new Size(130, 36) };
    readonly ModernButton _nowShare = new("Transmitir na sala", ButtonKind.Secondary) { AutoSize = false, Size = new Size(160, 36) };
    readonly ModernButton _nowStop = new("Parar", ButtonKind.Link) { AutoSize = false, Size = new Size(80, 36) };
    readonly Panel _body = new() { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
    readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer _epgTimer = new() { Interval = 60_000 };

    // ── estado ─────────────────────────────────────────────────
    TvProvider? _prov, _currentProv;
    CancellationTokenSource _loadCts = new();
    List<TvItem> _items = new();
    TvItem? _seriesOpen;
    List<TvItem>? _episodes;
    TvItem? _current;
    SourceEntry? _currentEntry;
    bool _filling, _askedAdd, _loaded;

    string Kind => _tabs.Index switch { 1 => "movie", 2 => "series", _ => "live" };
    bool HideAdult => _cfg.HideAdult || TvStore.Current.HideAdult;
    bool Mine => ReferenceEquals(TvPlayer.Owner, this);

    public int ChannelId => _channel.Id;
    /// <summary>"Ver o chat do canal".</summary>
    public event Action? ChatRequested;
    /// <summary>Transmitir a janela do player na sala de voz. Devolve o aviso para mostrar (null = começou).</summary>
    /// <summary>v6.33: transmite a janela do player (janela, qualidade, som). Picker = a pessoa escolhe a janela no VYRON (a TV sai da frente).</summary>
    public Func<IntPtr, string, bool, TvShareResult>? ShareHandler { get; set; }
    /// <summary>v6.33: para a transmissão da TV.</summary>
    public Action? StopShareHandler { get; set; }
    /// <summary>v6.33: o painel dono do player (para avisar quando a escolha da janela terminou).</summary>
    public static TvPanel? Active => TvPlayer.Owner as TvPanel;

    public TvPanel(ApiClient api, ServerItem server, ChannelItem channel)
    {
        _api = api; _server = server; _channel = channel;
        Dock = DockStyle.Fill; BackColor = ModernTheme.Bg;
        _status.Font = ModernTheme.F(9f);
        _head.Controls.AddRange(new Control[] { _status, _source, _srcMenu, _tabs, _category, _search });
        _head.Resize += (_, _) => LayoutHead();
        _head.Paint += (_, e) => { using var p = new Pen(ModernTheme.Divider); e.Graphics.DrawLine(p, 0, _head.Height - 1, _head.Width, _head.Height - 1); };
        _tabs.Width = 440;

        _nowText.Font = ModernTheme.Semibold(10.5f);
        _now.Controls.AddRange(new Control[] { _nowText, _nowOpen, _nowShare, _nowStop });
        _now.Resize += (_, _) => LayoutNow();

        _body.Controls.Add(_list); _body.Controls.Add(_grid);
        Controls.Add(_body); Controls.Add(_now); Controls.Add(_head);

        _grid.IsFav = it => _prov != null && TvStore.IsFavorite(_prov.Key, it.Kind, it.Id);
        _grid.IsPlaying = IsCurrent;

        _source.SelectedIndexChanged += (_, _) => { if (!_filling) _ = OnSourcePicked(); };
        _srcMenu.Click += (_, _) => SourceMenu().Show(_srcMenu, new Point(0, _srcMenu.Height));
        _tabs.Changed += (_, _) => _ = LoadTab();
        _category.SelectedIndexChanged += (_, _) => { if (!_filling) ApplyFilter(); };
        _search.Box.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ApplyFilter(); };
        _list.RowClicked += OnRowClicked;
        _list.RowMenu += (r, p) => { if (r.Item != null) ItemMenu(r.Item)?.Show(_list, p); };
        _grid.ItemClicked += OnItemClicked;
        _grid.ItemMenu += (it, p) => ItemMenu(it)?.Show(_grid, p);
        _nowOpen.Click += (_, _) => _host.Send(new { cmd = "front" });
        _nowShare.Click += (_, _) => Share();
        _nowStop.Click += (_, _) => StopPlayback();
        _epgTimer.Tick += (_, _) => { if (_current?.Kind == "live" && _currentProv != null && Mine) _ = LoadEpg(_current, _currentProv); };
        _host.Event += OnPlayerEvent;
        _host.Closed += OnPlayerClosed;
        Disposed += (_, _) => { _host.Event -= OnPlayerEvent; _host.Closed -= OnPlayerClosed; _searchTimer.Dispose(); _epgTimer.Dispose(); _loadCts.Cancel(); };
        VisibleChanged += async (_, _) =>
        {
            if (!Visible) return;
            if (!_loaded) { _loaded = true; LayoutHead(); await ReloadConfig(first: true); }
            else await ReloadConfig();   // v6.25: a permissão "Usar a TV" pode ter mudado
        };
    }

    /// <summary>Quem está usando o player agora (um player para o app inteiro).</summary>
    static class TvPlayer { public static object? Owner; }

    // ── layout ─────────────────────────────────────────────────
    void LayoutHead()
    {
        int w = _head.ClientSize.Width;
        int right = w - 16;
        _srcMenu.Location = new Point(right - 34, 14); right -= 40;
        int sw = Math.Min(320, Math.Max(180, w / 3));
        _source.SetBounds(right - sw, 16, sw, 30);
        _status.SetBounds(20, 20, Math.Max(40, right - sw - 32), 22);
        int y2 = 66;
        int tabsW = Math.Min(440, Math.Max(300, w - 560));
        _tabs.SetBounds(12, y2, tabsW, 34);
        int searchW = Math.Min(260, Math.Max(150, (w - tabsW - 60) / 2));
        _search.SetBounds(w - 16 - searchW, y2, searchW, 34);
        _category.SetBounds(12 + tabsW + 12, y2 + 2, Math.Max(120, w - 16 - searchW - 12 - (12 + tabsW + 12)), 30);
    }

    void LayoutNow()
    {
        int w = _now.ClientSize.Width, y = (_now.Height - 36) / 2, right = w - 16;
        _nowStop.Location = new Point(right - _nowStop.Width, y); right -= _nowStop.Width + 8;
        _nowShare.Location = new Point(right - _nowShare.Width, y); right -= _nowShare.Width + 8;
        _nowOpen.Location = new Point(right - _nowOpen.Width, y); right -= _nowOpen.Width + 12;
        _nowText.SetBounds(20, 0, Math.Max(40, right - 20), _now.Height);
    }

    // ── configuração do canal e listas ─────────────────────────
    public async Task ReloadConfig(bool first = false)
    {
        var oldHide = HideAdult;
        try { _cfg = await _api.GetTvConfig(_server.Id, _channel.Id); }
        catch (Exception ex) { if (first) _status.Text = "Não deu para ler as configurações do canal: " + ex.Message; }
        if (IsDisposed) return;
        bool was = _canUse;
        _canUse = _cfg.CanUse;
        ApplyAccess();
        if (!_canUse)
        {
            if (Mine) StopPlayback();
            _loadCts.Cancel(); _prov = null; _currentEntry = null;
            _status.Text = "Sem permissão para usar a TV";
            ShowMessage("Para escolher canais, filmes e séries e transmitir na sala, você precisa de um cargo com a permissão \"Usar a TV\". Peça a um admin do servidor (Configurações do servidor › Cargos).\n\nQuando alguém transmitir na sala de voz, você assiste por lá." + (_cfg.CanManage ? "\n\nVocê pode configurar o canal pelo botão ⋯ no canto de cima." : ""));
            return;
        }
        if (!was && !first) { _currentEntry = null; _prov = null; }
        FillSources(_currentEntry?.Key);
        if (!first && oldHide != HideAdult && _currentEntry != null) { var e = _currentEntry; _currentEntry = null; await SelectSource(e); }
    }

    bool _canUse;

    /// <summary>v6.25: sem "Usar a TV" a pessoa não escolhe nem transmite (o ⋯ fica só para quem configura o canal).</summary>
    void ApplyAccess()
    {
        foreach (var c in new Control[] { _source, _tabs, _category, _search }) c.Visible = _canUse;
        _srcMenu.Visible = _canUse || _cfg.CanManage;
        _nowShare.Visible = _canUse;
    }

    void FillSources(string? select)
    {
        _filling = true;
        try
        {
            _source.Items.Clear();
            foreach (var a in TvStore.Current.Accounts)
                _source.Items.Add(new SourceEntry { Key = "acc:" + a.Id, Label = "👤 " + (a.Name.Length > 0 ? a.Name : "Minha lista"), Acc = a });
            foreach (var l in _cfg.Lists ?? new())
                _source.Items.Add(new SourceEntry { Key = $"srv:{_channel.Id}:{l.Url}", Label = "📡 " + l.Name, List = l });
            _source.Items.Add(new SourceEntry { Key = "add", Label = "＋ Adicionar minha lista…", Add = true });
        }
        finally { _filling = false; }
        var entries = _source.Items.Cast<SourceEntry>().ToList();
        var pick = entries.FirstOrDefault(e => !e.Add && e.Key == select)
                   ?? entries.FirstOrDefault(e => !e.Add && e.Key == TvStore.Current.LastSource)
                   ?? entries.FirstOrDefault(e => !e.Add);
        if (pick == null)
        {
            _currentEntry = null; _prov = null;
            _status.Text = "Nenhuma lista ainda";
            ShowMessage("Adicione a sua lista para começar: em \"＋ Adicionar minha lista…\" (no canto de cima), coloque o endereço, a porta, o usuário e a senha da sua assinatura IPTV — ou o endereço de uma lista M3U.\n\nO login fica só neste computador.");
            _filling = true; _source.SelectedIndex = -1; _filling = false;
            if (!_askedAdd) { _askedAdd = true; BeginInvoke(new Action(() => { if (!IsDisposed && Visible && _currentEntry == null) AddAccount(); })); }
            return;
        }
        if (pick.Key == _currentEntry?.Key && _prov != null) { _currentEntry = pick; _filling = true; _source.SelectedItem = pick; _filling = false; return; }
        _filling = true; _source.SelectedItem = pick; _filling = false;
        _ = SelectSource(pick);
    }

    async Task OnSourcePicked()
    {
        if (_source.SelectedItem is not SourceEntry e) return;
        if (e.Add)
        {
            _filling = true;
            var back = _source.Items.Cast<SourceEntry>().FirstOrDefault(x => !x.Add && x.Key == _currentEntry?.Key);
            if (back != null) _source.SelectedItem = back; else _source.SelectedIndex = -1;
            _filling = false;
            AddAccount();
            return;
        }
        if (e.Key == _currentEntry?.Key) return;
        await SelectSource(e);
    }

    void AddAccount(TvStore.Account? edit = null)
    {
        using var d = new TvAccountDialog(edit);
        if (d.ShowModal(this) != DialogResult.OK || d.Result == null) return;
        var list = TvStore.Current.Accounts;
        var i = list.FindIndex(a => a.Id == d.Result.Id);
        if (i >= 0) list[i] = d.Result; else list.Add(d.Result);
        TvStore.Current.LastSource = "acc:" + d.Result.Id;
        TvStore.Save();
        _currentEntry = null; _prov = null;
        FillSources("acc:" + d.Result.Id);
    }

    void RemoveAccount(TvStore.Account a)
    {
        if (!ModernDialog.Confirm(this, "Remover lista", $"Remover \"{a.Name}\" deste computador? Os favoritos dela também saem.", "Remover", danger: true)) return;
        TvStore.Current.Accounts.RemoveAll(x => x.Id == a.Id);
        TvStore.Current.Favorites.RemoveAll(f => f.Source == "acc:" + a.Id);
        TvStore.Save();
        if (_currentProv?.Key == "acc:" + a.Id) StopPlayback();
        _currentEntry = null; _prov = null;
        FillSources(null);
    }

    async Task SelectSource(SourceEntry e)
    {
        _loadCts.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        TvProvider prov = e.Acc != null
            ? (e.Acc.Kind == "m3u" ? new M3uProvider("acc:" + e.Acc.Id, e.Acc.M3uUrl, false) : new XtreamProvider(e.Acc))
            : new M3uProvider(e.Key, e.List!.Url, true);
        prov.HideAdult = HideAdult;
        _prov = prov; _currentEntry = e;
        TvStore.Current.LastSource = e.Key; TvStore.Save();
        _seriesOpen = null; _episodes = null; _items = new();
        _status.Text = "Conectando…";
        FillCategories(new(), new());
        ShowMessage("Carregando…");
        try
        {
            var st = await prov.Login(cts.Token);
            if (prov != _prov) return;
            _status.Text = st;
        }
        catch (Exception ex)
        {
            if (prov != _prov || cts.IsCancellationRequested) return;
            _status.Text = "A lista não abriu";
            ShowMessage(TvProvider.Friendly(ex) + (e.Acc != null ? "\n\nPara corrigir: botão ⋯ no canto de cima › Editar esta lista." : ""));
            ErrorReporter.Crumb("tv", "lista não abriu: " + ex.GetType().Name);   // sem endereço/login
            return;
        }
        await LoadTab();
    }

    async Task LoadTab()
    {
        _seriesOpen = null; _episodes = null;
        var prov = _prov;
        if (prov == null) return;
        if (_tabs.Index == 3) { FillCategories(new(), new()); ShowFavorites(); return; }
        var kind = Kind;
        if (kind == "series" && !prov.HasSeries) { _items = new(); FillCategories(new(), new()); ShowMessage("Esta lista não tem séries."); return; }
        ShowMessage("Carregando…");
        var ct = _loadCts.Token;
        try
        {
            var (cats, items) = await prov.Load(kind, ct);
            if (prov != _prov || Kind != kind || _tabs.Index == 3) return;
            _items = items;
            FillCategories(cats, items);
            ApplyFilter();
        }
        catch (Exception ex)
        {
            if (prov != _prov || ct.IsCancellationRequested) return;
            _items = new();
            ShowMessage(TvProvider.Friendly(ex));
        }
    }

    void FillCategories(List<TvCategory> cats, List<TvItem> items)
    {
        var count = new Dictionary<string, int>();
        foreach (var it in items) count[it.CategoryId] = count.GetValueOrDefault(it.CategoryId) + 1;
        _filling = true;
        try
        {
            _category.Items.Clear();
            _category.Items.Add(new CatEntry { Id = "", Label = items.Count > 0 ? $"Todas as categorias ({items.Count:N0})" : "Todas as categorias" });
            foreach (var c in cats)
                if (count.TryGetValue(c.Id, out var n) && n > 0) _category.Items.Add(new CatEntry { Id = c.Id, Label = $"{c.Name} ({n:N0})" });
            _category.SelectedIndex = 0;
            _category.Enabled = _tabs.Index != 3 && _category.Items.Count > 1;
        }
        finally { _filling = false; }
    }

    // ── mostrar ────────────────────────────────────────────────
    void ShowMessage(string text) { _grid.Visible = false; _list.Visible = true; _list.SetRows(new(), text); }

    void ShowList(List<TvListView.Row> rows, string empty) { _grid.Visible = false; _list.Visible = true; _list.SetRows(rows, empty); }

    void ShowGrid(List<TvItem> items, string empty) { _list.Visible = false; _grid.Visible = true; _grid.SetItems(items, empty); }

    static bool Matches(string name, string q) =>
        q.Length == 0 || CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, q, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    bool IsCurrent(TvItem it) => _current != null && _currentProv?.Key == _prov?.Key && _current.Kind == it.Kind && _current.Id == it.Id;

    TvListView.Row RowOf(TvItem it) => new()
    {
        Text = it.Name, Item = it, Icon = it.Icon,
        Fav = _prov != null && it.Kind != "episode" && TvStore.IsFavorite(_prov.Key, it.Kind, it.Id),
        Playing = IsCurrent(it),
        Sub = it.Kind == "series" ? "série ›" : _tabs.Index == 3 ? it.Kind switch { "live" => "ao vivo", "movie" => "filme", _ => "" } : ""
    };

    void ApplyFilter()
    {
        if (_prov == null) return;
        if (_tabs.Index == 3) { ShowFavorites(); return; }
        if (_seriesOpen != null) { ShowEpisodes(); return; }
        var cat = (_category.SelectedItem as CatEntry)?.Id ?? "";
        var q = _search.Text.Trim();
        var found = _items.Where(it => (cat.Length == 0 || it.CategoryId == cat) && Matches(it.Name, q)).ToList();
        var empty = _items.Count == 0 ? "Nada aqui nesta lista." : "Nada encontrado.";
        if (Kind == "live") ShowList(found.Select(RowOf).ToList(), empty);
        else ShowGrid(found, empty);   // filmes e séries: capas
    }

    void ShowFavorites()
    {
        var key = _prov?.Key ?? "";
        var q = _search.Text.Trim();
        var rows = TvStore.Current.Favorites
            .Where(f => f.Source == key && Matches(f.Name, q))
            .Select(f => RowOf(new TvItem { Kind = f.Kind, Id = f.Id, Name = f.Name, Ext = f.Ext, Url = f.Url, Icon = f.Icon }))
            .ToList();
        ShowList(rows, q.Length > 0 ? "Nada encontrado." : "Sem favoritos ainda.\n\nClique com o botão direito num canal, filme ou série (ou na ★ do player) para guardar aqui.");
    }

    async Task OpenSeries(TvItem s)
    {
        var prov = _prov; if (prov == null) return;
        _seriesOpen = s; _episodes = null;
        ShowList(new List<TvListView.Row> { new() { Back = true, Text = s.Name }, new() { Text = "Carregando episódios…" } }, "");
        try
        {
            var eps = await prov.Episodes(s, _loadCts.Token);
            if (_seriesOpen != s || prov != _prov) return;
            _episodes = eps;
            ShowEpisodes();
        }
        catch (Exception ex)
        {
            if (_seriesOpen != s) return;
            ShowList(new List<TvListView.Row> { new() { Back = true, Text = s.Name }, new() { Text = TvProvider.Friendly(ex) } }, "");
        }
    }

    void ShowEpisodes()
    {
        if (_seriesOpen == null) return;
        var rows = new List<TvListView.Row> { new() { Back = true, Text = "Voltar — " + _seriesOpen.Name } };
        if (_episodes == null) rows.Add(new() { Text = "Carregando episódios…" });
        else
        {
            var q = _search.Text.Trim();
            rows.AddRange(_episodes.Where(e => Matches(e.Name, q)).Select(RowOf));
            if (_episodes.Count == 0) rows.Add(new() { Text = "Esta série ainda não tem episódios." });
        }
        ShowList(rows, "");
    }

    void OnRowClicked(TvListView.Row r)
    {
        if (r.Back) { _seriesOpen = null; _episodes = null; ApplyFilter(); return; }
        if (r.Item != null) OnItemClicked(r.Item);
    }

    void OnItemClicked(TvItem it)
    {
        if (_prov == null) return;
        if (it.Kind == "series") { _ = OpenSeries(it); return; }
        Play(it, _prov);
    }

    ContextMenuStrip? ItemMenu(TvItem it)
    {
        var prov = _prov; if (prov == null) return null;
        var key = prov.Key;
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(200, 0);
        if (it.Kind != "series") ModernTheme.Item(m, "Assistir", (_, _) => Play(it, prov));
        else ModernTheme.Item(m, "Ver episódios", (_, _) => _ = OpenSeries(it));
        if (it.Kind != "episode")
            ModernTheme.Item(m, TvStore.IsFavorite(key, it.Kind, it.Id) ? "Tirar dos favoritos" : "Guardar nos favoritos", (_, _) => ToggleFav(key, it));
        ModernTheme.Item(m, "Copiar nome", (_, _) => { try { Clipboard.SetText(it.Name); } catch { } });
        return m;
    }

    void ToggleFav(string source, TvItem it)
    {
        if (it.Kind == "episode") return;
        bool on = TvStore.ToggleFavorite(source, it);
        if (_current != null && _currentProv?.Key == source && _current.Kind == it.Kind && _current.Id == it.Id && Mine) _host.Send(new { cmd = "fav", on });
        if (_tabs.Index == 3) ShowFavorites();
        else if (_grid.Visible) _grid.Invalidate();
        else foreach (var row in _list.Rows) if (row.Item != null && row.Item.Kind == it.Kind && row.Item.Id == it.Id) { row.Fav = on; _list.Refresh(row); }
    }

    // ── tocar (player em tela cheia, processo próprio) ─────────
    void Play(TvItem it, TvProvider prov)
    {
        if (!_canUse) return;
        var url = prov.StreamUrl(it);
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out _)) { ModernDialog.ShowError(this, "TV", "Endereço do vídeo inválido."); return; }
        var top = TopLevelControl ?? this;
        var center = top.PointToScreen(new Point(top.Width / 2, top.Height / 2));
        bool ok = _host.Send(new
        {
            cmd = "play", url, title = it.Name, kind = it.Kind,
            sub = it.Kind switch { "movie" => "Filme", "episode" => _seriesOpen?.Name ?? "Série", _ => "" },
            buffer = TvStore.Current.BufferMs, volume = TvStore.Current.Volume, boost = TvStore.Current.Boost,
            shareQ = TvStore.Current.ShareQuality, shareAudio = TvStore.Current.ShareAudio,
            fav = it.Kind != "episode" && TvStore.IsFavorite(prov.Key, it.Kind, it.Id), canFav = it.Kind != "episode",
            x = center.X, y = center.Y
        }, start: true);
        if (!ok) { ModernDialog.ShowError(this, "TV", "Não deu para abrir o player de TV."); return; }
        TvPlayer.Owner = this;
        _current = it; _currentProv = prov;
        _nowText.Text = "▶  Assistindo: " + it.Name;
        _now.Visible = true; LayoutNow();
        RefreshPlaying();
        _epgTimer.Stop();
        if (it.Kind == "live") { _ = LoadEpg(it, prov); _epgTimer.Start(); }
    }

    void RefreshPlaying()
    {
        if (_grid.Visible) _grid.Invalidate();
        foreach (var row in _list.Rows) { bool p = row.Item != null && IsCurrent(row.Item); if (row.Playing != p) { row.Playing = p; _list.Refresh(row); } }
    }

    async Task LoadEpg(TvItem it, TvProvider prov)
    {
        string? text = null;
        try { text = await prov.Epg(it, _loadCts.Token); } catch { }
        if (_current == it && Mine && text != null) _host.Send(new { cmd = "epg", text });
    }

    void StopPlayback()
    {
        if (Mine) _host.Send(new { cmd = "quit" });
        Stopped();
    }

    void Stopped()
    {
        _epgTimer.Stop();
        _current = null; _currentProv = null;
        _now.Visible = false;
        RefreshPlaying();
    }

    void Share()
    {
        // v6.33: a escolha da qualidade aparece no próprio player (por cima da TV)
        if (!Mine || !_host.IsOpen) return;
        if (!_canUse) { ModernDialog.ShowInfo(this, "TV", "Você não tem a permissão \"Usar a TV\" para transmitir neste servidor."); return; }
        _host.Send(new { cmd = "shareMenu" });
    }

    void DoShare(string quality, bool audio)
    {
        quality = ScreenQuality.Normalize(quality);
        TvStore.Current.ShareQuality = quality; TvStore.Current.ShareAudio = audio; TvStore.Save();
        var r = ShareHandler?.Invoke(_host.WindowHandle, quality, audio) ?? new TvShareResult("A transmissão não está disponível aqui.");
        if (r.Picker) { _host.Send(new { cmd = "behind" }); return; }   // volta com PickerDone
        if (r.Message == null) { _host.Send(new { cmd = "sharing", on = true, q = r.Quality ?? quality }); _nowShare.Text = "● Transmitindo"; if (r.Note != null) _host.Send(new { cmd = "toast", text = r.Note }); }
        else if (r.Message.Length > 0) _host.Send(new { cmd = "toast", text = r.Message });
    }

    /// <summary>v6.33: a pessoa terminou de escolher a janela no VYRON (servidor próprio): a TV volta para a frente.</summary>
    public void PickerDone(bool started)
    {
        _host.Send(new { cmd = "front" });
        if (started) { _host.Send(new { cmd = "sharing", on = true }); _nowShare.Text = "● Transmitindo"; }
        else _host.Send(new { cmd = "toast", text = "A transmissão não começou (a janela não foi escolhida)." });
    }

    void Zap(int delta)
    {
        if (_current == null || _currentProv == null || _current.Kind != "live") return;
        var rows = _list.Rows;
        int i = -1;
        for (int k = 0; k < rows.Count; k++) if (rows[k].Item != null && IsCurrent(rows[k].Item!)) { i = k; break; }
        if (i < 0) return;
        for (int k = i + delta; k >= 0 && k < rows.Count; k += delta)
            if (rows[k].Item is { Kind: "live" } next) { Play(next, _currentProv); try { _list.EnsureVisible(k); } catch { } return; }
    }

    void OnPlayerEvent(JsonNode n)
    {
        if (!Mine || IsDisposed) return;
        switch ((string?)n["ev"])
        {
            case "zap": Zap((int?)n["delta"] ?? 1); break;
            case "fav": if (_current != null && _currentProv != null) ToggleFav(_currentProv.Key, _current); break;
            case "share":
                {
                    if (!_canUse) { _host.Send(new { cmd = "toast", text = "Você não tem a permissão \"Usar a TV\" para transmitir neste servidor." }); break; }
                    DoShare((string?)n["quality"] ?? TvStore.Current.ShareQuality, (bool?)n["audio"] ?? TvStore.Current.ShareAudio);
                    break;
                }
            case "stopShare":
                StopShareHandler?.Invoke();
                _host.Send(new { cmd = "sharing", on = false }); _nowShare.Text = "Transmitir na sala";
                break;
            case "volume": TvStore.Current.Volume = Math.Clamp((int?)n["v"] ?? 100, 0, 200); TvStore.Save(); break;
            case "boost": TvStore.Current.Boost = Math.Clamp((int?)n["v"] ?? 1, 0, 2); TvStore.Save(); break;
            case "closed": Stopped(); _nowShare.Text = "Transmitir na sala"; break;
        }
    }

    void OnPlayerClosed()
    {
        if (!Mine) return;
        TvPlayer.Owner = null;
        Stopped();
        _nowShare.Text = "Transmitir na sala";
    }

    // ── menus ──────────────────────────────────────────────────
    ContextMenuStrip SourceMenu()
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(260, 0);
        if (!_canUse)
        {
            if (_cfg.CanManage) ModernTheme.Item(m, "Configurar canal (admins)…", (_, _) => _ = ConfigureChannel());
            return m;
        }
        ModernTheme.Item(m, "Adicionar minha lista…", (_, _) => AddAccount());
        if (_currentEntry?.Acc is { } acc)
        {
            ModernTheme.Item(m, "Editar esta lista…", (_, _) => AddAccount(acc));
            ModernTheme.Item(m, "Remover esta lista", (_, _) => RemoveAccount(acc), danger: true);
        }
        if (_currentEntry != null) ModernTheme.Item(m, "Atualizar a lista", (_, _) => { var e = _currentEntry; _currentEntry = null; _ = SelectSource(e); });
        m.Items.Add(new ToolStripSeparator());
        var adult = ModernTheme.Item(m, _cfg.HideAdult ? "Categorias +18 escondidas (pelos admins)" : "Esconder categorias +18", (_, _) =>
        {
            TvStore.Current.HideAdult = !TvStore.Current.HideAdult; TvStore.Save();
            if (_currentEntry != null) { var e = _currentEntry; _currentEntry = null; _ = SelectSource(e); }
        });
        adult.Checked = HideAdult; adult.Enabled = !_cfg.HideAdult;
        var boost = new ToolStripMenuItem("Reforço de áudio") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var (lvl, label) in new[] { (0, "Normal (como vem)"), (1, "Alto — falas e efeitos no mesmo volume"), (2, "Máximo — para filme muito baixo") })
        {
            var it = ModernTheme.MakeItem(label, (_, _) => { TvStore.Current.Boost = lvl; TvStore.Save(); });
            it.Checked = TvStore.Current.Boost == lvl;
            boost.DropDownItems.Add(it);
        }
        m.Items.Add(boost);
        var buf = new ToolStripMenuItem("Tempo de carregamento (buffer)") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var (ms, label) in new[] { (800, "Rápido (0,8 s) — internet boa"), (1500, "Normal (1,5 s)"), (3000, "Seguro (3 s)"), (6000, "Muito seguro (6 s) — internet instável") })
        {
            var it = ModernTheme.MakeItem(label, (_, _) => { TvStore.Current.BufferMs = ms; TvStore.Save(); });
            it.Checked = TvStore.Current.BufferMs == ms;
            buf.DropDownItems.Add(it);
        }
        m.Items.Add(buf);
        if (_cfg.CanManage)
        {
            m.Items.Add(new ToolStripSeparator());
            ModernTheme.Item(m, "Configurar canal (admins)…", (_, _) => _ = ConfigureChannel());
        }
        return m;
    }

    async Task ConfigureChannel()
    {
        if (!_cfg.CanManage) return;
        using var d = new TvConfigDialog(_api, _server.Id, _channel.Id, _cfg);
        if (d.ShowModal(this) != DialogResult.OK || d.Result == null) return;
        var oldHide = HideAdult;
        _cfg = d.Result;
        FillSources(_currentEntry?.Key);
        if (oldHide != HideAdult && _currentEntry != null) { var e = _currentEntry; _currentEntry = null; await SelectSource(e); }
    }
}

/// <summary>v6.33: resultado de "transmitir a TV na sala". Message null = começou; Picker = a pessoa escolhe a janela no VYRON.</summary>
internal sealed record TvShareResult(string? Message, bool Picker = false, string? Quality = null, string? Note = null);
