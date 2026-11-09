using System.IO;
namespace Vyron;

/// <summary>
/// v5.10 — Som de uma transmissão de tela, pronto para mandar (PCM 16 bits estéreo, a cada ~40 ms).
/// Usado pela sala de voz (ScreenAudioLink, sala de vídeo do servidor próprio) e pela chamada de DM (P2PCallForm).
///  • Janela: só o programa dela (e os filhos).
///  • Tela inteira: só os programas com janela aberta naquele monitor — conferido a cada 2 s e misturado aqui.
///  • Sem saber a fonte: tudo menos o VYRON (jeito antigo).
/// Criar e usar na thread da interface (os eventos chegam nela).
/// </summary>
internal sealed class ScreenAudioCapture : IDisposable
{
    public static bool IsSupported => ProcessLoopbackCapture.IsSupported;

    /// <summary>(PCM 16 bits estéreo, quantos bytes valem, taxa de amostragem) — na thread da interface.
    /// v6.12: bytes crus (antes base64) — vão para a página por memória compartilhada (WebPcm).</summary>
    public event Action<byte[], int, int>? PcmReady;
    /// <summary>A captura parou com erro (só no modo de um programa; na mistura, quem falha só fica de fora).</summary>
    public event Action<string>? Failed;
    /// <summary>Descrição para o log ("programa 1234", "3 programa(s) no monitor"...).</summary>
    public string Description { get; private set; } = "";

    readonly System.Windows.Forms.Timer _timer = new() { Interval = 40 };
    readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _single = new();
    ProcessLoopbackCapture? _loopback;
    int _singleRate = 48000;
    Func<HashSet<int>?>? _monitorPrograms;
    int _ticks;
    bool _multi, _disposed;

    public ScreenAudioCapture() { _timer.Tick += (_, _) => Tick(); }

    // ── começar ────────────────────────────────────────────────
    /// <summary>Só o programa dono da janela (janela do próprio VYRON ou desconhecida = tudo menos o VYRON).</summary>
    public void StartWindow(IntPtr hwnd)
    {
        if (ScreenAudioSources.ProcessOfWindow(hwnd) is int pid) StartSingle(pid); else StartEverythingButSelf();
    }

    /// <summary>Só os programas com janela no monitor (a função devolve a lista atual; null = não sabe → tudo menos o VYRON).</summary>
    public void StartMonitor(Func<HashSet<int>?> programsOnMonitor)
    {
        Stop();
        var now = programsOnMonitor();
        if (now == null) { StartEverythingButSelf(); return; }
        _monitorPrograms = programsOnMonitor;
        _multi = true;
        Update(now);
        _timer.Start();
    }

    public void StartEverythingButSelf() => StartSingle(null);

    void StartSingle(int? pid)
    {
        Stop();
        var cap = new ProcessLoopbackCapture();
        cap.DataAvailable += (bytes, rate) => { _singleRate = rate; _single.Enqueue(bytes); };
        cap.Failed += msg =>
        {
            void report() { if (_disposed || !ReferenceEquals(_loopback, cap)) return; Stop(); Failed?.Invoke(msg); }
            try { if (_ui != null) _ui.Post(_ => report(), null); } catch { }
        };
        _loopback = cap;
        if (pid is int p) { cap.Start(p, exclude: false); Description = $"só o programa {p}"; }
        else { cap.StartExcludingSelf(); Description = "todo o som do PC menos o VYRON"; }
        _timer.Start();
    }

    // ── parar ──────────────────────────────────────────────────
    public void Stop()
    {
        _timer.Stop();
        var cap = _loopback; _loopback = null;
        if (cap != null) Task.Run(() => cap.Dispose());
        while (_single.TryDequeue(out _)) { }
        _multi = false; _monitorPrograms = null;
        foreach (var s in _mix.Values.ToList()) Task.Run(() => s.Cap.Dispose());
        _mix.Clear(); _clock.Reset();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _timer.Dispose();
    }

    // ── a cada 40 ms ───────────────────────────────────────────
    void Tick()
    {
        if (_multi)
        {
            if (++_ticks % 50 == 0 && _monitorPrograms?.Invoke() is HashSet<int> now) Update(now);   // a cada 2 s
            Mix();
            return;
        }
        if (_single.IsEmpty) return;
        using var ms = new MemoryStream();
        while (_single.TryDequeue(out var b)) ms.Write(b, 0, b.Length);
        if (ms.Length > 0) PcmReady?.Invoke(ms.GetBuffer(), (int)ms.Length, _singleRate);
    }

