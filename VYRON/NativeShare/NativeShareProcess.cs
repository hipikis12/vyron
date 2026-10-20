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
///
/// Conversa com o VYRON pela entrada/saída padrão, uma linha JSON por mensagem:
///   entrada: {"url","token","ffi","ffmpeg","encoder","monitor","fps","kbps"} e depois "stop"
///   saída:   {"t":"state"|"stats"|"log"|"warn"|"error"|"done", ...}
/// Nenhuma chave/segredo vai para o registro.
/// </summary>
internal static class NativeShareProcess
{
    static readonly object OutGate = new();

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
        new Encoder("mf", "Codificador do Windows — segue a rede (etapa 2)", Array.Empty<string>()),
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
            "-vf", "hwdownload,format=bgra,format=yuv420p",
            "-c:v", "libx264", "-preset", "veryfast", "-tune", "zerolatency", "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps / 2) + "k",
            "-bf", "0", "-g", gop.ToString(), "-profile:v", "high",
        }),
    };

    public static List<string> FfmpegArgs(string encoderId, int monitor, int fps, int kbps)
    {
        var input = new List<string> { "-hide_banner", "-nostdin", "-f", "lavfi", "-i", $"ddagrab=output_idx={Math.Max(0, monitor)}:framerate={fps}:draw_mouse=1" };
        if (encoderId == "mf")
        {
            // etapa 2: o FFmpeg só captura; sai a imagem crua NV12 (largura/altura pares) e o tamanho aparece no registro dele
            var a = new List<string> { "-loglevel", "info", "-nostats" };
            a.AddRange(input);
            a.AddRange(new[] { "-vf", "hwdownload,format=bgra,crop=trunc(iw/2)*2:trunc(ih/2)*2,format=nv12", "-f", "rawvideo", "-pix_fmt", "nv12", "pipe:1" });
            return a;
        }
        int gop = Math.Max(10, fps);   // 1 s entre quadros-chave (quem entra vê a tela em até ~1 s)
        var enc = Encoders(kbps, gop).FirstOrDefault(e => e.Id == encoderId && e.Args.Length > 0) ?? Encoders(kbps, gop)[1];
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
        "mf" => "codificador do Windows", "nvenc" => "NVIDIA", "amf" => "AMD direto", "amf-copy" => "AMD com cópia", "x264" => "processador", _ => enc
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
        public TimeSpan LastStats, LastKeyAt, LastKeyWarn, LastForcedKey = TimeSpan.FromSeconds(-10), LastRateSet = TimeSpan.FromSeconds(-10);
        public int EncoderBitrate;     // o que o codificador do Windows está usando agora (bits/s)
        public string Enc = "";
        public MfH264Encoder? Mf;

        /// <summary>Um quadro inteiro pronto para a sala. Devolve o que o LiveKit pediu.</summary>
        public NativeScreenPublisher.Feedback Push(H264Stream.AccessUnit raw, int width, int height)
        {
            var au = ParamSets.Fix(raw);   // v6.45: SPS/PPS antes de toda imagem completa
            lock (Gate)
            {
                if (Pub.Push(au.Data, au.Key, (long)(Clock.Elapsed.TotalMilliseconds * 1000), width, height))
                {
                    Frames++; FramesWin++; BytesWin += au.Data.Length;
                    if (au.Key) { Keys++; LastKeyAt = Clock.Elapsed; }
                }
                else Rejected++;
                var fb = Pub.TakeFeedback();
                if (fb.KeyframeRequested) KeyReq++;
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
            lock (Gate)
            {
                Send(new
                {
                    t = "stats", width = Width, height = Height, fps = Math.Round(FramesWin / secs, 1), mbps = Math.Round(BytesWin * 8 / secs / 1e6, 2),
                    frames = Frames, rejected = Rejected, keys = Keys, keyReq = KeyReq,
                    targetMbps = TargetBps is ulong t ? Math.Round(t / 1e6, 2) : (double?)null, targetFps = TargetFps,
                    encMbps = Mf != null ? Math.Round(EncoderBitrate / 1e6, 2) : (double?)null, dropped = Mf != null ? Mf.Dropped : (long?)null,
                    cpuFfmpeg = Math.Round(ffCpu, 1), cpuSelf = Math.Round(myCpu, 1), encoder = Enc
                });
                FramesWin = 0; BytesWin = 0;
                // v6.45: alguém pede imagem completa e não sai nenhuma há > 3 s → quem assiste pode estar com tela preta
                if (KeyReq > KeyReqAtLastStats && Published && now - LastKeyAt > TimeSpan.FromSeconds(3) && now - LastKeyWarn > TimeSpan.FromSeconds(10))
                {
                    LastKeyWarn = now;
                    Warn($"Sem imagem completa há {(int)(now - LastKeyAt).TotalSeconds} s e quem assiste está pedindo — pode estar vendo tela preta.");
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
        int monitor = (int?)cfg["monitor"] ?? 0, fps = Math.Clamp((int?)cfg["fps"] ?? 60, 15, 60), kbps = Math.Clamp((int?)cfg["kbps"] ?? 8000, 1000, 50000);
        if (!File.Exists(ffiPath)) throw new FileNotFoundException("livekit_ffi.dll não encontrado.");
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException("ffmpeg.exe não encontrado.");

        using var stop = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            try { string? l; while ((l = Console.In.ReadLine()) != null) if (l.Trim() == "stop") break; } catch { }
            stop.Cancel();   // "stop" ou o VYRON fechou
        });

        State("Abrindo o LiveKit nativo…");
        var ffi = LiveKitFfi.Load(ffiPath);
        ffi.Panic += m => { Send(new { t = "error", text = "LiveKit: " + m }); stop.Cancel(); };
        using var pub = new NativeScreenPublisher(ffi);
        pub.Disconnected += why => { Send(new { t = "error", text = "A sala desconectou (" + why + ")." }); stop.Cancel(); };
        State("Conectando na sala…");
        await pub.ConnectAsync(url, token);

        var s = new Session { Pub = pub, Fps = fps, Kbps = kbps, Enc = encoder };
        var me = Process.GetCurrentProcess();
        TimeSpan myCpu0 = me.TotalProcessorTime;
        var tried = new HashSet<string> { encoder };
        int zeroRuns = 0, exitCode = 0;
        var restarts = new Queue<TimeSpan>();
        string lastTail = "";

        try
        {
            while (!stop.IsCancellationRequested)
            {
                State("Abrindo a captura e o codificador…");
                var args = FfmpegArgs(s.Enc, monitor, fps, kbps);
                LogLine("ffmpeg " + string.Join(' ', args));
                var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false, CreateNoWindow = true };
                foreach (var x in args) psi.ArgumentList.Add(x);
                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("O FFmpeg não abriu.");
                var errTail = new Queue<string>();
                var rawSize = new TaskCompletionSource<(int W, int H)>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool raw = s.Enc == "mf";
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
                    var next = s.Enc switch { "mf" => "nvenc", "nvenc" => "amf", "amf" => "amf-copy", _ => null };
                    if (next != null && tried.Add(next))
                    {
                        Warn($"{Label(s.Enc)} não funcionou neste PC — tentando {Label(next)}.");
                        s.Enc = next;
                        continue;
                    }
                    Send(new { t = "error", text = "O FFmpeg não entregou imagem.\n" + lastTail });
                    exitCode = 3; break;
                }
                zeroRuns = 0;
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
        if (s.Mf == null)
        {
            State("Abrindo o codificador do Windows (placa de vídeo)…");
            int start = s.EncoderBitrate > 0 ? s.EncoderBitrate : s.Kbps * 1000;
            var mf = new MfH264Encoder(w, h, s.Fps, start, hardware: true);
            var err = mf.WaitReady(TimeSpan.FromSeconds(15));
            if (err != null) { mf.Dispose(); LogLine("Codificador do Windows: " + err); return 0; }
            s.Mf = mf; s.EncoderBitrate = start;
            LogLine($"Codificador do Windows: {mf.Encoder?.Name} ({(mf.Encoder?.Hardware == true ? "placa de vídeo" : "software")}, {(mf.Encoder?.Async == true ? "assíncrono" : "síncrono")})");
            if (mf.SequenceHeader != null) s.ParamSets.Fix(new H264Stream.AccessUnit(mf.SequenceHeader, false));   // guarda o SPS/PPS do formato
            mf.Failed += e => { Warn("O codificador do Windows parou: " + e); if (ReferenceEquals(s.Mf, mf)) s.Mf = null; try { proc.Kill(true); } catch { } };
            mf.Output += (data, _) => OnEncoded(s, data);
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

        var stdout = proc.StandardOutput.BaseStream;
        int frameBytes = s.Mf.FrameBytes;
        long framesThisRun = 0;
        long framesBefore = Interlocked.Read(ref s.Frames);
        var mfNow = s.Mf;
        var buf = mfNow.Rent();
        int filled = 0;
        var startedAt = s.Clock.Elapsed;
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
            if (proc.HasExited && readTask == null) break;
        }
        return Math.Max(framesThisRun, Interlocked.Read(ref s.Frames) - framesBefore);
    }

    /// <summary>Saída do codificador do Windows (thread dele): manda para a sala e aplica o que o LiveKit pediu.</summary>
    static void OnEncoded(Session s, byte[] data)
    {
        bool key = false;
        foreach (var (_, p, _) in H264Stream.Nals(data)) if ((data[p] & 0x1F) == 5) { key = true; break; }
        if (!s.Published) return;
        var fb = s.Push(new H264Stream.AccessUnit(data, key), s.Width, s.Height);
        var mf = s.Mf;
        if (mf == null) return;
        var now = s.Clock.Elapsed;
        if (fb.KeyframeRequested && now - s.LastForcedKey > TimeSpan.FromMilliseconds(500)) { s.LastForcedKey = now; mf.ForceKeyframe(); }
        if (s.TargetBps is ulong target)
        {
            int want = (int)Math.Clamp((long)(target * 0.95), 300_000, (long)s.Kbps * 1000);   // um pouco abaixo do que a rede aguenta
            int cur = s.EncoderBitrate;
            bool bigDrop = want < cur * 0.8;
            if (Math.Abs(want - cur) > cur * 0.05 && (bigDrop || now - s.LastRateSet > TimeSpan.FromSeconds(1)))
            {
                s.LastRateSet = now; s.EncoderBitrate = want; mf.SetBitrate(want);
            }
        }
    }
}
