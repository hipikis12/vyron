using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — Processo separado da tela nativa ("VYRON.exe --native-share"). Fica fora do VYRON principal de propósito:
/// se o código nativo (LiveKit, codificador da placa) travar ou fechar, o VYRON e a voz continuam.
///
/// Etapa 1 (v6.44–v6.46): o FFmpeg captura o monitor pela placa (ddagrab/Desktop Duplication) e codifica em H.264 pela
/// placa (NVENC/AMF). Não troca a taxa nem manda imagem completa na hora — por isso 1 imagem completa por segundo.
/// Etapa 2 (v6.47, opção "Codificador do Windows"): o FFmpeg só captura (imagem NV12) e o H.264 é feito aqui dentro pelo
/// Media Foundation do Windows (MfH264Encoder, que usa o codificador da placa), SEGUINDO a taxa que o LiveKit pede e
/// mandando imagem completa só quando alguém precisa.
/// Etapa 2b (v6.48, opção "direto na placa"): sem FFmpeg — captura (Desktop Duplication), conversão para NV12 e codificação
/// acontecem todas na placa de vídeo (GpuCapture + MfH264Encoder com a mesma placa); a imagem não passa pela memória do PC.
///
/// Conversa com o VYRON pela entrada/saída padrão, uma linha JSON por mensagem:
///   entrada: {"url","token","ffi","ffmpeg","encoder","monitor","fps","kbps"} e depois "stop"
///   saída:   {"t":"state"|"stats"|"log"|"warn"|"error"|"done", ...}
/// Nenhuma chave/segredo vai para o registro.
/// </summary>
internal static class NativeShareProcess
{
    static readonly object OutGate = new();
    /// <summary>v7.17.1: pedidos do VYRON durante a transmissão (a escada do processador no limite).</summary>
    static readonly System.Collections.Concurrent.ConcurrentQueue<string> Commands = new();

    static void Send(object o)
    {
        var line = JsonSerializer.Serialize(o);
        lock (OutGate) { try { Console.Out.WriteLine(line); Console.Out.Flush(); } catch { } }
    }
    static void State(string text) => Send(new { t = "state", text });
    static void LogLine(string text) => Send(new { t = "log", text });
    static void Warn(string text) => Send(new { t = "warn", text });

    public sealed record Encoder(string Id, string Label, string[] Args);

    /// <summary>Codificadores do laboratório. "direto" = a imagem não sai da placa de vídeo.</summary>
    public static IReadOnlyList<Encoder> Encoders(int kbps, int gop) => new[]
    {
        new Encoder("mf-gpu", "Windows direto na placa — segue a rede (etapa 2b)", Array.Empty<string>()),
        new Encoder("mf", "Codificador do Windows com cópia — segue a rede (etapa 2)", Array.Empty<string>()),
        new Encoder("gpu-sw", "Sem codificador na placa — captura pela placa, H.264 pelo processador (até 720p)", Array.Empty<string>()),
        new Encoder("mf-sw", "Sem placa de vídeo — FFmpeg + Windows pelo processador (30 fps, até 720p)", Array.Empty<string>()),
        new Encoder("nvenc", "NVIDIA (NVENC) — direto na placa", new[]
        {
            "-c:v", "h264_nvenc", "-preset", "p4", "-tune", "ll", "-rc", "cbr", "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps / 2) + "k",
            "-bf", "0", "-g", gop.ToString(), "-forced-idr", "1", "-zerolatency", "1", "-profile:v", "high",
        }),
        new Encoder("amf", "AMD (AMF) — direto na placa (troca sozinho para cópia se falhar)", new[]
        {
            "-c:v", "h264_amf", "-usage", "lowlatency", "-quality", "speed", "-rc", "cbr", "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps / 2) + "k",
            "-bf", "0", "-g", gop.ToString(), "-force_key_frames", "expr:gte(t,n_forced*1)", "-forced_idr", "1", "-profile:v", "high",
        }),
        new Encoder("amf-copy", "AMD (AMF) — com cópia (se o direto falhar)", new[]
        {
            "-vf", "hwdownload,format=bgra,format=nv12",
            "-c:v", "h264_amf", "-usage", "lowlatency", "-quality", "speed", "-rc", "cbr", "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps / 2) + "k",
            "-bf", "0", "-g", gop.ToString(), "-force_key_frames", "expr:gte(t,n_forced*1)", "-forced_idr", "1", "-profile:v", "high",
        }),
        new Encoder("x264", "Processador (x264) — só para comparar", new[]
        {
            "-vf", "hwdownload,format=bgra,scale=w='min(1280,iw)':h=-2:flags=bilinear,format=yuv420p",
            "-c:v", "libx264", "-preset", "veryfast", "-tune", "zerolatency", "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps / 2) + "k",
            "-bf", "0", "-g", gop.ToString(), "-profile:v", "high",
        }),
    };

    public static List<string> FfmpegArgs(string encoderId, int monitor, int fps, int kbps, int maxHeight = 0, bool cursor = true)
    {
        var input = new List<string> { "-hide_banner", "-nostdin", "-f", "lavfi", "-i", $"ddagrab=output_idx={Math.Max(0, monitor)}:framerate={fps}:draw_mouse={(cursor ? 1 : 0)}" };
        if (encoderId is "mf" or "mf-sw")
        {
            // etapa 2: o FFmpeg só captura; sai a imagem crua NV12 (largura/altura pares) e o tamanho aparece no registro dele.
            // v6.52 "mf-sw" (PC sem codificador na placa): reduz para no máximo 1280 de largura — o processador codifica menos
            var a = new List<string> { "-loglevel", "info", "-nostats" };
            a.AddRange(input);
            string scale = encoderId == "mf-sw" ? "scale=w='min(1280,iw)':h=-2:flags=bilinear," : "";
            if (maxHeight > 0) scale += $"scale=w=-2:h='min({maxHeight},ih)':flags=bilinear,";   // v6.55: limite do plano
            a.AddRange(new[] { "-vf", "hwdownload,format=bgra," + scale + "crop=trunc(iw/2)*2:trunc(ih/2)*2,format=nv12", "-f", "rawvideo", "-pix_fmt", "nv12", "pipe:1" });
            return a;
        }
        int gop = Math.Max(10, fps);   // 1 s entre quadros-chave (quem entra vê a tela em até ~1 s)
        var enc = Encoders(kbps, gop).FirstOrDefault(e => e.Id == encoderId && e.Args.Length > 0) ?? Encoders(kbps, gop).First(e => e.Id == "nvenc");
        var b = new List<string> { "-loglevel", "warning" };
        b.AddRange(input);
        b.AddRange(enc.Args);
        b.AddRange(new[] { "-bsf:v", "dump_extra=freq=keyframe", "-flush_packets", "1", "-f", "h264", "pipe:1" });
        return b;
    }

