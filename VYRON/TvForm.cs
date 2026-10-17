using System.Globalization;
using LibVLCSharp.WinForms;
using Vlc = LibVLCSharp.Shared;

namespace Vyron;

/// <summary>
/// v6.23 — Janela do canal de TV: tocador IPTV nativo (LibVLC) com a lista da própria pessoa (servidor IPTV com endereço,
/// porta, usuário e senha, ou uma lista M3U) e as listas públicas que os admins deixaram no canal. Ao vivo, filmes,
/// séries (temporadas/episódios), favoritos, guia "agora/depois", faixas de áudio e legenda, tela cheia e reconexão
/// automática quando o sinal cai. O login e o vídeo vão direto deste computador para a lista; nada passa pelo VYRON.
/// </summary>
internal sealed class TvForm : Form
{
    // ── motor (um só para o app inteiro) ───────────────────────
    static Vlc.LibVLC? _vlc;
    static string? _vlcError;

    static Vlc.LibVLC? Engine()
    {
        if (_vlc != null || _vlcError != null) return _vlc;
        try
        {
            Vlc.Core.Initialize();
            _vlc = new Vlc.LibVLC("--no-video-title-show", "--no-snapshot-preview", "--no-osd");
        }
        catch (Exception ex) { _vlcError = ex.Message; ErrorReporter.Crumb("tv", "LibVLC não abriu: " + ex.Message); }
        return _vlc;
    }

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