    // ── mistura de vários programas ────────────────────────────
    sealed class MixSource
    {
        public ProcessLoopbackCapture Cap = null!;
        readonly object _gate = new();
        byte[] _buf = new byte[48000 * 4];
        int _len;
        public int Rate;
        public bool Primed;
        public void Append(byte[] data, int rate)
        {
            lock (_gate)
            {
                Rate = rate;
                int max = rate * 4;   // no máximo 1 s guardado (o mais velho sai)
                if (_len + data.Length > _buf.Length) Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _len + data.Length));
                Buffer.BlockCopy(data, 0, _buf, _len, data.Length); _len += data.Length;
                if (_len > max) Drop(_len - max);
            }
        }
        public int Take(byte[] dest, int bytes)
        {
            lock (_gate)
            {
                int n = Math.Min(bytes, _len) & ~3;
                if (n > 0) { Buffer.BlockCopy(_buf, 0, dest, 0, n); Drop(n); }
                return n;
            }
        }
        public int Available { get { lock (_gate) return _len; } }
        public void Trim(int keepBytes) { lock (_gate) { if (_len > keepBytes) Drop(_len - keepBytes); } }
        void Drop(int bytes) { bytes &= ~3; Buffer.BlockCopy(_buf, bytes, _buf, 0, _len - bytes); _len -= bytes; }
    }

    readonly Dictionary<int, MixSource> _mix = new();
    readonly System.Diagnostics.Stopwatch _clock = new();
    long _framesOut;

    void Update(HashSet<int> programs)
    {
        bool changed = false;
        foreach (var pid in _mix.Keys.Where(p => !programs.Contains(p)).ToList())
        {
            changed = true;
            var gone = _mix[pid]; _mix.Remove(pid);
            Task.Run(() => gone.Cap.Dispose());
        }
        foreach (var pid in programs)
        {
            if (_mix.ContainsKey(pid)) continue;
            changed = true;
            var src = new MixSource { Cap = new ProcessLoopbackCapture() };
            src.Cap.DataAvailable += (bytes, rate) => src.Append(bytes, rate);
            src.Cap.Failed += _ => { };   // programa fechou ou não toca som: só fica de fora
            _mix[pid] = src;
            src.Cap.Start(pid, exclude: false);
        }
        if (changed) { _clock.Reset(); _framesOut = 0; }
        Description = $"{programs.Count} programa(s) com janela no monitor";
    }

    /// <summary>Mistura no ritmo do relógio; quem atrasou um pouco espera num colchão de 80 ms.</summary>
    void Mix()
    {
        var sources = _mix.Values.ToList();
        if (sources.Count == 0) { _clock.Reset(); return; }
        if (sources.Count == 1)
        {
            // um programa só: passa direto, sem relógio (igual à transmissão de uma janela)
            var s = sources[0];
            int avail = s.Available;
            if (avail <= 0) return;
            var one = new byte[avail];
            int got = s.Take(one, avail);
            if (got > 0) PcmReady?.Invoke(one, got, s.Rate > 0 ? s.Rate : 48000);
            return;
        }
        int rate = sources.Select(x => x.Rate).FirstOrDefault(r => r > 0);
        if (rate == 0) return;   // ninguém mandou nada ainda
        if (!_clock.IsRunning) { _clock.Restart(); _framesOut = 0; return; }
        long target = (long)(_clock.Elapsed.TotalSeconds * rate);
        int frames = (int)Math.Min(target - _framesOut, rate / 2);
        if (frames <= 0) return;
        _framesOut = target;
        int bytes = frames * 4, cushion = rate * 4 * 80 / 1000;
        var sum = new int[frames * 2];
        var tmp = new byte[bytes];
        foreach (var s in sources)
        {
            if (s.Rate != rate) continue;
            int avail = s.Available;
            if (!s.Primed) { if (avail < cushion) continue; s.Primed = true; }
            if (avail > cushion * 4) s.Trim(cushion * 2);   // atrasou demais (relógios diferentes): descarta o excesso
            int got = s.Take(tmp, bytes);
            if (got < bytes) s.Primed = false;              // acabou o som: espera encher de novo
            for (int i = 0, j = 0; i + 1 < got; i += 2, j++) sum[j] += (short)(tmp[i] | (tmp[i + 1] << 8));
        }
        var outBytes = new byte[bytes];
        for (int j = 0; j < sum.Length; j++)
        {
            int v = Math.Clamp(sum[j], short.MinValue, short.MaxValue);
            outBytes[j * 2] = (byte)v; outBytes[j * 2 + 1] = (byte)(v >> 8);
        }
        PcmReady?.Invoke(outBytes, outBytes.Length, rate);
    }
}

/// <summary>
/// v6.12 — Entrega o som da tela à página do WebView2 por memória compartilhada (PostSharedBufferToScript): sem converter
/// para base64/JSON no app nem decodificar na página. Se o WebView2 não tiver isso, volta para o jeito antigo (base64).
/// </summary>
internal static class WebPcm
{
    static bool _noShared;

    /// <param name="kind">v7.37: "pcm" (som da tela) ou "aecref" (referência do anti-vazamento).</param>
    public static void Send(Microsoft.Web.WebView2.Core.CoreWebView2? core, byte[] data, int len, int rate, Action<object> fallback, string kind = "pcm")
    {
        if (len <= 0) return;
        if (core != null && !_noShared)
        {
            Microsoft.Web.WebView2.Core.CoreWebView2SharedBuffer? buf = null;
            try
            {
                buf = core.Environment.CreateSharedBuffer((ulong)len);
                using (var st = buf.OpenStream()) st.Write(data, 0, len);
                core.PostSharedBufferToScript(buf, Microsoft.Web.WebView2.Core.CoreWebView2SharedBufferAccess.ReadOnly, "{\"type\":\"" + kind + "\",\"rate\":" + rate + "}");
                return;
            }
            catch { _noShared = true; }
            finally { try { buf?.Close(); } catch { } }
        }
        fallback(new { type = kind, rate, d = Convert.ToBase64String(data, 0, len) });
    }
}
