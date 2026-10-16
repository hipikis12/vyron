using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace Vyron;

/// <summary>
/// v6.13 — "Testar conexão": confere cada etapa do caminho até o VYRON e mostra qual falhou, com a dica do que fazer.
/// Internet → DNS do Windows → DNS seguro → IPv4 → IPv6 → HTTPS (e quem abriu a conexão segura) → tempo real →
/// servidor de voz (endereço, TCP e UDP) → navegador embutido → relógio do PC. Botão para copiar o resultado.
/// v6.19: compara o DNS do Windows com os DNS seguros (qual é o mais rápido aqui) e mede a qualidade da rota até a voz
/// (ida e volta, variação e perda) — o que de fato decide a tela e o áudio.
/// </summary>
internal sealed class ConnectionTestDialog : ModernModal
{
    readonly ListBox _list = new() { Dock = DockStyle.Fill };
    readonly Label _summary = new() { Dock = DockStyle.Bottom, Height = 70, ForeColor = ModernTheme.TextNormal, Font = ModernTheme.F(10f), BackColor = Color.Transparent };
    readonly StringBuilder _report = new();
    readonly ModernButton _again;
    readonly List<string> _hints = new();
    bool _running;

    public ConnectionTestDialog() : base("Testar conexão", "Confere cada etapa do caminho até o VYRON e mostra onde está o problema", 760)
    {
        ModernTheme.StyleList(_list);
        _list.Font = ModernTheme.F(10f);
        _list.HorizontalScrollbar = true;
        Body.Controls.Add(_list); Body.Controls.Add(_summary);
        AddFooterButton("Fechar", ButtonKind.Secondary, DialogResult.OK);
        var copy = AddFooterButton("Copiar resultado", ButtonKind.Secondary, DialogResult.None);
        copy.Click += (_, _) => { try { Clipboard.SetText(_report.ToString()); } catch { } };
        _again = AddFooterButton("Testar de novo", ButtonKind.Primary, DialogResult.None);
        _again.Click += async (_, _) => await Run();
        SetBodyHeight(440);
        Shown += async (_, _) => await Run();
    }

    void Add(string mark, string title, string detail, string? hint = null)
    {
        if (IsDisposed) return;
        var line = $"{mark}  {title}" + (detail.Length > 0 ? $"  —  {detail}" : "");
        _list.Items.Add(line); _list.TopIndex = Math.Max(0, _list.Items.Count - 1);
        _report.AppendLine(line);
        if (hint != null && !_hints.Contains(hint)) _hints.Add(hint);
    }
    void Ok(string t, string d = "") => Add("✔", t, d);
    void Warn(string t, string d, string? hint = null) => Add("⚠", t, d, hint);
    void Fail(string t, string d, string? hint = null) => Add("✖", t, d, hint);

    static string Ms(Stopwatch sw) => $"{sw.ElapsedMilliseconds} ms";
    static string Addrs(IEnumerable<IPAddress> a) => string.Join(", ", a.Take(3)) + (a.Count() > 3 ? "…" : "");