    // ── controles ──────────────────────────────────────────────
    readonly Panel _left = new() { Dock = DockStyle.Left, Width = 340, BackColor = ModernTheme.Panel };
    readonly Panel _stage = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    readonly Panel _screen = new() { Dock = DockStyle.Fill, BackColor = Color.Black };   // vídeo + aviso por cima (separado das barras: a ordem de encaixe não muda)
    readonly Panel _top = new() { Dock = DockStyle.Top, Height = 52, BackColor = ModernTheme.Bg };
    readonly Panel _bar = new() { Dock = DockStyle.Bottom, Height = 52, BackColor = ModernTheme.Bg };
    readonly VideoView _video = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    readonly Label _overlay = new() { Dock = DockStyle.Fill, BackColor = Color.Black, ForeColor = ModernTheme.Interactive, TextAlign = ContentAlignment.MiddleCenter, AutoSize = false };
    readonly Label _chanTitle = new() { AutoSize = false, ForeColor = ModernTheme.Text, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly Label _status = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly ModernCombo _source = new();
    readonly IconButton _srcMenu = new(ModernTheme.Glyph.More, "Listas e opções", 34);
    readonly TvTabs _tabs = new("Ao vivo", "Filmes", "Séries", "★ Favoritos");
    readonly ModernCombo _category = new();
    readonly InputBox _search = new("Procurar");
    readonly TvListView _list = new();
    readonly Label _title = new() { AutoSize = false, ForeColor = ModernTheme.Text, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly Label _epg = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly IconButton _favBtn = new(ModernTheme.Glyph.Star, "Favorito", 34);
    readonly IconButton _cfgBtn = new(ModernTheme.Glyph.Settings, "Configurar canal (admins)", 34);
    readonly IconButton _play = new(ModernTheme.Glyph.Play, "Tocar / pausar (Espaço)", 36);
    readonly IconButton _stop = new(ModernTheme.Glyph.Stop, "Parar", 36);
    readonly Label _time = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
    readonly TvSlider _seek = new() { Enabled = false };
    readonly IconButton _mute = new(ModernTheme.Glyph.Volume, "Sem som (M)", 36);
    readonly TvSlider _vol = new() { Live = true, Maximum = 125 };
    readonly IconButton _opts = new(ModernTheme.Glyph.More, "Áudio, legendas e imagem", 36);
    readonly IconButton _full = new(ModernTheme.Glyph.FullScreen, "Tela cheia (F)", 36);
    readonly System.Windows.Forms.Timer _ui = new() { Interval = 500 };
    readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer _retryTimer = new() { Interval = 2500 };
    readonly System.Windows.Forms.Timer _epgTimer = new() { Interval = 60_000 };

    // ── estado ─────────────────────────────────────────────────
    TvProvider? _prov, _currentProv;
    CancellationTokenSource _loadCts = new();
    List<TvItem> _items = new();
    TvItem? _seriesOpen;
    List<TvItem>? _episodes;
    TvItem? _current;
    int _retries;
    DateTime _playingSince;
    bool _started, _filling, _closing, _stopped, _fullscreen, _askedAdd;
    Rectangle _restoreBounds;
    FormWindowState _restoreState;
    Point _lastMouse;
    long _lastMove, _lastBuffer;
    SourceEntry? _currentEntry;
    Vlc.MediaPlayer? _mp;

    string Kind => _tabs.Index switch { 1 => "movie", 2 => "series", _ => "live" };
    bool HideAdult => _cfg.HideAdult || TvStore.Current.HideAdult;

    public int ChannelId => _channel.Id;

    public TvForm(ApiClient api, ServerItem server, ChannelItem channel)
    {
        _api = api; _server = server; _channel = channel;
        Text = $"{channel.Name} • {server.Name} — TV";
        StartPosition = FormStartPosition.CenterScreen; Size = new Size(1280, 760); MinimumSize = new Size(900, 520);
        BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f); KeyPreview = true;
        DarkWindow.Apply(this);

        // esquerda: listas, abas, categorias, busca e canais
        _chanTitle.Font = ModernTheme.Bold(12.5f); _chanTitle.Text = channel.Name;
        _status.Font = ModernTheme.F(8.5f);
        _list.Empty = "Carregando…";
        _left.Controls.AddRange(new Control[] { _chanTitle, _status, _source, _srcMenu, _tabs, _category, _search, _list });
        _left.Resize += (_, _) => LayoutLeft();

        // topo do vídeo: nome, guia e botões
        _title.Font = ModernTheme.Semibold(12f); _epg.Font = ModernTheme.F(9f);
        _cfgBtn.Visible = false;
        _top.Controls.AddRange(new Control[] { _title, _epg, _favBtn, _cfgBtn });
        _top.Resize += (_, _) => LayoutTop();

        // barra do tocador
        _time.Font = ModernTheme.Semibold(9f);
        _bar.Controls.AddRange(new Control[] { _play, _stop, _time, _seek, _mute, _vol, _opts, _full });
        _bar.Resize += (_, _) => LayoutBar();
        _vol.Value = TvStore.Current.Volume;

        _overlay.Font = ModernTheme.F(11f);
        _screen.Controls.Add(_video); _screen.Controls.Add(_overlay);
        _stage.Controls.Add(_screen); _stage.Controls.Add(_bar); _stage.Controls.Add(_top);
        _overlay.BringToFront();
        Controls.Add(_stage); Controls.Add(_left);
        ShowOverlay("Escolha um canal na lista.");

        // eventos
        _source.SelectedIndexChanged += (_, _) => { if (!_filling) _ = OnSourcePicked(); };
        _srcMenu.Click += (_, _) => SourceMenu().Show(_srcMenu, new Point(0, _srcMenu.Height));
        _tabs.Changed += (_, _) => _ = LoadTab();
        _category.SelectedIndexChanged += (_, _) => { if (!_filling) ApplyFilter(); };
        _search.Box.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ApplyFilter(); };
        _list.RowClicked += OnRowClicked;
        _list.RowMenu += (r, p) => RowMenu(r)?.Show(_list, p);
        _favBtn.Click += (_, _) => { if (_current != null && _currentProv != null) ToggleFav(_currentProv.Key, _current); };
        _cfgBtn.Click += (_, _) => _ = ConfigureChannel();
        _play.Click += (_, _) => TogglePause();
        _stop.Click += (_, _) => StopPlayback();
        _mute.Click += (_, _) => ToggleMute();
        _vol.UserChanged += (_, _) => SetVolume((int)_vol.Value);
        _seek.UserChanged += (_, _) => { var mp = _mp; if (mp != null && _current != null && _current.Kind != "live") { var t = _seek.Value; Task.Run(() => { try { mp.Time = t; } catch { } }); } };
        _opts.Click += (_, _) => PlayerMenu().Show(_opts, new Point(0, -4), ToolStripDropDownDirection.AboveRight);
        _full.Click += (_, _) => ToggleFullscreen();
        _video.DoubleClick += (_, _) => ToggleFullscreen();
        _overlay.DoubleClick += (_, _) => { if (_current != null) ToggleFullscreen(); };
        _ui.Tick += (_, _) => Tick();
        _retryTimer.Tick += (_, _) => { _retryTimer.Stop(); if (_current != null && _currentProv != null && !_closing) Play(_current, _currentProv, retry: true); };
        _epgTimer.Tick += (_, _) => { if (_current?.Kind == "live" && _currentProv != null) _ = LoadEpg(_current, _currentProv); };
        Shown += async (_, _) => { LayoutLeft(); LayoutTop(); LayoutBar(); _ui.Start(); await ReloadConfig(first: true); };
    }

