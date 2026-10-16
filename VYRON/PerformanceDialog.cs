using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace Vyron;

/// <summary>
/// v6.12 — "O que está pesando": processador e memória de cada parte do VYRON agora (o app e cada processo do navegador
/// embutido — sala de voz, chat, chamada, placa de vídeo, som...). Atualiza a cada 2 s. Ajuda a saber o que otimizar.
/// </summary>
internal sealed class PerformanceDialog : ModernModal
{
    readonly ListBox _list = new() { Dock = DockStyle.Fill };
    readonly Label _tip = new() { Dock = DockStyle.Bottom, Height = 64, ForeColor = ModernTheme.Muted, Font = ModernTheme.F(9.5f), BackColor = Color.Transparent };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _last = new();
    bool _busy;

    public PerformanceDialog() : base("Desempenho do VYRON", "Processador e memória de cada parte do app agora (atualiza a cada 2 s)", 720)
    {
        ModernTheme.StyleList(_list);
        _list.Font = new Font("Consolas", 10f);
        _tip.Text = "Dicas: a sala de voz gasta mais com a redução de ruído por IA ligada (Configurações › Voz e vídeo) e ao transmitir a tela. " +
                    "Com o microfone no mudo, o processamento do microfone dorme. Câmeras que você não está vendo não são recebidas.";
        Body.Controls.Add(_list); Body.Controls.Add(_tip);
        AddFooterButton("Fechar", ButtonKind.Primary, DialogResult.OK);
        SetBodyHeight(380);
        _timer.Tick += async (_, _) => await RefreshStats();
        Shown += async (_, _) => { await RefreshStats(); _timer.Start(); };
        FormClosed += (_, _) => { _timer.Stop(); _timer.Dispose(); };
    }

    sealed record Row(string Name, int Pid);

    async Task RefreshStats()
    {
        if (_busy || IsDisposed) return;
        _busy = true;
        try
        {
            var rows = new List<Row> { new("VYRON (app, voz do Tencent, telas)", Environment.ProcessId) };
            try
            {
                var env = await MessageView.SharedEnvironment();
                try
                {
                    var infos = await env.GetProcessExtendedInfosAsync();
                    foreach (var x in infos) rows.Add(new(KindName(x.ProcessInfo.Kind, x.AssociatedFrameInfos.Select(f => f.Source ?? "").ToList()), x.ProcessInfo.ProcessId));
                }
                catch
                {
                    foreach (var p in env.GetProcessInfos()) rows.Add(new(KindName(p.Kind, new List<string>()), p.ProcessId));
                }
            }
            catch { }
            var now = DateTime.UtcNow;
            int cores = Math.Max(1, Environment.ProcessorCount);
            var lines = new List<(string Text, double Cpu)>();
            double total = 0; long totalMem = 0;
            foreach (var r in rows)
            {
                try
                {
                    using var p = Process.GetProcessById(r.Pid);
                    var cpu = p.TotalProcessorTime; double pct = 0;
                    if (_last.TryGetValue(r.Pid, out var prev))
                    {
                        var wall = (now - prev.At).TotalMilliseconds;
                        if (wall > 0) pct = (cpu - prev.Cpu).TotalMilliseconds / (wall * cores) * 100;
                    }
                    _last[r.Pid] = (cpu, now);
                    long mem = p.WorkingSet64;
                    total += pct; totalMem += mem;
                    lines.Add(($"{Trim(r.Name, 44),-44} {pct,6:0.0} %   {mem / 1048576,6} MB", pct));
                }
                catch { }
            }
            if (IsDisposed) return;
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.Add($"{"Parte",-44} {"CPU",8}   {"Memória",9}");
            foreach (var l in lines.OrderByDescending(x => x.Cpu)) _list.Items.Add(l.Text);
            _list.Items.Add(new string('─', 68));
            _list.Items.Add($"{"Total",-44} {total,6:0.0} %   {totalMem / 1048576,6} MB");
            _list.EndUpdate();
        }
        finally { _busy = false; }
    }

    static string KindName(CoreWebView2ProcessKind kind, List<string> sources) => kind switch
    {
        CoreWebView2ProcessKind.Browser => "Gerenciador do navegador embutido",
        CoreWebView2ProcessKind.Utility => "Utilitário (som, rede ou arquivos)",
        CoreWebView2ProcessKind.Renderer => sources.Any(s => s.Contains("room.html")) ? "Sala de voz (servidor VYRON)"
            : sources.Any(s => s.Contains("call.html")) ? "Chamada de DM"
            : sources.Any(s => s.Contains("screenaudio.html")) ? "Som das telas (salas do Tencent)"
            : sources.Any(s => s.Contains("chat.html")) ? "Chat (mensagens)"
            : "Página do VYRON",
        // v6.12.1: o nome do valor da GPU muda entre versões do WebView2 (Gpu / GpuProcess) — compara pelo texto
        _ when kind.ToString().Contains("Gpu", StringComparison.OrdinalIgnoreCase) => "Placa de vídeo (desenho e vídeo)",
        _ => "Outro processo do navegador"
    };

    static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}