    async Task Run()
    {
        if (_running) return;
        _running = true; _again.Enabled = false;
        _list.Items.Clear(); _report.Clear(); _hints.Clear();
        _report.AppendLine($"VYRON {ApiClient.AppVersion} • {Environment.OSVersion} • {DateTime.Now:dd/MM/yyyy HH:mm}");
        _summary.Text = "Testando...";
        int fails = 0;
        void F(string t, string d, string? h = null) { Fail(t, d, h); fails++; }
        try
        {
            var server = new Uri(ServerConfig.Primary); var media = new Uri(ServerConfig.Media);

            // 1) internet
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
                var sw = Stopwatch.StartNew();
                using var r = await http.GetAsync("https://1.1.1.1/cdn-cgi/trace");
                Ok("Internet", $"respondendo ({Ms(sw)})");
            }
            catch (Exception ex) { F("Internet", Short(ex), "O PC parece sem internet (ou algo bloqueia o HTTPS). Confira o cabo/Wi-Fi e se há antivírus/firewall bloqueando o VYRON."); }

            // 2) proxy
            try
            {
                var p = HttpClient.DefaultProxy.GetProxy(server);
                if (p != null && p != server) Warn("Proxy do Windows", p.ToString(), "Há um proxy configurado no Windows (Configurações › Rede › Proxy). Se o VYRON não conecta, teste desligando.");
            }
            catch { }

            // 3) DNS do Windows e DNS seguro
            var sw2 = Stopwatch.StartNew();
            var sys = await NetFix.SystemDns(server.Host, TimeSpan.FromSeconds(5));
            if (sys.Length > 0) Ok($"DNS do Windows ({server.Host})", $"{Addrs(sys)} ({Ms(sw2)})");
            else F($"DNS do Windows ({server.Host})", "não achou o endereço",
                "O DNS da sua internet não acha o VYRON. O app já contorna sozinho com o DNS seguro, mas o ideal é trocar o DNS do Windows para 1.1.1.1 e 8.8.8.8 (Configurações › Rede › adaptador › IPv4) e rodar \"ipconfig /flushdns\".");
            sw2.Restart();
            var doh = await NetFix.SecureDns(server.Host);
            if (doh.Length > 0) Ok("DNS seguro (reserva do VYRON)", $"{Addrs(doh)} ({Ms(sw2)})");
            else Warn("DNS seguro (reserva do VYRON)", "não respondeu", "O DNS seguro (1.1.1.1 / 8.8.8.8) não respondeu — a rede pode estar bloqueando. Só é problema se o DNS do Windows também falhar.");
            var addrs = sys.Length > 0 ? sys : doh;
            if (sys.Length > 0 && doh.Length > 0 && !sys.Intersect(doh).Any() && !sys.Any(a => a.AddressFamily == AddressFamily.InterNetworkV6))
                Warn("DNS do Windows diferente do seguro", "os endereços não batem", "O DNS da sua internet devolve um endereço diferente do real (pode ser bloqueio ou DNS antigo em cache). Rode \"ipconfig /flushdns\" ou troque o DNS para 1.1.1.1.");

            // 3b) v6.19 — qual DNS responde mais rápido nesta internet
            await CompareDns(server.Host);

            // 4) IPv4 e IPv6
            bool v4ok = false, v6ok = false;
            var v4 = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            var v6 = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetworkV6);
            if (v4 != null) { var (ok, d) = await Tcp(v4, 443); v4ok = ok; if (ok) Ok("Conexão IPv4", d); else F("Conexão IPv4", d, "Não conecta no servidor pelo IPv4: firewall, antivírus ou a rede bloqueando a porta 443."); }
            if (v6 != null)
            {
                var (ok, d) = await Tcp(v6, 443); v6ok = ok;
                if (ok) Ok("Conexão IPv6", d);
                else if (v4ok) Warn("Conexão IPv6", d + " (o app usa o IPv4 sozinho)", "O IPv6 da sua rede está quebrado. O app agora usa o IPv4 automaticamente; se outros programas também travam, desative o IPv6 no adaptador de rede ou reinicie o roteador.");
                else F("Conexão IPv6", d);
            }
            if (addrs.Length == 0) F("Conexão com o servidor", "sem endereço para testar");