    // ── layout ─────────────────────────────────────────────────
    void LayoutLeft()
    {
        int w = _left.ClientSize.Width, h = _left.ClientSize.Height;
        _chanTitle.SetBounds(16, 12, w - 32, 26);
        _status.SetBounds(16, 40, w - 32, 18);
        _source.SetBounds(12, 66, w - 24 - 40, 30);
        _srcMenu.Location = new Point(w - 12 - 34, 64);
        _tabs.SetBounds(8, 106, w - 16, 34);
        _category.SetBounds(12, 148, w - 24, 30);
        _search.SetBounds(12, 188, w - 24, 36);
        _list.SetBounds(0, 234, w, Math.Max(40, h - 234));
    }

    void LayoutTop()
    {
        int w = _top.ClientSize.Width;
        int right = w - 10;
        _favBtn.Location = new Point(right - 34, 9); right -= 38;
        if (_cfgBtn.Visible) { _cfgBtn.Location = new Point(right - 34, 9); right -= 38; }
        _title.SetBounds(16, 6, Math.Max(40, right - 24), 24);
        _epg.SetBounds(16, 29, Math.Max(40, right - 24), 18);
    }

    void LayoutBar()
    {
        int w = _bar.ClientSize.Width, y = (_bar.Height - 36) / 2;
        _play.Location = new Point(8, y); _stop.Location = new Point(46, y);
        _time.SetBounds(90, 0, 120, _bar.Height);
        int right = w - 8;
        _full.Location = new Point(right - 36, y); right -= 38;
        _opts.Location = new Point(right - 36, y); right -= 42;
        _vol.SetBounds(right - 110, (_bar.Height - 20) / 2, 110, 20); right -= 114;
        _mute.Location = new Point(right - 36, y); right -= 44;
        _seek.SetBounds(214, (_bar.Height - 20) / 2, Math.Max(40, right - 214), 20);
    }