    public static int Run()
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        try { return RunAsync().GetAwaiter().GetResult(); }
        catch (Exception ex) { Send(new { t = "error", text = ex.Message }); return 1; }
        finally { Send(new { t = "done" }); }
    }

    static string Label(string enc) => enc switch
    {
        "mf-gpu" => "Windows direto na placa", "gpu-sw" => "Windows pelo processador (captura pela placa)", "mf" => "codificador do Windows", "mf-sw" => "Windows pelo processador", "nvenc" => "NVIDIA", "amf" => "AMD direto", "amf-copy" => "AMD com cópia", "x264" => "processador", _ => enc
    };

    /// <summary>Estado de uma transmissão (dividido entre a leitura do FFmpeg e a thread do codificador do Windows).</summary>
    sealed class Session
    {
        public required NativeScreenPublisher Pub;
        public required int Fps, Kbps;
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly H264Stream.ParameterSets ParamSets = new();
        public readonly object Gate = new();
        public bool Published;
        public int Width, Height;
        public long Frames, Rejected, Keys, KeyReq, FramesWin, BytesWin, KeyReqAtLastStats, Dropped;
        public ulong? TargetBps; public double? TargetFps;
        public TimeSpan LastStats, LastKeyAt, LastKeyWarn, LastSafetyKey;
        public TimeSpan? KeyPendingSince;   // v6.48: há um pedido de imagem completa ainda sem resposta desde...
        public long SafetyKeys;
        public long Submitted, SubmittedWin, ConvertTicksWin;   // v6.49: quadros entregues ao codificador (direto na placa) e tempo da conversão
        /// <summary>v7.92: quadros não refeitos com a tela parada (contam como entregues no prazo para a qualidade automática).</summary>
        public long Skipped, SkippedWin;
        public int EncoderBitrate;     // o que o codificador do Windows está usando agora (bits/s)
        public string Enc = "";
        // v6.54: qualidade automática (baixa os quadros/s se o PC não aguenta)
        public bool AutoQuality = true;
        public bool AutoKbps;            // v6.55: taxa escolhida pelo tamanho que sai
        public int MaxW, MaxH;           // v6.55: limite do plano (0 = sem limite)
        public bool Rescale;             // v7.17: a captura foi refeita menor de propósito
        public bool Cursor = true;       // v6.57: desenhar o cursor do mouse
        public IntPtr Window;            // v6.57: transmitir só esta janela
        public string? EndAll;           // v6.57: acabou de vez (ex.: a janela foi fechada) — não tenta de novo
        // v6.58: camada leve (faixa "tela-leve") para quem assiste com PC ou internet fraca
        public bool LowLayer = true;
        public bool CropWindow;          // v6.60
        public MfH264Encoder? MfLow;
        public EncoderFollower? FollowerLow;
        public readonly H264Stream.ParameterSets ParamSetsLow = new();
        public long LowLastTs = -1, LowFramesWin;
        public ulong? LowTargetBps;
        public int LowKbps;
        public QualityGovernor? Gov;
        // v7.17.1: escada do "processador no limite" (o VYRON mede o PC inteiro — o jogo pesado no processador não aparece
        // nos números do codificador da placa). Cada degrau guarda o que tinha antes, para voltar um por vez.
        public readonly Stack<(int CapFps, int MaxH, bool Paused)> Relief = new();
        public volatile bool Paused;     // v7.21: último degrau — imagem pausada (o som da tela continua)
        public int CapFps;               // 0 = sem limite da escada
        public int Fps0;                 // o ritmo do começo (plano/PC)
        public int Speed0 = -2;          // "velocidade × qualidade" do começo (-2 = ainda não guardado)
        public int PlanMaxH = -1;        // o limite do começo (plano/PC), para voltar
        public int PendingFps;          // placa: o ritmo novo que a thread de captura deve aplicar
        public bool LevelChange;        // processador: o FFmpeg foi reaberto só para trocar o ritmo (não é queda)
        public MfH264Encoder? Mf;
        public EncoderFollower? Follower;

        /// <summary>Um quadro inteiro pronto para a sala. Devolve o que o LiveKit pediu.</summary>
        long _lastTsUs = -1;
        /// <param name="captureTsUs">v6.53: hora da captura (µs no mesmo relógio). Antes era a hora em que o quadro saía do
        /// codificador — com a placa disputada pelo jogo os quadros saem em rajadas, e para o LiveKit a rajada parecia um pico.</param>
        public NativeScreenPublisher.Feedback Push(H264Stream.AccessUnit raw, int width, int height, long captureTsUs = -1)
        {
            var au = ParamSets.Fix(raw);   // v6.45: SPS/PPS antes de toda imagem completa
            lock (Gate)
            {
                long ts = captureTsUs > 0 ? captureTsUs : (long)(Clock.Elapsed.TotalMilliseconds * 1000);
                if (ts <= _lastTsUs) ts = _lastTsUs + 1;   // sempre crescente
                _lastTsUs = ts;
                if (Pub.Push(au.Data, au.Key, ts, width, height))
                {
                    Frames++; FramesWin++; BytesWin += au.Data.Length;
                    if (au.Key) { Keys++; LastKeyAt = Clock.Elapsed; KeyPendingSince = null; }
                }
                else Rejected++;
                var fb = Pub.TakeFeedback();
                if (fb.KeyframeRequested) { KeyReq++; KeyPendingSince ??= Clock.Elapsed; }
                if (fb.TargetBps is ulong tb) { TargetBps = tb; TargetFps = fb.TargetFps; }
                return fb;
            }
        }

        public void Stats(Process? ffmpegProc, ref TimeSpan ffCpu0, ref TimeSpan myCpu0, Process me)
        {
            var now = Clock.Elapsed;
            if (now - LastStats < TimeSpan.FromSeconds(1)) return;
            double secs = (now - LastStats).TotalSeconds; LastStats = now;
            double ffCpu = 0, myCpu = 0;
            try { if (ffmpegProc != null) { ffmpegProc.Refresh(); var c = ffmpegProc.TotalProcessorTime; ffCpu = (c - ffCpu0).TotalSeconds / secs / Environment.ProcessorCount * 100; ffCpu0 = c; } } catch { }
            try { me.Refresh(); var c = me.TotalProcessorTime; myCpu = (c - myCpu0).TotalSeconds / secs / Environment.ProcessorCount * 100; myCpu0 = c; } catch { }
            long subWin = Interlocked.Exchange(ref SubmittedWin, 0), convWin = Interlocked.Exchange(ref ConvertTicksWin, 0);
            bool gpu = Enc == "mf-gpu";
            lock (Gate)
            {
                Send(new
                {
                    t = "stats", width = Width, height = Height, fps = Math.Round(FramesWin / secs, 1), mbps = Math.Round(BytesWin * 8 / secs / 1e6, 2),
                    frames = Frames, rejected = Rejected, keys = Keys, keyReq = KeyReq,
                    targetMbps = TargetBps is ulong t ? Math.Round(t / 1e6, 2) : (double?)null, targetFps = TargetFps,
                    encMbps = Mf != null ? Math.Round(EncoderBitrate / 1e6, 2) : (double?)null, dropped = Mf != null ? Mf.Dropped : (long?)null, safetyKeys = SafetyKeys, keysSlowed = Follower?.KeysSlowed,
                    qFps = Gov?.Fps, qTop = Gov?.TopFps, qDowns = Gov?.Downs,
                    inFps = gpu ? Math.Round(subWin / secs, 1) : (double?)null,
                    convMs = gpu ? Math.Round(TimeSpan.FromTicks(convWin).TotalMilliseconds / Math.Max(1, subWin), 2) : (double?)null,
                    lowFps = MfLow != null ? Math.Round(Interlocked.Exchange(ref LowFramesWin, 0) / secs, 1) : (double?)null,
                    idleFps = gpu ? Math.Round(Interlocked.Exchange(ref SkippedWin, 0) / secs, 1) : (double?)null,
                    cpuFfmpeg = Math.Round(ffCpu, 1), cpuSelf = Math.Round(myCpu, 1), encoder = Enc
                });
                FramesWin = 0; BytesWin = 0;
                // v6.48: só avisa quando um pedido de imagem completa está esperando há > 3 s (antes avisava por pedidos já atendidos)
                if (KeyPendingSince is TimeSpan since && Published && now - since > TimeSpan.FromSeconds(3) && now - LastKeyWarn > TimeSpan.FromSeconds(10))
                {
                    LastKeyWarn = now;
                    Warn($"Quem assiste pediu uma imagem completa há {(int)(now - since).TotalSeconds} s e ainda não saiu — pode estar vendo tela preta.");
                }
                KeyReqAtLastStats = KeyReq;
            }
        }
    }

    static async Task<int> RunAsync()
    {
        var first = Console.In.ReadLine();
        if (string.IsNullOrWhiteSpace(first)) return 2;
        var cfg = JsonNode.Parse(first)!;
        string url = (string?)cfg["url"] ?? "", token = (string?)cfg["token"] ?? "", ffiPath = (string?)cfg["ffi"] ?? "", ffmpeg = (string?)cfg["ffmpeg"] ?? "";
        string encoder = (string?)cfg["encoder"] ?? "mf";
        bool fitSize = ((string?)cfg["onResize"] ?? "fit") != "reopen";
        bool autoQuality = ((string?)cfg["quality"] ?? "auto") != "fixed";
        bool cursor = (bool?)cfg["cursor"] ?? true;
        bool lowLayer = (bool?)cfg["lowLayer"] ?? true;   // v6.58
        bool cropWindow = (bool?)cfg["cropWindow"] ?? false;   // v6.60: Windows 10, janela sem a borda amarela
        long window = (long?)cfg["window"] ?? 0;
        int monitor = (int?)cfg["monitor"] ?? 0, fps = Math.Clamp((int?)cfg["fps"] ?? 60, 15, 60);
        int kbpsCfg = (int?)cfg["kbps"] ?? 8000;   // v6.55: 0 = automático pelo tamanho que sai
        int kbps = kbpsCfg <= 0 ? 8000 : Math.Clamp(kbpsCfg, 1000, 50000);
        int maxW = Math.Max(0, (int?)cfg["maxWidth"] ?? 0), maxH = Math.Max(0, (int?)cfg["maxHeight"] ?? 0);   // v6.55: limite do plano
        MfH264Encoder.QualityVsSpeed = Math.Clamp((int?)cfg["speed"] ?? -1, -1, 100);   // v7.17.1: PC fraco → codificador mais rápido
        if (!File.Exists(ffiPath)) throw new FileNotFoundException("livekit_ffi.dll não encontrado.");
        bool hasFfmpeg = File.Exists(ffmpeg);   // v6.55: o FFmpeg é só reserva (a transmissão normal não precisa dele)

        using var stop = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            try
            {
                string? l;
                while ((l = Console.In.ReadLine()) != null)
                {
                    var t = l.Trim();
                    if (t == "stop") break;
                    if (t.StartsWith('{')) Commands.Enqueue(t);   // v7.17.1: {"t":"relief","dir":"down"|"up"|"restore"} (processador no limite)
                }
            }
            catch { }
            stop.Cancel();   // "stop" ou o VYRON fechou
        });

        State("Abrindo o LiveKit nativo…");
        var ffi = LiveKitFfi.Load(ffiPath);
        ffi.Panic += m => { Send(new { t = "error", text = "LiveKit: " + m }); stop.Cancel(); };
        using var pub = new NativeScreenPublisher(ffi);
        pub.Disconnected += why => { Send(new { t = "error", text = "A sala desconectou (" + why + ")." }); stop.Cancel(); };
        State("Conectando na sala…");
        await pub.ConnectAsync(url, token);

        var s = new Session { Pub = pub, Fps = fps, Fps0 = fps, Kbps = kbps, Enc = encoder, AutoQuality = autoQuality, AutoKbps = kbpsCfg <= 0, MaxW = maxW, MaxH = maxH, Cursor = cursor, Window = new IntPtr(window), LowLayer = lowLayer, CropWindow = cropWindow };
        if (s.Window != IntPtr.Zero && s.Enc is not ("mf-gpu" or "gpu-sw")) s.Enc = "mf-gpu";   // janela: só pela captura do Windows (o FFmpeg não pega janela)
        LogLine("Qualidade: " + (autoQuality ? "automática (baixa os quadros/s se o PC não aguentar)" : "fixa"));
        var me = Process.GetCurrentProcess();
        // v6.48: acima do normal — com o processador no limite (jogo pesado) a transmissão não pode ficar para trás
        try { me.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
        TimeSpan myCpu0 = me.TotalProcessorTime;
        // v6.52: PC sem codificador H.264 na placa (sem placa de vídeo, placa antiga, máquina virtual) → direto pelo processador
        if (s.Enc is "mf-gpu" or "mf")
        {
            var hw = MfH264Encoder.HardwareNames();
            LogLine("Codificadores da placa neste PC: " + (hw.Count > 0 ? string.Join(", ", hw) : "nenhum"));
            if (hw.Count == 0) { Warn("Este PC não tem codificador de vídeo na placa — transmitindo pelo processador (até 720p)."); s.Enc = s.Enc == "mf-gpu" ? "gpu-sw" : "mf-sw"; }
        }
        if (s.Enc is "mf-sw" or "x264" or "gpu-sw") UseCpuLimits(s);
        var tried = new HashSet<string> { encoder, s.Enc };
        int zeroRuns = 0, exitCode = 0;
        var restarts = new Queue<TimeSpan>();
        string lastTail = "";

        try
        {
            while (!stop.IsCancellationRequested)
            {
                State("Abrindo a captura e o codificador…");
                if (s.Enc is "mf-gpu" or "gpu-sw")
                {
                    long gpuFrames = 0;
                    TimeSpan noCpu = TimeSpan.Zero;
                    try { gpuFrames = await RunGpuEncoder(s, monitor, fitSize, s.Enc == "gpu-sw", stop.Token, () => s.Stats(null, ref noCpu, ref myCpu0, me)); }
                    catch (Exception ex) when (!stop.IsCancellationRequested) { LogLine("erro: " + ex.Message); lastTail = ex.Message; }
                    if (stop.IsCancellationRequested) break;
                    if (s.EndAll != null) { Send(new { t = "error", text = s.EndAll }); break; }   // v6.57: ex.: a janela foi fechada
                    if (gpuFrames == 0 && s.Frames == 0)
                    {
                        // v6.55: placa → processador (captura pela placa) → FFmpeg (só se já estiver no PC; janela não)
                        string? nxt = s.Enc == "mf-gpu" ? "gpu-sw" : hasFfmpeg && s.Window == IntPtr.Zero ? "mf" : null;
                        if (nxt == null || !tried.Add(nxt))
                        {
                            Send(new { t = "error", text = "A tela nativa não funcionou neste PC.\n" + lastTail });
                            exitCode = 3; break;
                        }
                        Warn($"{Label(s.Enc)} não funcionou neste PC — tentando {Label(nxt)}.");
                        s.Enc = nxt;
                        if (nxt == "gpu-sw") UseCpuLimits(s);
                        continue;
                    }
                    if (gpuFrames == 0)
                    {
                        if (++zeroRuns <= 60)
                        {
                            if (zeroRuns == 1) Warn("O Windows bloqueou a captura por enquanto (tela de permissão ou de administrador aberta?) — tentando de novo a cada 1 s…");
                            await Task.Delay(1000);
                            continue;
                        }
                        Send(new { t = "error", text = "A captura ficou bloqueada pelo Windows por mais de 1 minuto — parei.\n" + lastTail });
                        exitCode = 3; break;
                    }
                    zeroRuns = 0;
                    if (s.Rescale) { s.Rescale = false; continue; }   // v7.17: diminuiu a resolução de propósito (não é queda da captura)
                    var g0 = s.Clock.Elapsed;
                    while (restarts.Count > 0 && g0 - restarts.Peek() > TimeSpan.FromMinutes(1)) restarts.Dequeue();
                    if (restarts.Count >= 10) { Send(new { t = "error", text = "A captura caiu 10 vezes em 1 minuto — parei.\n" + lastTail }); exitCode = 3; break; }
                    restarts.Enqueue(g0);
                    Warn("A captura foi interrompida pelo Windows — reabrindo…");
                    await Task.Delay(300);
                    continue;
                }
                if (s.AutoQuality && s.Enc is "mf" or "mf-sw")
                {
                    s.Gov ??= new QualityGovernor(s.Enc == "mf-sw" ? QualityGovernor.CpuLadder : QualityGovernor.GpuLadder, s.Fps);
                    s.Fps = s.Gov.Fps;   // v6.54: o FFmpeg captura no ritmo da qualidade automática
                }
                if (!hasFfmpeg) { Send(new { t = "error", text = "Esta forma de transmitir precisa do FFmpeg, que não está neste PC." }); exitCode = 3; break; }
                var args = FfmpegArgs(s.Enc, monitor, s.Fps, s.Kbps, s.MaxH, s.Cursor);
                LogLine("ffmpeg " + string.Join(' ', args));
                var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false, CreateNoWindow = true };
                foreach (var x in args) psi.ArgumentList.Add(x);
                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("O FFmpeg não abriu.");
                try { proc.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
                var errTail = new Queue<string>();
                var rawSize = new TaskCompletionSource<(int W, int H)>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool raw = s.Enc is "mf" or "mf-sw";
                _ = Task.Run(async () =>
                {
                    var rx = new Regex(@"Video: rawvideo.*?(\d{2,5})x(\d{2,5})");
                    try
                    {
                        string? l;
                        while ((l = await proc.StandardError.ReadLineAsync()) != null)
                        {
                            lock (errTail) { errTail.Enqueue(l); while (errTail.Count > 20) errTail.Dequeue(); }
                            if (raw && !rawSize.Task.IsCompleted && rx.Match(l) is { Success: true } m)
                                rawSize.TrySetResult((int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
                            // no modo "info" o FFmpeg fala muito na abertura: só vai para o registro o que importa
                            if (!raw || rawSize.Task.IsCompleted || l.Contains("rror") || l.Contains("ailed") || l.Contains("denied")) LogLine("ffmpeg: " + l);
                        }
                    }
                    catch { }
                    rawSize.TrySetResult((0, 0));
                });

                long framesThisRun = 0;
                TimeSpan ffCpu0 = TimeSpan.Zero;
                try
                {
                    framesThisRun = raw
                        ? await RunWindowsEncoder(s, proc, rawSize.Task, stop.Token, () => s.Stats(proc, ref ffCpu0, ref myCpu0, me))
                        : await RunFfmpegEncoder(s, proc, stop.Token, () => s.Stats(proc, ref ffCpu0, ref myCpu0, me));
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    LogLine("erro: " + ex.Message);
                    lock (errTail) errTail.Enqueue(ex.Message);
                }
                finally { try { if (!proc.HasExited) proc.Kill(true); } catch { } }
                lock (errTail) lastTail = string.Join("\n", errTail);
                if (stop.IsCancellationRequested) break;

                if (framesThisRun == 0)
                {
                    if (s.Frames > 0)
                    {
                        // v6.46: já estava transmitindo e o Windows ainda não devolveu a captura → tenta de novo a cada 1 s por até 1 minuto
                        if (++zeroRuns <= 60)
                        {
                            if (zeroRuns == 1) Warn("O Windows bloqueou a captura por enquanto (tela de permissão ou de administrador aberta?) — tentando de novo a cada 1 s…");
                            await Task.Delay(1000);
                            continue;
                        }
                        Send(new { t = "error", text = "A captura ficou bloqueada pelo Windows por mais de 1 minuto — parei.\n" + lastTail });
                        exitCode = 3; break;
                    }
                    // codificador que não funcionou neste PC → o próximo (Windows → NVIDIA → AMD direto → AMD com cópia)
                    // v6.52: por último, sem placa: o codificador do Windows pelo processador e depois o x264 do FFmpeg
                    var next = s.Enc switch { "mf" => "nvenc", "nvenc" => "amf", "amf" => "amf-copy", "amf-copy" => "mf-sw", "mf-sw" => "x264", _ => null };
                    if (next != null && tried.Add(next))
                    {
                        Warn($"{Label(s.Enc)} não funcionou neste PC — tentando {Label(next)}.");
                        s.Enc = next;
                        if (next is "mf-sw" or "x264") UseCpuLimits(s);
                        continue;
                    }
                    Send(new { t = "error", text = "O FFmpeg não entregou imagem.\n" + lastTail });
                    exitCode = 3; break;
                }
                zeroRuns = 0;
                if (s.LevelChange) { s.LevelChange = false; continue; }   // v6.54: só trocou o ritmo (não foi queda)
                // a captura caiu (janela de administrador, jogo em tela cheia exclusiva, mudança de resolução...) → reabre (até 10/min)
                var t0 = s.Clock.Elapsed;
                while (restarts.Count > 0 && t0 - restarts.Peek() > TimeSpan.FromMinutes(1)) restarts.Dequeue();
                if (restarts.Count >= 10) { Send(new { t = "error", text = "A captura caiu 10 vezes em 1 minuto — parei.\n" + lastTail }); exitCode = 3; break; }
                restarts.Enqueue(t0);
                Warn("A captura foi interrompida pelo Windows — reabrindo…");
                await Task.Delay(700);
            }
        }
        finally
        {
            State("Encerrando…");
            s.Mf?.Dispose(); s.Mf = null;
            await pub.DisconnectAsync();
        }
        return exitCode;
    }

    /// <summary>Etapa 1: o FFmpeg já entrega H.264; aqui só corta os quadros e manda.</summary>
    static async Task<long> RunFfmpegEncoder(Session s, Process proc, CancellationToken stop, Action stats)
    {
        var h264 = new H264Stream();
        var buf = new byte[1 << 18];
        var stdout = proc.StandardOutput.BaseStream;
        bool waitKey = true;
        long framesThisRun = 0;
        Task<int>? readTask = null;
        while (!stop.IsCancellationRequested)
        {
            readTask ??= stdout.ReadAsync(buf, 0, buf.Length);
            var done = await Task.WhenAny(readTask, Task.Delay(1000, CancellationToken.None));
            if (done == readTask)
            {
                int n = await readTask; readTask = null;
                if (n <= 0) break;   // o FFmpeg terminou
                foreach (var au in h264.Feed(buf.AsSpan(0, n)))
                {
                    if (!await EnsurePublished(s, au)) continue;
                    if (waitKey)
                    {
                        if (!au.Key) continue;
                        waitKey = false;
                        if (H264Stream.SizeOf(au.Data) is { } sz && sz != (s.Width, s.Height)) { LogLine($"A resolução mudou: {s.Width}×{s.Height} → {sz.Width}×{sz.Height}"); (s.Width, s.Height) = sz; }
                        State($"Ao vivo: {s.Width}×{s.Height} {s.Fps} fps ({Label(s.Enc)})");
                        Send(new { t = "live", width = s.Width, height = s.Height, fps = s.Fps, encoder = s.Enc });
                    }
                    s.Push(au, s.Width, s.Height);
                    framesThisRun++;
                }
            }
            stats();
            if (proc.HasExited && readTask == null) break;
        }
        return framesThisRun;
    }

    static async Task<bool> EnsurePublished(Session s, H264Stream.AccessUnit au)
    {
        if (s.Published) return true;
        if (!au.Key || H264Stream.SizeOf(s.ParamSets.Fix(au).Data) is not { } size) return false;
        (s.Width, s.Height) = size;
        State($"Publicando {s.Width}×{s.Height}…");
        await s.Pub.PublishAsync(s.Width, s.Height, (ulong)s.Kbps * 1000, s.Fps);
        s.Published = true;
        return true;
    }

    /// <summary>
    /// Etapa 2: o FFmpeg entrega a imagem crua (NV12) e o codificador do Windows faz o H.264 aqui, seguindo o LiveKit:
    ///  • taxa: o LiveKit diz quanto a rede aguenta → o codificador muda na hora (no máximo a taxa escolhida);
    ///  • imagem completa: só quando alguém pede (no máximo 1 a cada 0,5 s) e uma de segurança a cada 10 s.
    /// </summary>
    static async Task<long> RunWindowsEncoder(Session s, Process proc, Task<(int W, int H)> sizeTask, CancellationToken stop, Action stats)
    {
        var done = await Task.WhenAny(sizeTask, Task.Delay(15000, stop));
        if (done != sizeTask) return 0;
        var (w, h) = await sizeTask;
        if (w <= 0 || h <= 0) return 0;

        if (s.Mf != null && (s.Width != w || s.Height != h)) { s.Mf.Dispose(); s.Mf = null; LogLine($"A resolução mudou: {s.Width}×{s.Height} → {w}×{h}"); }
        if (s.Mf != null && s.Mf.Fps != s.Fps) { s.Mf.Dispose(); s.Mf = null; }   // v6.54: outro ritmo → codificador novo
        if (s.Mf == null)
        {
            State(s.Enc == "mf-sw" ? "Abrindo o codificador do Windows (processador)…" : "Abrindo o codificador do Windows (placa de vídeo)…");
            if (s.AutoKbps) s.Kbps = AutoKbps(h, s.Enc == "mf-sw");   // v6.55
            int maxB = (s.Gov?.KbpsFor(s.Kbps, s.Fps) ?? s.Kbps) * 1000;
            int start = s.EncoderBitrate > 0 ? Math.Min(s.EncoderBitrate, maxB) : maxB;
            var mf = new MfH264Encoder(w, h, s.Fps, start, hardware: s.Enc != "mf-sw");
            var err = mf.WaitReady(TimeSpan.FromSeconds(15));
            if (err != null) { mf.Dispose(); LogLine("Codificador do Windows: " + err); return 0; }
            s.Mf = mf; s.EncoderBitrate = start;
            s.Follower = new EncoderFollower(maxB, start);
            LogLine($"Codificador do Windows: {mf.Encoder?.Name} ({(mf.Encoder?.Hardware == true ? "placa de vídeo" : "software")}, {(mf.Encoder?.Async == true ? "assíncrono" : "síncrono")})");
            if (mf.SequenceHeader != null) s.ParamSets.Fix(new H264Stream.AccessUnit(mf.SequenceHeader, false));   // guarda o SPS/PPS do formato
            mf.Failed += e => { Warn("O codificador do Windows parou: " + e); if (ReferenceEquals(s.Mf, mf)) s.Mf = null; try { proc.Kill(true); } catch { } };
            mf.Output += (data, t) => OnEncoded(s, data, t);
        }
        s.Width = w; s.Height = h;
        if (!s.Published)
        {
            State($"Publicando {w}×{h}…");
            await s.Pub.PublishAsync(w, h, (ulong)s.Kbps * 1000, s.Fps);
            s.Published = true;
        }
        s.Mf.ForceKeyframe();   // quem já está assistindo precisa de uma imagem completa depois de reabrir
        State($"Ao vivo: {w}×{h} {s.Fps} fps (codificador do Windows: {s.Mf.Encoder?.Name})");
        Send(new { t = "live", width = w, height = h, fps = s.Fps, encoder = s.Enc });

        var stdout = proc.StandardOutput.BaseStream;
        int frameBytes = s.Mf.FrameBytes;
        long framesThisRun = 0;
        long framesBefore = Interlocked.Read(ref s.Frames);
        var mfNow = s.Mf;
        var buf = mfNow.Rent();
        int filled = 0;
        var startedAt = s.Clock.Elapsed;
        var gov = new GovernorFeed(s);
        Task<int>? readTask = null;
        while (!stop.IsCancellationRequested)
        {
            readTask ??= stdout.ReadAsync(buf, filled, frameBytes - filled);
            var doneRead = await Task.WhenAny(readTask, Task.Delay(1000, CancellationToken.None));
            if (doneRead == readTask)
            {
                int n = await readTask; readTask = null;
                if (n <= 0) break;   // o FFmpeg terminou
                filled += n;
                if (filled == frameBytes)
                {
                    mfNow.Encode(buf, s.Clock.Elapsed.Ticks);   // Ticks = 100 ns, a unidade do Media Foundation
                    buf = mfNow.Rent(); filled = 0;
                    Interlocked.Increment(ref s.Submitted); Interlocked.Increment(ref s.SubmittedWin);
                }
            }
            framesThisRun = Interlocked.Read(ref s.Frames) - framesBefore;
            // o codificador abriu mas não entrega nada (alguns não aceitam imagem na memória) → desiste e usa o FFmpeg
            if (framesThisRun == 0 && s.Clock.Elapsed - startedAt > TimeSpan.FromSeconds(6))
            {
                LogLine("Codificador do Windows: nenhum quadro em 6 s.");
                if (ReferenceEquals(s.Mf, mfNow)) { s.Mf = null; mfNow.Dispose(); }
                break;
            }
            if (s.Mf == null) break;   // o codificador parou
            stats();
            // v6.54: qualidade automática → reabre o FFmpeg no ritmo novo (o codificador é refeito na volta)
            if (gov.Tick() is int nf) { s.Fps = nf; s.LevelChange = true; break; }
            if (proc.HasExited && readTask == null) break;
        }
        return Math.Max(framesThisRun, Interlocked.Read(ref s.Frames) - framesBefore);
    }

    /// <summary>Saída do codificador do Windows (thread dele): manda para a sala e aplica o que o LiveKit pediu.</summary>
    /// <summary>v6.58: saída do codificador da camada leve.</summary>
    static void OnEncodedLow(Session s, byte[] data, long time100ns)
    {
        if (!s.Pub.LowPublished) return;
        bool key = false;
        foreach (var (_, p, _) in H264Stream.Nals(data)) if ((data[p] & 0x1F) == 5) { key = true; break; }
        var au = s.ParamSetsLow.Fix(new H264Stream.AccessUnit(data, key));
        NativeScreenPublisher.Feedback fb;
        ulong? target;
        lock (s.Gate)
        {
            long ts = time100ns > 0 ? time100ns / 10 : (long)(s.Clock.Elapsed.TotalMilliseconds * 1000);
            if (ts <= s.LowLastTs) ts = s.LowLastTs + 1;
            s.LowLastTs = ts;
            if (s.Pub.PushLow(au.Data, au.Key, ts)) s.LowFramesWin++;
            fb = s.Pub.TakeLowFeedback();
            if (fb.TargetBps is ulong tb) s.LowTargetBps = tb;
            target = s.LowTargetBps;
        }
        var lo = s.MfLow; var f = s.FollowerLow;
        if (lo == null || f == null) return;
        f.OnFeedback(fb, target, s.Clock.Elapsed, lo.ForceKeyframe, b => lo.SetBitrate(b));
    }

    static void OnEncoded(Session s, byte[] data, long time100ns)
    {
        bool key = false;
        foreach (var (_, p, _) in H264Stream.Nals(data)) if ((data[p] & 0x1F) == 5) { key = true; break; }
        if (!s.Published) return;
        var fb = s.Push(new H264Stream.AccessUnit(data, key), s.Width, s.Height, time100ns > 0 ? time100ns / 10 : -1);
        var mf = s.Mf;
        if (mf == null || s.Follower == null) return;
        ulong? target; lock (s.Gate) target = s.TargetBps;
        var now = s.Clock.Elapsed;
        s.Follower.OnFeedback(fb, target, now, mf.ForceKeyframe, b => { mf.SetBitrate(b); s.EncoderBitrate = b; });
        // v6.48: imagem completa de segurança contada no relógio (o intervalo do codificador conta quadros, e com a tela parada
        // ou o processador no limite saem menos quadros — chegou a passar de 20 s sem nenhuma)
        TimeSpan lastKey; lock (s.Gate) lastKey = s.LastKeyAt;
        if (now - lastKey > TimeSpan.FromSeconds(10) && now - s.LastSafetyKey > TimeSpan.FromSeconds(2))
        {
            s.LastSafetyKey = now; s.SafetyKeys++;
            mf.ForceKeyframe();
        }
    }

    /// <summary>
    /// Etapa 2b (v6.48): tudo na placa de vídeo, sem FFmpeg. Uma thread (prioridade acima do normal) pega a imagem do monitor
    /// no ritmo escolhido (fps), converte para NV12 na própria placa e entrega a textura ao codificador do Windows, que usa a
    /// mesma placa. Sem cursor do mouse nesta etapa. Devolve quantos quadros saíram (0 = não funcionou / bloqueado).
    /// Quando o Windows tira a captura (tela de administrador, mudança de resolução, jogo em tela cheia), sai e o laço de
    /// fora reabre tudo (placa nova, codificador novo).
    /// </summary>
    static async Task<long> RunGpuEncoder(Session s, int monitor, bool fitSize, bool software, CancellationToken stop, Action stats)
    {
        long framesBefore = Interlocked.Read(ref s.Frames);
        var opened = new TaskCompletionSource<(int W, int H)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MfH264Encoder? mf = null, low = null;
        GpuCapture? cap = null;
        using var quit = new ManualResetEventSlim();
        using var reg = stop.Register(() => quit.Set());
        if (s.AutoQuality) s.Gov ??= new QualityGovernor(software ? QualityGovernor.CpuLadder : QualityGovernor.GpuLadder, s.Fps);
        Interlocked.Exchange(ref s.PendingFps, 0);

        // abre um codificador na placa da captura e liga a saída dele na sala
        MfH264Encoder? OpenEncoder(int fps, int startBps, out string? err)
        {
            // v6.55: sem codificador na placa → o do Windows por software (a imagem vem da placa para a memória)
            var e = new MfH264Encoder(cap!.Width, cap.Height, fps, startBps, hardware: !software, d3dDevice: software ? IntPtr.Zero : cap.Device);
            err = e.WaitReady(TimeSpan.FromSeconds(15));
            if (err != null) { e.Dispose(); return null; }
            if (e.SequenceHeader != null) s.ParamSets.Fix(new H264Stream.AccessUnit(e.SequenceHeader, false));
            e.Output += (data, t) => OnEncoded(s, data, t);
            e.Failed += m => { Warn("O codificador do Windows parou: " + m); if (ReferenceEquals(s.Mf, e)) s.Mf = null; quit.Set(); };
            return e;
        }

        var thread = new Thread(() =>
        {
            string? why = null;
            TimeBeginPeriod(1);   // espera com precisão de 1 ms (o normal do Windows é ~15 ms)
            try
            {
                int capW = s.MaxW, capH = s.MaxH;
                if (software) { capW = capW > 0 ? Math.Min(capW, 1280) : 1280; capH = capH > 0 ? Math.Min(capH, 720) : 720; }   // processador: até 720p
                cap = new GpuCapture(monitor, fitSize, capW, capH, s.Cursor, s.Window, s.CropWindow);
                if (s.AutoKbps) s.Kbps = AutoKbps(cap.Height, software);
                LogLine($"Captura pela placa: {cap.AdapterName} (fabricante 0x{cap.VendorId:X4}), {cap.Width}×{cap.Height} • resolução mudou: {(fitSize ? "encaixar" : "refazer o codificador")}");
                int fps0 = s.Gov?.Fps ?? s.Fps;
                int max0 = (s.Gov?.KbpsFor(s.Kbps, fps0) ?? s.Kbps) * 1000;
                int start = s.EncoderBitrate > 0 ? Math.Min(s.EncoderBitrate, max0) : max0;
                mf = OpenEncoder(fps0, start, out var err);
                if (mf == null) { why = "Codificador do Windows (direto na placa): " + err; opened.TrySetResult((0, 0)); return; }
                s.Fps = fps0;
                s.Follower = new EncoderFollower(max0, mf.AppliedBitrate);
                s.EncoderBitrate = mf.AppliedBitrate;
                LogLine($"Codificador do Windows ({(software ? "pelo processador" : "direto na placa")}): {mf.Encoder?.Name} ({(mf.Encoder?.Async == true ? "assíncrono" : "síncrono")}), {cap.Width}×{cap.Height}, {fps0} quadros/s, até {s.Kbps / 1000.0:0.#} Mbps");
                if (mf.RateInfo.Length > 0) LogLine("Taxa aceita pelo codificador: " + mf.RateInfo);
                s.Mf = mf;
                // v6.58: camada leve (540p ou 360p, 30 quadros/s) — quem assiste com PC/internet fraca recebe esta
                if (!software && s.LowLayer)
                {
                    int lowH = cap.Height >= 900 ? 540 : cap.Height >= 600 ? 360 : 0;
                    if (lowH > 0 && cap.EnableLow(lowH))
                    {
                        int lowK = (lowH >= 540 ? 1500 : 700) * 1000;
                        var e = new MfH264Encoder(cap.LowWidth, cap.LowHeight, 30, lowK, hardware: true, d3dDevice: cap.Device);
                        var er = e.WaitReady(TimeSpan.FromSeconds(15));
                        if (er != null) { e.Dispose(); LogLine("Camada leve não abriu: " + er); }
                        else
                        {
                            if (e.SequenceHeader != null) s.ParamSetsLow.Fix(new H264Stream.AccessUnit(e.SequenceHeader, false));
                            e.Output += (data, t) => OnEncodedLow(s, data, t);
                            e.Failed += m => { LogLine("A camada leve parou: " + m); if (ReferenceEquals(s.MfLow, e)) s.MfLow = null; };
                            s.FollowerLow = new EncoderFollower(lowK, e.AppliedBitrate);
                            s.LowKbps = lowK;
                            low = e; s.MfLow = e;
                            LogLine($"Camada leve: {cap.LowWidth}×{cap.LowHeight}, 30 quadros/s, até {lowK / 1e6:0.#} Mbps");
                        }
                    }
                }
                opened.TrySetResult((cap.Width, cap.Height));
                if (!WaitPublished(s, mf, quit)) return;
                long lowTick = 0;

                var interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / fps0);
                var due = s.Clock.Elapsed;
                var reopens = new Queue<TimeSpan>();
                // v7.92: tela parada (nenhuma imagem nova nem mouse) → depois de 1 s no ritmo cheio (o texto fica nítido), só
                // 4 quadros/s (quem assiste não vê "congelado"); qualquer mudança volta na hora ao ritmo cheio. Antes refazia
                // conversão, cursor e codificação da MESMA imagem 60×/s (placa e driver ocupados à toa).
                var idleAfter = TimeSpan.FromSeconds(1); var idleEvery = TimeSpan.FromMilliseconds(250);
                var lastFresh = s.Clock.Elapsed; var lastSent = TimeSpan.Zero;
                while (!quit.IsSet && ReferenceEquals(s.Mf, mf))
                {
                    // v6.54: qualidade automática pediu outro ritmo → troca o codificador (mesma placa, mesmo tamanho)
                    int nf = Interlocked.Exchange(ref s.PendingFps, 0);
                    if (nf > 0 && nf != mf.Fps)
                    {
                        var old = mf;
                        s.Mf = null;
                        old.Dispose();
                        if (!old.Exited) { why = "O codificador antigo não fechou a tempo."; break; }
                        int maxB = (s.Gov?.KbpsFor(s.Kbps, nf) ?? s.Kbps) * 1000;
                        var nm = OpenEncoder(nf, Math.Min(Math.Max(s.EncoderBitrate, 300_000), maxB), out var err2);
                        if (nm == null) { mf = null; why = "Não abriu o codificador com " + nf + " quadros/s: " + err2; break; }
                        mf = nm;
                        s.Follower = new EncoderFollower(maxB, nm.AppliedBitrate);
                        s.EncoderBitrate = nm.AppliedBitrate;
                        s.Fps = nf;
                        s.Mf = nm;
                        nm.ForceKeyframe();
                        interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / nf);
                        due = s.Clock.Elapsed;
                        State($"Ao vivo: {cap.Width}×{cap.Height} {nf} fps (direto na placa: {nm.Encoder?.Name})");
                        continue;
                    }
                    try
                    {
                        // v6.49: espera a hora do quadro FORA da placa e só então pega a imagem mais recente (sem esperar).
                        // Antes a espera era dentro do AcquireNextFrame, que segura a placa — o codificador (que usa a
                        // mesma placa) ficava esperando e na NVIDIA saíam só ~16 quadros/s.
                        if (s.Paused) { if (quit.Wait(200)) break; due = s.Clock.Elapsed; continue; }   // v7.21: imagem pausada — nem captura nem codifica
                        var remain = due - s.Clock.Elapsed;
                        if (remain > TimeSpan.Zero)
                        {
                            // v7.92: dorme até a hora (relógio de 1 ms) — antes, no último 1–2 ms, girava com Thread.Yield (que volta
                            // na hora sem outra thread esperando) e queimava processador a cada quadro. Atrasar até ~1 ms não muda
                            // nada: a captura pega a imagem mais recente e "due" segue o ritmo certo.
                            int ms = (int)Math.Ceiling(remain.TotalMilliseconds);
                            if (quit.Wait(Math.Max(1, ms))) break;
                            continue;
                        }
                        bool fresh = cap.Grab(0);
                        due += interval;
                        if (s.Clock.Elapsed - due > interval * 2) due = s.Clock.Elapsed + interval;   // atrasou: não manda rajada
                        var tNow = s.Clock.Elapsed;
                        if (fresh) lastFresh = tNow;
                        else if (tNow - lastFresh > idleAfter && tNow - lastSent < idleEvery)
                        {
                            bool keyWait; lock (s.Gate) keyWait = s.KeyPendingSince != null;   // pedido de imagem completa: sai já
                            if (!keyWait) { Interlocked.Increment(ref s.Skipped); Interlocked.Increment(ref s.SkippedWin); continue; }
                        }
                        lastSent = tNow;
                        long c0 = Stopwatch.GetTimestamp();
                        var tex = cap.ConvertFrame();
                        if (software)
                        {
                            try { var buf = mf.Rent(); cap.ReadNv12(tex, buf); mf.Encode(buf, s.Clock.Elapsed.Ticks); }
                            finally { GpuCapture.Release(tex); }
                        }
                        Interlocked.Add(ref s.ConvertTicksWin, (long)((Stopwatch.GetTimestamp() - c0) * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
                        long ts100 = s.Clock.Elapsed.Ticks;
                        if (!software) mf.EncodeTexture(tex, ts100);   // a referência da textura passa para o codificador
                        // v6.58: camada leve com a mesma imagem (no máximo 30 quadros/s)
                        if (low != null && ReferenceEquals(s.MfLow, low) && s.Pub.LowPublished && (mf.Fps <= 30 || (++lowTick & 1) == 0))
                        {
                            var lt = cap.ConvertLow();
                            if (lt != IntPtr.Zero) low.EncodeTexture(lt, ts100);
                        }
                        Interlocked.Increment(ref s.Submitted); Interlocked.Increment(ref s.SubmittedWin);
                    }
                    catch (GpuCapture.SizeChangedException ex) { why = "A resolução mudou (" + ex.Message + ") — refazendo o codificador."; break; }
                    catch (Exception ex) when (GpuCapture.IsAccessLost(ex) || GpuCapture.IsAccessDenied(ex))
                    {
                        // v6.49: o Windows tirou a captura (mudança de resolução, jogo em tela cheia, tela de administrador):
                        // reabre SÓ a captura — a placa e o codificador continuam, e quem assiste não precisa recomeçar
                        var now = s.Clock.Elapsed;
                        while (reopens.Count > 0 && now - reopens.Peek() > TimeSpan.FromMinutes(1)) reopens.Dequeue();
                        if (reopens.Count >= 30) { why = "A captura caiu 30 vezes em 1 minuto."; break; }
                        reopens.Enqueue(now);
                        LogLine("O Windows tirou a captura (" + ex.Message + ") — reabrindo só a captura…");
                        if (!ReopenCapture(cap, quit)) break;
                        LogLine($"Captura reaberta: monitor em {cap.SourceWidth}×{cap.SourceHeight}" + (cap.SourceWidth != cap.Width || cap.SourceHeight != cap.Height ? $", encaixado em {cap.Width}×{cap.Height}" : ""));
                        mf.ForceKeyframe();
                        due = s.Clock.Elapsed;
                    }
                }
            }
            catch (Exception ex)
            {
                if (ex is GpuCapture.WindowClosedException) s.EndAll = ex.Message;
                why = ex is GpuCapture.SizeChangedException ? "A resolução mudou (" + ex.Message + ") — refazendo o codificador."
                    : ex is GpuCapture.WindowClosedException ? ex.Message
                    : GpuCapture.IsAccessLost(ex) ? "O Windows tirou a captura (" + ex.Message + ")."
                    : GpuCapture.IsAccessDenied(ex) ? "O Windows bloqueou a captura (" + ex.Message + ")."
                    : "Captura pela placa: " + ex.Message;
                opened.TrySetResult((0, 0));
            }
            finally { TimeEndPeriod(1); finished.TrySetResult(why); }
        }) { IsBackground = true, Name = "tela-placa", Priority = ThreadPriority.AboveNormal };
        thread.Start();

        try
        {
            var (w, h) = await opened.Task;
            if (w <= 0 || h <= 0) { var why = await finished.Task; if (why != null) LogLine(why); return 0; }
            if (s.Width != 0 && (s.Width != w || s.Height != h)) LogLine($"A resolução mudou: {s.Width}×{s.Height} → {w}×{h}");
            s.Width = w; s.Height = h;
            if (!s.Published)
            {
                State($"Publicando {w}×{h}…");
                await s.Pub.PublishAsync(w, h, (ulong)s.Kbps * 1000, s.Gov?.TopFps ?? s.Fps);
                s.Published = true;
            }
            if (s.MfLow != null && cap != null && !s.Pub.LowPublished)
            {
                try { await s.Pub.PublishLowAsync(cap.LowWidth, cap.LowHeight, (ulong)s.LowKbps, 30); LogLine("Camada leve publicada (quem assiste com PC ou internet fraca recebe esta)."); }
                catch (Exception ex) { LogLine("Camada leve não publicou: " + ex.Message); }
            }
            s.MfLow?.ForceKeyframe();
            s.Mf?.ForceKeyframe();   // quem já está assistindo precisa de uma imagem completa depois de reabrir
            State($"Ao vivo: {w}×{h} {s.Fps} fps ({(software ? "pelo processador" : "direto na placa")}: {s.Mf?.Encoder?.Name})");
            Send(new { t = "live", width = w, height = h, fps = s.Fps, encoder = s.Enc });   // v6.55: o app sabe que a tela está no ar

            var startedAt = s.Clock.Elapsed;
            var gov = new GovernorFeed(s);
            while (!finished.Task.IsCompleted)
            {
                await Task.WhenAny(finished.Task, Task.Delay(500));
                long n = Interlocked.Read(ref s.Frames) - framesBefore;
                if (n == 0 && !s.Paused && s.Clock.Elapsed - startedAt > TimeSpan.FromSeconds(6))
                {
                    LogLine("Direto na placa: nenhum quadro em 6 s.");
                    break;
                }
                stats();
                if (!s.Paused && gov.Tick() is int nf) Interlocked.Exchange(ref s.PendingFps, nf);   // a thread de captura troca (pausada: não julga)
                if (ReliefCommands(s, h, software)) break;   // v7.17.1: degrau de resolução → reabre a captura menor/maior
                // v7.17: no ritmo mais leve e ainda travando → resolução menor (1440 → 1080 → 720 → 540); a transmissão continua
                if (s.Gov is { WantsSmaller: true } g0 && s.AutoQuality && NextSmaller(h) is int nh)
                {
                    LogLine($"Qualidade automática: o PC não está dando conta nem com {g0.Fps} quadros/s — diminuindo para {nh}p.");
                    Warn($"PC no limite: a sua tela passou para {nh}p.");
                    s.MaxH = nh; s.MaxW = 0; s.Rescale = true;
                    s.Gov = new QualityGovernor(software ? QualityGovernor.CpuLadder : QualityGovernor.GpuLadder, g0.TopFps);
                    break;
                }
            }
            var reason = finished.Task.IsCompleted ? await finished.Task : null;
            if (reason != null) LogLine(reason);
        }
        finally
        {
            quit.Set();
            s.Mf = null; s.MfLow = null;
            bool capDone = thread.Join(5000);
            var sw = Stopwatch.StartNew();
            mf?.Dispose();      // antes da captura: o codificador usa a mesma placa
            low?.Dispose();
            bool encDone = (mf == null || mf.Exited) && (low == null || low.Exited);
            LogLine($"Codificador fechado em {sw.ElapsedMilliseconds} ms" + (encDone ? "" : " — NÃO terminou: a placa fica aberta (fecha junto com o processo)"));
            if (cap != null) LogLine($"Captura pela placa: {cap.NewFrames} imagens novas do monitor nesta abertura.");
            if (capDone && encDone) { sw.Restart(); cap?.Dispose(); LogLine($"Placa fechada em {sw.ElapsedMilliseconds} ms"); }
        }
        return Interlocked.Read(ref s.Frames) - framesBefore;
    }

    /// <summary>
    /// v6.54: alimenta a qualidade automática uma vez por segundo com o que aconteceu no último segundo
    /// (quadros que saíram, que a captura entregou, que o codificador pulou e se há enxurrada de pedidos).
    /// </summary>
    sealed class GovernorFeed
    {
        readonly Session _s;
        TimeSpan _last;
        long _frames, _submitted, _dropped, _skipped;
        MfH264Encoder? _enc;
        public GovernorFeed(Session s) { _s = s; _last = s.Clock.Elapsed; _frames = Interlocked.Read(ref s.Frames); _submitted = Interlocked.Read(ref s.Submitted); }

        public int? Tick()
        {
            var g = _s.Gov; if (g == null) return null;
            var now = _s.Clock.Elapsed;
            double secs = (now - _last).TotalSeconds;
            if (secs < 1) return null;
            long fr = Interlocked.Read(ref _s.Frames), sub = Interlocked.Read(ref _s.Submitted), sk = Interlocked.Read(ref _s.Skipped);
            var enc = _s.Mf;
            long drop = enc?.Dropped ?? 0;
            long dropDelta = ReferenceEquals(enc, _enc) ? drop - _dropped : drop;   // codificador novo: conta do zero
            double idle = (sk - _skipped) / secs;   // v7.92: tela parada — não refeitos de propósito, contam como no prazo
            double outFps = (fr - _frames) / secs + idle, inFps = (sub - _submitted) / secs + idle;
            _last = now; _frames = fr; _submitted = sub; _dropped = drop; _enc = enc; _skipped = sk;
            if (enc == null) return null;   // trocando agora
            bool storm = _s.Follower?.SlowActive(now) == true;
            var r = g.Tick(now, outFps, inFps, (long)(dropDelta / secs), storm);
            if (r is int nf)
                LogLine(nf < enc.Fps ? $"Qualidade automática: baixando para {nf} quadros/s ({g.LastReason})." : $"Qualidade automática: subindo para {nf} quadros/s ({g.LastReason}).");
            return r;
        }
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] static extern uint TimeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] static extern uint TimeEndPeriod(uint ms);

    /// <summary>v6.55: taxa automática pelo tamanho que sai (o LiveKit ainda baixa sozinho se a internet não aguentar).</summary>
    /// <summary>
    /// v7.17.1: escada do processador no limite, um degrau por pedido do VYRON (no mínimo 8 s entre eles, quem controla é o app):
    /// 30 quadros/s → 720p → 20 quadros/s → 540p → 15 quadros/s. "up" volta um degrau; "restore" volta tudo.
    /// Devolve true quando a resolução muda (a captura é reaberta, a transmissão continua).
    /// </summary>
    static bool ReliefCommands(Session s, int h, bool software)
    {
        bool rescale = false;
        while (Commands.TryDequeue(out var line))
        {
            string dir;
            try { dir = (string?)JsonNode.Parse(line)?["dir"] ?? ""; } catch { continue; }
            if (s.PlanMaxH < 0) s.PlanMaxH = s.MaxH;
            int topFps = s.Gov?.TopFps ?? s.Fps;
            var before = (s.CapFps, s.MaxH, s.Paused);
            string? text = null;
            if (dir == "down")
            {
                if (topFps > 30) { s.CapFps = 30; text = "a sua tela passou para 30 quadros/s"; }
                else if (h > 760) { s.MaxH = 720; rescale = true; text = "a sua tela passou para 720p"; }
                else if (topFps > 20) { s.CapFps = 20; text = "a sua tela passou para 20 quadros/s"; }
                else if (h > 570) { s.MaxH = 540; rescale = true; text = "a sua tela passou para 540p"; }
                else if (topFps > 15) { s.CapFps = 15; text = "a sua tela passou para 15 quadros/s"; }
                // v7.21: PC sem codificador na placa (o processador codifica): aí a resolução pesa de verdade → 360p
                else if (software && h > 400) { s.MaxH = 360; rescale = true; text = "a sua tela passou para 360p"; }
                else if (topFps > 10) { s.CapFps = 10; text = "a sua tela passou para 10 quadros/s"; }   // v7.21: mais leve que diminuir a imagem
                else if (!s.Paused) { s.Paused = true; s.Pub.SetMuted(true); text = "pausei a imagem da sua tela para proteger a sua voz (o som da tela continua)"; }   // v7.21
                if (text != null) s.Relief.Push(before);
            }
            else if ((dir == "up" || dir == "restore") && s.Relief.Count > 0)
            {
                (int CapFps, int MaxH, bool Paused) back = s.Relief.Pop();
                if (dir == "restore") while (s.Relief.Count > 0) back = s.Relief.Pop();
                if (back.MaxH != s.MaxH) rescale = true;
                s.CapFps = back.CapFps; s.MaxH = back.MaxH;
                if (s.Paused && !back.Paused) { s.Paused = false; s.Pub.SetMuted(false); s.Mf?.ForceKeyframe(); }   // v7.21: a imagem volta
                text = s.Relief.Count == 0 ? "a sua tela voltou à qualidade normal" : "a sua tela subiu um degrau";
            }
            if (text == null) { Send(new { t = "relief", level = s.Relief.Count, text = "" }); continue; }
            // codificador: no limite, modo rápido (menos trabalho na placa/processador); tudo de volta → o do começo
            if (s.Speed0 == -2) s.Speed0 = MfH264Encoder.QualityVsSpeed;
            MfH264Encoder.QualityVsSpeed = s.Relief.Count > 0 ? (software ? 0 : Math.Min(s.Speed0 < 0 ? 33 : s.Speed0, 33)) : s.Speed0;
            // ritmo: a qualidade automática passa a ter este teto (e continua podendo baixar sozinha)
            int cap = s.CapFps > 0 ? s.CapFps : s.Fps0;
            var ladder = software ? QualityGovernor.CpuLadder : QualityGovernor.GpuLadder;
            if (cap < ladder[^1]) ladder = new[] { cap };   // v7.21: 10 quadros/s (abaixo do degrau mais leve da qualidade automática)
            s.Gov = new QualityGovernor(ladder, cap);
            Interlocked.Exchange(ref s.PendingFps, s.Gov.Fps);
            if (rescale) { s.MaxW = 0; s.Rescale = true; }
            LogLine("Processador no limite (escada): " + text + $" (degrau {s.Relief.Count}).");
            Send(new { t = "relief", level = s.Relief.Count, text });
        }
        return rescale;
    }

    /// <summary>v7.17: o próximo tamanho menor (null = já está no menor, 540p).</summary>
    static int? NextSmaller(int h) => h > 1080 ? 1080 : h > 720 ? 720 : h > 600 ? 540 : null;

    static int AutoKbps(int height, bool software)
    {
        int k = height <= 540 ? 3000 : height <= 720 ? 6000 : height <= 1080 ? 8000 : height <= 1440 ? 12000 : 16000;
        return software ? Math.Min(k, 4000) : k;
    }

    /// <summary>v6.52: pelo processador, no máximo 30 quadros/s e 4 Mbps (a imagem também é reduzida para até 1280 de largura).</summary>
    static void UseCpuLimits(Session s)
    {
        s.Fps = Math.Min(s.Fps, 30); s.Kbps = Math.Min(s.Kbps, 4000); s.Fps0 = Math.Min(s.Fps0 > 0 ? s.Fps0 : s.Fps, 30);
        s.Gov = null;   // v6.54: degraus do processador
        LogLine($"Pelo processador: {s.Fps} quadros/s, até {s.Kbps / 1000} Mbps.");
    }

    /// <summary>Reabre o Desktop Duplication (a cada 1 s enquanto o Windows bloquear, por até 1 minuto).</summary>
    static bool ReopenCapture(GpuCapture cap, ManualResetEventSlim quit)
    {
        for (int i = 0; i < 60; i++)
        {
            try { cap.OpenDuplication(); return true; }
            catch (Exception ex) when (GpuCapture.IsAccessLost(ex) || GpuCapture.IsAccessDenied(ex))
            {
                if (i == 0) Warn("O Windows bloqueou a captura por enquanto (tela de permissão ou de administrador aberta?) — tentando de novo a cada 1 s…");
            }
            if (quit.Wait(i == 0 ? 200 : 1000)) return false;
        }
        Warn("A captura ficou bloqueada pelo Windows por mais de 1 minuto.");
        return false;
    }

    /// <summary>A thread de captura espera o laço principal ligar o codificador e publicar antes de mandar quadros.</summary>
    static bool WaitPublished(Session s, MfH264Encoder mf, ManualResetEventSlim quit)
    {
        while (!s.Published || !ReferenceEquals(s.Mf, mf)) { if (quit.Wait(20)) return false; }
        return true;
    }
}