            // 5) HTTPS + quem abriu a conexão segura + relógio
            string? issuer = null; SslPolicyErrors errs = SslPolicyErrors.None;
            var h = NetFix.Handler();
            h.SslOptions.RemoteCertificateValidationCallback = (_, cert, _, e) => { issuer = cert?.Issuer; errs = e; return e == SslPolicyErrors.None; };
            try
            {
                using var http = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(12) };
                var sw = Stopwatch.StartNew();
                using var r = await http.GetAsync(ServerConfig.Primary + "/api/health");
                var body = await r.Content.ReadAsStringAsync();
                if (r.IsSuccessStatusCode) Ok("Servidor VYRON (HTTPS)", $"respondendo ({Ms(sw)})");
                else if ((int)r.StatusCode == 503) Warn("Servidor VYRON (HTTPS)", "em manutenção ou com o banco fora agora", "O servidor respondeu, mas está em manutenção ou com problema. Não é o seu PC — tente mais tarde.");
                else Warn("Servidor VYRON (HTTPS)", $"HTTP {(int)r.StatusCode}");
                if (r.Headers.Date is DateTimeOffset date)
                {
                    var diff = DateTimeOffset.UtcNow - date;
                    if (Math.Abs(diff.TotalMinutes) > 5) F("Relógio do PC", $"{Math.Abs(diff.TotalMinutes):0} min de diferença", "A data/hora do PC está errada — isso quebra a conexão segura e o login. Ative \"Definir horário automaticamente\" no Windows.");
                    else Ok("Relógio do PC", "certo");
                }
            }
            catch (Exception ex)
            {
                if (errs != SslPolicyErrors.None) F("Conexão segura (HTTPS)", $"certificado recusado ({errs})", "A conexão segura falhou: data/hora do PC errada ou antivírus abrindo o HTTPS. Confira o relógio e as exceções do antivírus.");
                else F("Servidor VYRON (HTTPS)", Short(ex), "O servidor não respondeu pelo HTTPS. Se o navegador abre o site e o app não, teste pausando o antivírus e coloque o VYRON nas exceções (inclusive na proteção da web).");
            }
            if (issuer != null)
            {
                var known = new[] { "Google Trust Services", "Let's Encrypt", "Cloudflare", "DigiCert", "Sectigo", "GlobalSign", "Baltimore", "ISRG", "ZeroSSL", "SSL.com" };
                if (known.Any(k => issuer.Contains(k, StringComparison.OrdinalIgnoreCase))) Ok("Quem assina a conexão segura", Issuer(issuer));
                else Warn("Quem assina a conexão segura", Issuer(issuer), "A conexão segura está sendo aberta por outro programa (normalmente o antivírus, \"proteção HTTPS/web\"). Se o app falhar, coloque o VYRON nas exceções dessa proteção.");
            }

            // 6) tempo real
            try
            {
                using var http = NetFix.Client(TimeSpan.FromSeconds(10));
                var sw = Stopwatch.StartNew();
                using var r = await http.PostAsync(ServerConfig.Primary + "/hubs/chat/negotiate?negotiateVersion=1", new StringContent(""));
                if ((int)r.StatusCode is 401 or 200) Ok("Tempo real (mensagens ao vivo)", $"respondendo ({Ms(sw)})");
                else Warn("Tempo real (mensagens ao vivo)", $"HTTP {(int)r.StatusCode}");
            }
            catch (Exception ex) { F("Tempo real (mensagens ao vivo)", Short(ex)); }

            // 7) servidor de voz
            var msys = await NetFix.SystemDns(media.Host, TimeSpan.FromSeconds(5));
            var maddr = msys.Length > 0 ? msys : await NetFix.SecureDns(media.Host);
            if (msys.Length > 0) Ok($"Voz: endereço ({media.Host})", Addrs(msys));
            else if (maddr.Length > 0) Warn($"Voz: endereço ({media.Host})", "só pelo DNS seguro: " + Addrs(maddr), "O DNS do Windows não acha o servidor de voz; o app contorna, mas troque o DNS para 1.1.1.1 para garantir.");
            else F($"Voz: endereço ({media.Host})", "não achou");
            var m4 = maddr.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? maddr.FirstOrDefault();
            if (m4 != null)
            {
                var (ok443, d443) = await Tcp(m4, 443);
                if (ok443) Ok("Voz: sinalização (TCP 443)", d443); else F("Voz: sinalização (TCP 443)", d443, "Não conecta no servidor de voz: firewall/antivírus bloqueando ou a rede da empresa/escola fechando.");
                var (ok7881, d7881) = await Tcp(m4, 7881);
                if (ok7881) Ok("Voz: áudio por TCP (7881)", d7881); else Warn("Voz: áudio por TCP (7881)", d7881);
                var (udp, dudp) = await Stun(m4, 3478);
                if (udp) Ok("Voz: áudio por UDP (3478)", dudp);
                else Warn("Voz: áudio por UDP (3478)", dudp, ok7881 ? "O UDP está bloqueado na sua rede: a voz funciona pelo TCP, mas pode ter mais atraso. Libere o VYRON no firewall/antivírus ou teste outra rede."
                                                                     : "UDP e TCP de áudio bloqueados: a voz depende do servidor de retransmissão. Libere o VYRON no firewall/antivírus ou teste outra rede (4G).");
                // 7b) v6.19 — qualidade da rota: é isso que decide a tela e o áudio (não o DNS)
                if (udp) await RouteQuality(m4, 3478);
            }

            // 8) navegador embutido (chat e salas de voz)
            try
            {
                var v = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
                if (string.IsNullOrEmpty(v)) F("Navegador embutido (WebView2)", "não instalado", "Instale o \"Microsoft Edge WebView2 Runtime\" (site da Microsoft) e abra o VYRON de novo.");
                else Ok("Navegador embutido (WebView2)", "versão " + v);
            }
            catch (Exception ex) { F("Navegador embutido (WebView2)", Short(ex), "O WebView2 está faltando ou com defeito: reinstale o \"Microsoft Edge WebView2 Runtime\" (site da Microsoft)."); }
        }
        catch (Exception ex) { F("Teste", Short(ex)); }
        finally
        {
            _running = false;
            if (!IsDisposed)
            {
                _again.Enabled = true;
                _summary.Text = fails == 0 && _hints.Count == 0 ? "✔ Tudo certo com a conexão deste PC."
                    : (fails > 0 ? $"✖ {fails} etapa(s) com problema. " : "⚠ Funciona, com avisos. ") + (_hints.Count > 0 ? "O que fazer: " + _hints[0] : "");
                _report.AppendLine().AppendLine(_summary.Text);
                foreach (var hint in _hints.Skip(1)) _report.AppendLine("• " + hint);
            }
        }
    }

    static async Task<(bool, string)> Tcp(IPAddress ip, int port)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var s = await NetFix.Connect(new[] { ip }, port, cts.Token);
            return (true, $"{ip}:{port} ({Ms(sw)})");
        }
        catch (OperationCanceledException) { return (false, $"{ip}:{port} sem resposta (5 s)"); }
        catch (Exception ex) { return (false, $"{ip}:{port} {Short(ex)}"); }
    }

    /// <summary>Pergunta STUN (a mesma que a voz usa) por UDP: respondeu = UDP liberado até o servidor.</summary>
    static async Task<(bool, string)> Stun(IPAddress ip, int port)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var udp = new UdpClient(ip.AddressFamily);
            var req = new byte[20];
            req[1] = 0x01;                                                        // Binding Request
            req[4] = 0x21; req[5] = 0x12; req[6] = 0xA4; req[7] = 0x42;           // magic cookie
            Random.Shared.NextBytes(req.AsSpan(8, 12));                           // id da transação
            for (int i = 0; i < 3; i++)
            {
                await udp.SendAsync(req, req.Length, new IPEndPoint(ip, port));
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(900));
                try
                {
                    var r = await udp.ReceiveAsync(cts.Token);
                    if (r.Buffer.Length >= 20 && r.Buffer[0] == 0x01 && r.Buffer[1] == 0x01) return (true, $"{ip}:{port} ({Ms(sw)})");
                }
                catch (OperationCanceledException) { }
            }
            return (false, $"{ip}:{port} sem resposta");
        }
        catch (Exception ex) { return (false, Short(ex)); }
    }

    // ── v6.19: comparação de DNS ───────────────────────────────
    /// <summary>
    /// Mede o DNS do Windows (o da operadora, normalmente) contra os DNS seguros, com nomes novos a cada vez (sem cache).
    /// Mostra o mais rápido e, se o do Windows for bem mais lento, ensina a trocar.
    /// </summary>
    async Task CompareDns(string host)
    {
        const int rounds = 5;
        string Fresh() => "t" + Convert.ToHexString(Guid.NewGuid().ToByteArray())[..12].ToLowerInvariant() + "." + host;
        var results = new List<(string Name, long Median, int Fails)>();
        async Task<(long, int)> Measure(Func<string, Task<long>> one)
        {
            var times = new List<long>(); int fails = 0;
            for (int i = 0; i < rounds; i++) { var ms = await one(Fresh()); if (ms < 0) fails++; else times.Add(ms); }
            return (times.Count == 0 ? -1 : Median(times), fails);
        }
        var (wm, wf) = await Measure(h => NetFix.TimeSystemDns(h, TimeSpan.FromSeconds(3)));
        results.Add(("DNS do Windows (o da sua internet)", wm, wf));
        foreach (var (name, tpl) in NetFix.DohServers)
        {
            var (m, f) = await Measure(h => NetFix.TimeSecureDns(tpl, h, TimeSpan.FromSeconds(3)));
            results.Add((name, m, f));
        }
        var line = string.Join("  •  ", results.Select(r => $"{r.Name.Replace(" (o da sua internet)", "")}: " + (r.Median < 0 ? "sem resposta" : r.Median + " ms") + (r.Fails > 0 && r.Median >= 0 ? $" ({r.Fails}/{rounds} falharam)" : "")));
        var answered = results.Where(r => r.Median >= 0).OrderBy(r => r.Median).ToList();
        if (answered.Count == 0) { Warn("DNS: qual é o mais rápido", line, "Nenhum DNS respondeu ao teste. Confira a internet."); return; }
        var best = answered[0];
        var win = results[0];
        if (win.Median < 0 || win.Fails >= 2)
            Warn("DNS: qual é o mais rápido", line, $"O DNS da sua internet está falhando. O VYRON já contorna sozinho, mas trocar o DNS do Windows para {best.Name} deixa tudo (não só o VYRON) mais estável: Configurações › Rede e Internet › seu adaptador › Editar DNS › Manual › IPv4.");
        else if (best.Name != win.Name && win.Median - best.Median >= 60 && win.Median >= best.Median * 2)
            Warn("DNS: qual é o mais rápido", line + $"  →  mais rápido: {best.Name}", $"O DNS da sua internet está lento ({win.Median} ms contra {best.Median} ms do {best.Name}). O VYRON já usa o mais rápido sozinho; trocar no Windows acelera também os outros programas: Configurações › Rede e Internet › seu adaptador › Editar DNS › Manual › IPv4 ({DnsPair(best.Name)}).");
        else
            Ok("DNS: qual é o mais rápido", line + (best.Name == win.Name ? "  →  o seu já é o mais rápido" : $"  →  diferença pequena, pode manter o seu"));
    }

    static string DnsPair(string name) => name.StartsWith("Cloudflare") ? "1.1.1.1 e 1.0.0.1" : "8.8.8.8 e 8.8.4.4";

    // ── v6.19: qualidade da rota até o servidor de voz ─────────
    /// <summary>
    /// 40 perguntas STUN por UDP (o mesmo caminho do áudio e da tela), uma a cada 50 ms: tempo de ida e volta, variação
    /// (jitter) e perda. É isso que decide se a tela trava e o áudio picota — o DNS só é usado uma vez, ao entrar.
    /// </summary>
    async Task RouteQuality(IPAddress ip, int port)
    {
        const int n = 40;
        var rtts = new List<double>();
        try
        {
            using var udp = new UdpClient(ip.AddressFamily);
            udp.Connect(new IPEndPoint(ip, port));
            for (int i = 0; i < n; i++)
            {
                var req = new byte[20];
                req[1] = 0x01; req[4] = 0x21; req[5] = 0x12; req[6] = 0xA4; req[7] = 0x42;
                Random.Shared.NextBytes(req.AsSpan(8, 12));
                var sw = Stopwatch.StartNew();
                await udp.SendAsync(req, req.Length);
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
                try
                {
                    while (true)
                    {
                        var r = await udp.ReceiveAsync(cts.Token);
                        // só vale a resposta desta pergunta (mesmo id) — resposta atrasada da anterior conta como perdida
                        if (r.Buffer.Length >= 20 && r.Buffer.AsSpan(8, 12).SequenceEqual(req.AsSpan(8, 12))) { rtts.Add(sw.Elapsed.TotalMilliseconds); break; }
                    }
                }
                catch (OperationCanceledException) { }
                var wait = 50 - (int)sw.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay(wait);
            }
        }
        catch (Exception ex) { Warn("Voz: qualidade da rota", Short(ex)); return; }
        if (rtts.Count == 0) { Warn("Voz: qualidade da rota", "sem respostas"); return; }
        double loss = 100.0 * (n - rtts.Count) / n;
        var sorted = rtts.OrderBy(x => x).ToList();
        double med = sorted[sorted.Count / 2];
        double jitter = rtts.Count > 1 ? rtts.Zip(rtts.Skip(1), (a, b) => Math.Abs(b - a)).Average() : 0;
        var d = $"ida e volta {med:0} ms • variação {jitter:0} ms • perda {loss:0.#}% ({rtts.Count}/{n})";
        string grade = med <= 60 && jitter <= 15 && loss < 1 ? "ótima" : med <= 120 && jitter <= 30 && loss <= 3 ? "boa" : med <= 200 && jitter <= 50 && loss <= 8 ? "regular" : "ruim";
        if (grade is "ótima" or "boa") { Ok("Voz: qualidade da rota (tela e áudio)", $"{grade} — {d}"); return; }
        string hint;
        if (loss > 3 || jitter > 30)
            hint = "A sua conexão está perdendo pacotes ou oscilando — é isso que trava a tela e picota o áudio (trocar o DNS não resolve). " +
                   "Use cabo no lugar do Wi-Fi (ou fique perto do roteador, na rede 5 GHz), pause downloads/atualizações e streaming em outros aparelhos e reinicie o roteador. Se continuar, teste no 4G para ver se é a operadora.";
        else
            hint = "A distância até o servidor de voz está alta. Pause downloads e outros aparelhos usando a internet; se continuar alto, teste no 4G ou fale com a operadora.";
        Warn("Voz: qualidade da rota (tela e áudio)", $"{grade} — {d}", hint);
    }

    static long Median(List<long> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }

    static string Issuer(string dn)
    {
        foreach (var part in dn.Split(','))
        {
            var p = part.Trim();
            if (p.StartsWith("O=", StringComparison.OrdinalIgnoreCase)) return p[2..].Trim('"');
        }
        return dn;
    }

    static string Short(Exception ex)
    {
        var e = ex is AggregateException a && a.InnerException != null ? a.InnerException : ex;
        if (e is TaskCanceledException) return "sem resposta (tempo esgotado)";
        if (e is HttpRequestException { InnerException: SocketException se }) return se.Message;
        var m = e.Message; return m.Length > 140 ? m[..140] + "…" : m;
    }
}