    // ── configuração do canal e listas ─────────────────────────
    public async Task ReloadConfig(bool first = false)
    {
        var oldHide = HideAdult;
        try { _cfg = await _api.GetTvConfig(_server.Id, _channel.Id); }
        catch (Exception ex) { if (first) _status.Text = "Não deu para ler as configurações do canal: " + ex.Message; }
        if (IsDisposed) return;
        _cfgBtn.Visible = _cfg.CanManage; LayoutTop();
        FillSources(_currentEntry?.Key);
        if (!first && oldHide != HideAdult && _currentEntry != null) await SelectSource(_currentEntry);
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
            _status.Text = "";
            _list.SetRows(new(), "Adicione a sua lista para começar: em \"＋ Adicionar minha lista…\" logo acima, coloque o endereço, a porta, o usuário e a senha da sua assinatura IPTV (ou o endereço de uma lista M3U).\n\nO login fica só neste computador.");
            _filling = true; _source.SelectedIndex = -1; _filling = false;
            if (!_askedAdd) { _askedAdd = true; BeginInvoke(new Action(() => { if (!IsDisposed && _currentEntry == null) AddAccount(); })); }   // primeira vez: já abre o "adicionar"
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
        _currentEntry = null; _prov = null;   // recarrega (endereço/senha podem ter mudado)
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
        _list.SetRows(new(), "Carregando…");
        try
        {
            var st = await prov.Login(cts.Token);
            if (prov != _prov) return;
            _status.Text = st;
        }
        catch (Exception ex)
        {
            if (prov != _prov || cts.IsCancellationRequested) return;
            _status.Text = "";
            _list.SetRows(new(), TvProvider.Friendly(ex) + (e.Acc != null ? "\n\nPara corrigir: botão ⋯ ao lado › Editar esta lista." : ""));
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
        if (kind == "series" && !prov.HasSeries) { _items = new(); FillCategories(new(), new()); _list.SetRows(new(), "Esta lista não tem séries."); return; }
        _list.SetRows(new(), "Carregando…");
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
            _list.SetRows(new(), TvProvider.Friendly(ex));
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

    // ── lista ──────────────────────────────────────────────────
    bool Matches(string name, string q) =>
        q.Length == 0 || CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, q, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    bool IsCurrent(TvItem it) => _current != null && _currentProv?.Key == _prov?.Key && _current.Kind == it.Kind && _current.Id == it.Id;

    TvListView.Row RowOf(TvItem it) => new()
    {
        Text = it.Name, Item = it,
        Fav = _prov != null && it.Kind != "episode" && TvStore.IsFavorite(_prov.Key, it.Kind, it.Id),
        Playing = IsCurrent(it),
        Sub = it.Kind == "series" ? "série ›" : _tabs.Index == 3 ? it.Kind switch { "live" => "ao vivo", "movie" => "filme", _ => "" } : ""
    };

    void ApplyFilter()
    {
        if (_tabs.Index == 3) { ShowFavorites(); return; }
        if (_seriesOpen != null) { ShowEpisodes(); return; }
        var cat = (_category.SelectedItem as CatEntry)?.Id ?? "";
        var q = _search.Text.Trim();
        var rows = new List<TvListView.Row>();
        foreach (var it in _items)
        {
            if (cat.Length > 0 && it.CategoryId != cat) continue;
            if (!Matches(it.Name, q)) continue;
            rows.Add(RowOf(it));
        }
        _list.SetRows(rows, _items.Count == 0 ? "Nada aqui nesta lista." : "Nada encontrado.");
    }

    void ShowFavorites()
    {
        var key = _prov?.Key ?? "";
        var q = _search.Text.Trim();
        var rows = TvStore.Current.Favorites
            .Where(f => f.Source == key && Matches(f.Name, q))
            .Select(f => RowOf(new TvItem { Kind = f.Kind, Id = f.Id, Name = f.Name, Ext = f.Ext, Url = f.Url }))
            .ToList();
        _list.SetRows(rows, q.Length > 0 ? "Nada encontrado." : "Sem favoritos ainda.\n\nClique com o botão direito num canal, filme ou série (ou na ★ em cima do vídeo) para guardar aqui.");
    }

    async Task OpenSeries(TvItem s)
    {
        var prov = _prov; if (prov == null) return;
        _seriesOpen = s; _episodes = null;
        _list.SetRows(new List<TvListView.Row> { new() { Back = true, Text = s.Name }, new() { Text = "Carregando episódios…" } });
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
            _list.SetRows(new List<TvListView.Row> { new() { Back = true, Text = s.Name }, new() { Text = TvProvider.Friendly(ex) } });
        }
    }

    void ShowEpisodes()
    {
        if (_seriesOpen == null) return;
        var rows = new List<TvListView.Row> { new() { Back = true, Text = _seriesOpen.Name } };
        if (_episodes == null) rows.Add(new() { Text = "Carregando episódios…" });
        else
        {
            var q = _search.Text.Trim();
            rows.AddRange(_episodes.Where(e => Matches(e.Name, q)).Select(RowOf));
            if (_episodes.Count == 0) rows.Add(new() { Text = "Esta série ainda não tem episódios." });
        }
        _list.SetRows(rows);
    }

    void OnRowClicked(TvListView.Row r)
    {
        if (r.Back) { _seriesOpen = null; _episodes = null; ApplyFilter(); return; }
        if (r.Item == null || _prov == null) return;
        if (r.Item.Kind == "series") { _ = OpenSeries(r.Item); return; }
        Play(r.Item, _prov);
    }

    ContextMenuStrip? RowMenu(TvListView.Row r)
    {
        if (r.Item == null || _prov == null) return null;
        var it = r.Item; var prov = _prov; var key = prov.Key;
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
        TvStore.ToggleFavorite(source, it);
        UpdateFavButton();
        if (_tabs.Index == 3) ShowFavorites();
        else foreach (var row in _list.Rows) if (row.Item != null && row.Item.Kind == it.Kind && row.Item.Id == it.Id) { row.Fav = TvStore.IsFavorite(source, it.Kind, it.Id); _list.Refresh(row); }
    }

    void UpdateFavButton()
    {
        bool can = _current != null && _currentProv != null && _current.Kind != "episode";
        _favBtn.Visible = can;
        bool fav = can && TvStore.IsFavorite(_currentProv!.Key, _current!.Kind, _current.Id);
        _favBtn.Glyph = fav ? ModernTheme.Glyph.StarFilled : ModernTheme.Glyph.Star;
        _favBtn.GlyphColor = fav ? Color.Gold : null;
        _favBtn.SetTooltip(fav ? "Tirar dos favoritos" : "Guardar nos favoritos");
    }

    // ── tocador ────────────────────────────────────────────────
    void Ui(Action a)
    {
        if (_closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch { }
    }

    Vlc.MediaPlayer? Player()
    {
        if (_mp != null) return _mp;
        var vlc = Engine();
        if (vlc == null)
        {
            ShowOverlay("O tocador de TV não abriu neste computador.\nReinstale o VYRON pela página de download." + (_vlcError != null ? $"\n\n({_vlcError})" : ""));
            return null;
        }
        var mp = new Vlc.MediaPlayer(vlc) { EnableHardwareDecoding = true, EnableMouseInput = false, EnableKeyInput = false };
        mp.Playing += (_, _) => Ui(OnPlaying);
        mp.Paused += (_, _) => Ui(() => _play.Glyph = ModernTheme.Glyph.Play);
        mp.Stopped += (_, _) => Ui(() => _play.Glyph = ModernTheme.Glyph.Play);
        mp.EndReached += (_, _) => Ui(OnEnded);
        mp.EncounteredError += (_, _) => Ui(OnFailed);
        mp.Buffering += (_, e) =>
        {
            var c = e.Cache; var now = Environment.TickCount64;
            if (c < 100 && now - _lastBuffer < 250) return;
            _lastBuffer = now;
            Ui(() => OnBuffering(c));
        };
        _video.MediaPlayer = mp;
        _mp = mp;
        return mp;
    }

    void Play(TvItem it, TvProvider prov, bool retry = false)
    {
        var url = prov.StreamUrl(it);
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) { ShowOverlay("Endereço do vídeo inválido."); return; }
        var mp = Player(); if (mp == null) return;
        if (!retry) _retries = 0;
        _retryTimer.Stop();
        _current = it; _currentProv = prov;
        _playingSince = DateTime.UtcNow; _started = false;
        _title.Text = it.Name;
        _epg.Text = it.Kind switch { "movie" => "Filme", "episode" => _seriesOpen?.Name ?? "Série", _ => "" };
        _seek.Enabled = it.Kind != "live"; _seek.Value = 0;
        _time.Text = it.Kind == "live" ? "AO VIVO" : "";
        _time.ForeColor = it.Kind == "live" ? ModernTheme.Red : ModernTheme.Muted;
        UpdateFavButton();
        if (!retry) ShowOverlay("Carregando…");
        foreach (var row in _list.Rows) { bool p = row.Item != null && IsCurrent(row.Item); if (row.Playing != p) { row.Playing = p; _list.Refresh(row); } }
        var vlc = _vlc!;
        var buffer = Math.Clamp(TvStore.Current.BufferMs, 300, 10_000);
        Task.Run(() =>
        {
            try
            {
                using var media = new Vlc.Media(vlc, uri, $":network-caching={buffer}", ":http-reconnect");
                mp.Play(media);
            }
            catch (Exception ex) { Ui(() => ShowOverlay("Não deu para abrir: " + ex.Message)); }
        });
        _epgTimer.Stop();
        if (it.Kind == "live") { _ = LoadEpg(it, prov); _epgTimer.Start(); }
    }

    async Task LoadEpg(TvItem it, TvProvider prov)
    {
        string? text = null;
        try { text = await prov.Epg(it, _loadCts.Token); } catch { }
        if (_current == it && !IsDisposed) _epg.Text = text ?? "";
    }

    void OnPlaying()
    {
        _started = true;
        HideOverlay();
        _play.Glyph = ModernTheme.Glyph.Pause;
        var mp = _mp; if (mp == null) return;
        var vol = TvStore.Current.Volume;
        Task.Run(() => { try { mp.Volume = vol; } catch { } });
    }

    void OnBuffering(float cache)
    {
        if (_started || _current == null) return;
        if (cache < 100) ShowOverlay($"Carregando… {cache:0}%");
    }

    void OnFailed()
    {
        if (_current == null) return;
        if (_current.Kind == "live" && _retries < 5)
        {
            _retries++;
            ShowOverlay($"O sinal caiu. Reconectando ({_retries}/5)…");
            _retryTimer.Stop(); _retryTimer.Start();
            return;
        }
        _play.Glyph = ModernTheme.Glyph.Play;
        ShowOverlay(_current.Kind == "live"
            ? "Não deu para abrir este canal agora.\nEle pode estar fora do ar, ou a sua assinatura já está no limite de telas ao mesmo tempo."
            : "Não deu para abrir este vídeo agora.");
    }

    void OnEnded()
    {
        if (_current == null) return;
        if (_current.Kind == "live") { OnFailed(); return; }   // transmissão ao vivo não "acaba": caiu
        _play.Glyph = ModernTheme.Glyph.Play;
        ShowOverlay("Fim.");
    }

    void TogglePause()
    {
        var mp = _mp;
        if (mp == null || _current == null || _currentProv == null) return;
        var state = mp.State;
        if (state == Vlc.VLCState.Playing) Task.Run(() => { try { mp.SetPause(true); } catch { } });
        else if (state == Vlc.VLCState.Paused) Task.Run(() => { try { mp.SetPause(false); } catch { } });
        else Play(_current, _currentProv);
    }

    void StopPlayback()
    {
        var mp = _mp;
        _retryTimer.Stop(); _epgTimer.Stop();
        _current = null; _currentProv = null;
        _title.Text = ""; _epg.Text = ""; _time.Text = ""; _seek.Value = 0; _seek.Enabled = false;
        UpdateFavButton();
        foreach (var row in _list.Rows) if (row.Playing) { row.Playing = false; _list.Refresh(row); }
        ShowOverlay("Escolha um canal na lista.");
        if (mp != null) Task.Run(() => { try { mp.Stop(); } catch { } });
    }

    void ToggleMute()
    {
        var mp = _mp; if (mp == null) return;
        var muted = !mp.Mute;
        Task.Run(() => { try { mp.Mute = muted; } catch { } });
        _mute.Glyph = muted ? ModernTheme.Glyph.Mute : ModernTheme.Glyph.Volume;
        _mute.Strike = muted;
    }

    void SetVolume(int v)
    {
        v = Math.Clamp(v, 0, 125);
        TvStore.Current.Volume = v;
        _vol.Value = v;
        var mp = _mp; if (mp == null) return;
        Task.Run(() => { try { mp.Volume = v; if (mp.Mute && v > 0) mp.Mute = false; } catch { } });
        if (_mute.Strike && v > 0) { _mute.Strike = false; _mute.Glyph = ModernTheme.Glyph.Volume; }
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

    void Seek(long deltaMs)
    {
        var mp = _mp; if (mp == null || _current == null || _current.Kind == "live") return;
        Task.Run(() => { try { var len = mp.Length; mp.Time = Math.Clamp(mp.Time + deltaMs, 0, len > 0 ? len - 1000 : long.MaxValue); } catch { } });
    }

    void Tick()
    {
        var mp = _mp;
        if (mp != null && _current != null && _current.Kind != "live" && _started)
        {
            long len = 0, t = 0;
            try { len = mp.Length; t = mp.Time; } catch { }
            if (len > 0)
            {
                _seek.Maximum = len;
                if (!_seek.Dragging) _seek.Value = Math.Max(0, t);
                _time.Text = $"{Fmt(_seek.Dragging ? _seek.Value : t)} / {Fmt(len)}";
            }
        }
        if (_retries > 0 && _started && DateTime.UtcNow - _playingSince > TimeSpan.FromSeconds(30)) _retries = 0;
        FullscreenIdle();
    }

    static string Fmt(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    void ShowOverlay(string text) { _overlay.Text = text; _overlay.Visible = true; _overlay.BringToFront(); }
    void HideOverlay() => _overlay.Visible = false;

    // ── menus ──────────────────────────────────────────────────
    ContextMenuStrip SourceMenu()
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(240, 0);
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

    ContextMenuStrip PlayerMenu()
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(220, 0);
        var mp = _mp;
        if (mp == null || _current == null)
        {
            var none = ModernTheme.Item(m, "Escolha um canal primeiro", (_, _) => { });
            none.Enabled = false;
            return m;
        }
        void tracks(string title, Vlc.Structures.TrackDescription[] list, int current, Action<int> set)
        {
            var root = new ToolStripMenuItem(title) { Padding = new Padding(2, 5, 2, 5) };
            foreach (var t in list)
            {
                var id = t.Id;
                var name = string.IsNullOrWhiteSpace(t.Name) ? $"Faixa {id}" : t.Name!;
                if (id < 0) name = "Desligado";
                var it = ModernTheme.MakeItem(name, (_, _) => set(id));
                it.Checked = id == current;
                root.DropDownItems.Add(it);
            }
            root.Enabled = root.DropDownItems.Count > 0;
            m.Items.Add(root);
        }
        try
        {
            tracks("Áudio", mp.AudioTrackDescription, mp.AudioTrack, id => Task.Run(() => { try { mp.SetAudioTrack(id); } catch { } }));
            tracks("Legendas", mp.SpuDescription, mp.Spu, id => Task.Run(() => { try { mp.SetSpu(id); } catch { } }));
        }
        catch { }
        var ar = new ToolStripMenuItem("Proporção da imagem") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var (val, label) in new[] { ("", "Automática"), ("16:9", "16:9"), ("4:3", "4:3"), ("fill", "Esticar na janela") })
        {
            var v = val;
            var it = ModernTheme.MakeItem(label, (_, _) =>
            {
                var aspect = v == "fill" ? $"{Math.Max(1, _video.Width)}:{Math.Max(1, _video.Height)}" : v.Length == 0 ? null : v;
                Task.Run(() => { try { mp.AspectRatio = aspect; } catch { } });
            });
            ar.DropDownItems.Add(it);
        }
        m.Items.Add(ar);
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

    // ── tela cheia e teclado ───────────────────────────────────
    void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _restoreState = WindowState;
            _restoreBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _left.Visible = false; _top.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
            _fullscreen = true; _full.Glyph = ModernTheme.Glyph.BackToWindow;
            _lastMouse = Cursor.Position; _lastMove = Environment.TickCount64;
        }
        else
        {
            _fullscreen = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _restoreBounds;
            WindowState = _restoreState == FormWindowState.Minimized ? FormWindowState.Normal : _restoreState;
            _left.Visible = true; _top.Visible = true; _bar.Visible = true;
            _full.Glyph = ModernTheme.Glyph.FullScreen;
        }
    }

