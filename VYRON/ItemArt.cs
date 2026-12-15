using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vyron;

/// <summary>
/// v7.13 — Desenho dos itens do Arsenal (moldura, mascote, banner) em imagem, para as telas nativas do app (cartão de
/// perfil e lista de membros). O desenho é o MESMO da web e das páginas do app (items.js, embutido no VYRON.exe): uma
/// página escondida desenha o SVG num canvas e devolve um PNG, que fica guardado na memória. Só ids do catálogo
/// (items.js ignora o resto); nada vem da internet.
/// v7.42: as imagens ficam guardadas no disco (por versão do items.js) e a página escondida fecha 30 s depois do último
/// desenho — antes ela ficava aberta o tempo todo (um WebView2 a mais na memória só para as molduras).
/// </summary>
internal static class ItemArt
{
    /// <summary>Uma imagem nova ficou pronta (quem desenha itens chama Invalidate).</summary>
    public static event Action? Loaded;

    static readonly Dictionary<string, Image?> Cache = new();
    static readonly Dictionary<int, TaskCompletionSource<string?>> Waiting = new();
    static Form? _host;
    static WebView2? _web;
    static Task<bool>? _ready;
    static int _seq;

    /// <summary>Kind: "frame" (moldura, 150×150 = avatar de 100 no meio), "pet" (100×100) ou "banner" (440×150).</summary>
    public static Image? Get(string? id, string kind)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 40 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '.')) return null;
        var key = kind + ":" + id;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var img)) return img;
            // v7.42: já desenhada antes (mesma versão do items.js) → do disco, sem abrir a página
            var file = FileOf(kind, id);
            if (file != null && File.Exists(file))
            {
                try { var bytes = File.ReadAllBytes(file); using var ms = new MemoryStream(bytes); using var tmp = new Bitmap(ms); var bmp = new Bitmap(tmp); Cache[key] = bmp; return bmp; }
                catch { try { File.Delete(file); } catch { } }
            }
            Cache[key] = null;   // pedido em andamento (null até chegar)
        }
        _ = RenderAsync(key, id, kind);
        return null;
    }

    // ── v7.42: guardadas no disco e a página fecha quando não precisa ──
    static string? _dir;
    static string? FileOf(string kind, string id)
    {
        try
        {
            if (_dir == null)
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("items.js");
                if (s == null) return null;
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s))[..12].ToLowerInvariant();
                var root = Path.Combine(AppPaths.LocalAppData, "VYRON", "itemart");
                _dir = Path.Combine(root, hash);
                Directory.CreateDirectory(_dir);
                try { foreach (var old in Directory.GetDirectories(root)) if (!string.Equals(old, _dir, StringComparison.OrdinalIgnoreCase)) Directory.Delete(old, true); } catch { }
            }
            return Path.Combine(_dir, kind + "_" + id + ".png");
        }
        catch { return null; }
    }

    static System.Windows.Forms.Timer? _idle;
    static void TouchIdle()
    {
        _idle ??= new System.Windows.Forms.Timer { Interval = 30_000 };
        _idle.Tick -= IdleTick; _idle.Tick += IdleTick;
        _idle.Stop(); _idle.Start();
    }
    static void IdleTick(object? s, EventArgs e) { _idle?.Stop(); if (Waiting.Count == 0) Release(); }

    /// <summary>Fecha a página escondida (abre de novo sozinha se precisar desenhar outro item).</summary>
    public static void Release()
    {
        if (Waiting.Count > 0) return;
        try { _idle?.Stop(); } catch { }
        var w = _web; var h = _host;
        _web = null; _host = null; _ready = null;
        try { w?.Dispose(); } catch { }
        try { h?.Dispose(); } catch { }
    }

    static async Task RenderAsync(string key, string id, string kind)
    {
        try
        {
            if (!await Ready() || _web?.CoreWebView2 == null) return;
            TouchIdle();
            int n = ++_seq;
            var tcs = new TaskCompletionSource<string?>();
            Waiting[n] = tcs;
            await _web!.CoreWebView2.ExecuteScriptAsync($"render({n},{JsonSerializer.Serialize(id)},{JsonSerializer.Serialize(kind)})");
            var done = await Task.WhenAny(tcs.Task, Task.Delay(8000));
            Waiting.Remove(n);
            var data = done == tcs.Task ? tcs.Task.Result : null;
            const string prefix = "data:image/png;base64,";
            if (data == null || !data.StartsWith(prefix, StringComparison.Ordinal)) return;
            var bytes = Convert.FromBase64String(data[prefix.Length..]);
            if (FileOf(kind, id) is string f) { try { await File.WriteAllBytesAsync(f, bytes); } catch { } }   // v7.42
            using var ms = new MemoryStream(bytes);
            var bmp = new Bitmap(ms);
            lock (Cache) Cache[key] = bmp;
            Loaded?.Invoke();
        }
        catch { }
    }

    static Task<bool> Ready() => _ready ??= Init();

    static async Task<bool> Init()
    {
        try
        {
            _host = new Form
            {
                ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000), Size = new Size(1, 1), Opacity = 0
            };
            _web = new WebView2 { Dock = DockStyle.Fill };
            _host.Controls.Add(_web);
            _host.Show(); _host.Hide();
            var env = await MessageView.SharedEnvironment();
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsScriptEnabled = true;
            core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith("data:", StringComparison.Ordinal) && e.Uri != "about:blank") e.Cancel = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += (_, e) =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                    int n = doc.RootElement.GetProperty("n").GetInt32();
                    var data = doc.RootElement.TryGetProperty("png", out var p) ? p.GetString() : null;
                    if (Waiting.TryGetValue(n, out var t)) t.TrySetResult(data);
                }
                catch { }
            };
            string js;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("items.js"))
            {
                if (s == null) return false;
                using var r = new StreamReader(s, Encoding.UTF8);
                js = r.ReadToEnd();
            }
            var html = "<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; img-src data:; style-src 'unsafe-inline'\"></head><body><script>" +
                js.Replace("</script", "<\\/script") + "</script><script>" + Renderer + "</script></body></html>";
            var loaded = new TaskCompletionSource<bool>();
            core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            core.NavigateToString(html);
            return await loaded.Task;
        }
        catch { return false; }
    }

    // desenha o SVG do item num canvas (2× para ficar nítido) e manda o PNG para o app
    const string Renderer = @"