    void FullscreenIdle()
    {
        if (!_fullscreen) return;
        var p = Cursor.Position;
        if (p != _lastMouse) { _lastMouse = p; _lastMove = Environment.TickCount64; if (!_bar.Visible) _bar.Visible = true; return; }
        if (_bar.Visible && Environment.TickCount64 - _lastMove > 2500 && !_bar.ClientRectangle.Contains(_bar.PointToClient(p))) _bar.Visible = false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F11: ToggleFullscreen(); return true;
            case Keys.Escape when _fullscreen: ToggleFullscreen(); return true;
            case Keys.PageDown: Zap(1); return true;
            case Keys.PageUp: Zap(-1); return true;
            case Keys.Control | Keys.Right: Seek(10_000); return true;
            case Keys.Control | Keys.Left: Seek(-10_000); return true;
        }
        if (!_search.ContainsFocus)
            switch (keyData)
            {
                case Keys.Space: TogglePause(); return true;
                case Keys.F: ToggleFullscreen(); return true;
                case Keys.M: ToggleMute(); return true;
                case Keys.Add: case Keys.Oemplus: SetVolume(TvStore.Current.Volume + 5); return true;
                case Keys.Subtract: case Keys.OemMinus: SetVolume(TvStore.Current.Volume - 5); return true;
            }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ── fechar ─────────────────────────────────────────────────
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // o vídeo para numa thread à parte ANTES de a janela sumir (o LibVLC desenha nela até parar)
        if (!_stopped && _mp != null && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = true;
            if (_closing) return;
            _closing = true;
            _ui.Stop(); _retryTimer.Stop(); _epgTimer.Stop(); _searchTimer.Stop();
            _loadCts.Cancel();
            TvStore.Save();
            Hide();
            var mp = _mp;
            Task.Run(() => { try { mp.Stop(); } catch { } }).ContinueWith(_ =>
            {
                try { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { _stopped = true; Close(); }); } catch { }
            });
            return;
        }
        _closing = true;
        _ui.Stop(); _retryTimer.Stop(); _epgTimer.Stop(); _searchTimer.Stop();
        _loadCts.Cancel();
        TvStore.Save();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        var mp = _mp; _mp = null;
        try { _video.MediaPlayer = null; } catch { }
        try { mp?.Dispose(); } catch { }
        _ui.Dispose(); _retryTimer.Dispose(); _epgTimer.Dispose(); _searchTimer.Dispose();
        base.OnFormClosed(e);
    }
}