function render(n, id, kind) {
  try {
    const I = window.VyItems; let svg = '', w = 100, h = 100;
    if (kind === 'frame') { svg = I.frameSvg(id); w = h = 150; }
    else if (kind === 'pet') { svg = I.petSvg(id, 100); }
    else if (kind === 'banner') { svg = I.bannerSvg(id); w = 440; h = 150; }
    if (!svg) { chrome.webview.postMessage({ n }); return; }
    svg = svg.replace(/^<svg[^>]*?(viewBox=""[^""]+"")[^>]*>/, (m, vb) => '<svg xmlns=""http://www.w3.org/2000/svg"" ' + vb + ' width=""' + w + '"" height=""' + h + '"" fill=""none"" preserveAspectRatio=""xMidYMid slice"">');
    const img = new Image();
    img.onload = () => {
      const c = document.createElement('canvas'); c.width = w * 2; c.height = h * 2;
      c.getContext('2d').drawImage(img, 0, 0, w * 2, h * 2);
      chrome.webview.postMessage({ n, png: c.toDataURL('image/png') });
    };
    img.onerror = () => chrome.webview.postMessage({ n });
    img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg);
  } catch (e) { chrome.webview.postMessage({ n }); }
}";

    // ── o que dá para desenhar sem imagem ──
    /// <summary>Cor do efeito no nome (o gradiente animado da web vira a cor principal dele).</summary>
    public static Color? NameColor(string? id) => id switch
    {
        "name.coral" => Color.FromArgb(255, 138, 107), "name.mare" => Color.FromArgb(34, 228, 214), "name.bioluz" => Color.FromArgb(207, 251, 246),
        "name.canarinho" => Color.FromArgb(255, 223, 0), "name.frevo" => Color.FromArgb(255, 146, 43), "name.boto" => Color.FromArgb(255, 201, 222),
        _ => null
    };

    /// <summary>Selo: texto, fundo e cor do texto (os mesmos de items.js).</summary>
    public static (string Label, Color Back, Color Fore)? Badge(string? id) => id switch
    {
        "badge.mergulhador" => ("Mergulhador", Color.FromArgb(40, 34, 228, 214), Color.FromArgb(94, 234, 212)),
        "badge.cosmonauta" => ("Cosmonauta", Color.FromArgb(46, 167, 139, 250), Color.FromArgb(196, 181, 253)),
        "badge.fundador" => ("Fundador", Color.FromArgb(46, 255, 200, 87), Color.FromArgb(255, 217, 138)),
        "badge.campeao" => ("Campeão", Color.FromArgb(46, 255, 110, 199), Color.FromArgb(255, 154, 214)),
        "badge.arretado" => ("Arretado", Color.FromArgb(46, 250, 176, 5), Color.FromArgb(255, 212, 59)),
        "badge.egua" => ("Égua!", Color.FromArgb(46, 64, 192, 87), Color.FromArgb(140, 233, 154)),
        "badge.bah" => ("Bah, tchê", Color.FromArgb(40, 224, 49, 49), Color.FromArgb(255, 168, 168)),
        "badge.uai" => ("Uai, sô", Color.FromArgb(46, 76, 110, 245), Color.FromArgb(165, 180, 252)),
        "badge.pequi" => ("Pequi", Color.FromArgb(46, 130, 201, 30), Color.FromArgb(192, 235, 117)),
        _ => null
    };

    /// <summary>Desenha a moldura em volta de um avatar (o avatar ocupa o círculo do meio; a moldura passa 25% de cada lado).</summary>
    public static void DrawFrame(Graphics g, string? frameId, Rectangle avatar)
    {
        if (Get(frameId, "frame") is not Image img) return;
        int pad = avatar.Width / 2;
        var r = new Rectangle(avatar.X - pad / 2, avatar.Y - pad / 2, avatar.Width + pad, avatar.Height + pad);
        var q = g.InterpolationMode; g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.DrawImage(img, r);
        g.InterpolationMode = q;
    }
}
