using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — Processo separado da tela nativa ("VYRON.exe --native-share"). Fica fora do VYRON principal de propósito:
/// se o código nativo (LiveKit, codificador da placa) travar ou fechar, o VYRON e a voz continuam.
///
/// Laboratório, etapa 1: o FFmpeg captura o monitor pela própria placa (ddagrab/Desktop Duplication) e codifica em H.264
/// pela placa (NVIDIA NVENC ou AMD AMF), sem a imagem passar pelo processador; daqui os quadros vão já codificados para
/// a sala no LiveKit (participante "…·tela"). Mede tudo e manda para o VYRON a cada segundo.
/// Limites conhecidos desta etapa (resolvidos na etapa 2, com o codificador dentro do app): o FFmpeg não troca a taxa nem
/// força quadro-chave no meio — por isso o intervalo entre quadros-chave é curto (1 s) e a taxa pedida pelo LiveKit é só
/// mostrada. Nenhuma chave/segredo vai para o registro.
///
/// Conversa com o VYRON pela entrada/saída padrão, uma linha JSON por mensagem:
///   entrada: {"url","token","ffi","ffmpeg","encoder","monitor","fps","kbps"} e depois "stop"
///   saída:   {"t":"state"|"stats"|"log"|"error"|"done", ...}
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

    public sealed record Encoder(string Id, string Label, string[] Args);

    /// <summary>Codificadores do laboratório. "direto" = a imagem não sai da placa de vídeo.</summary>
    public static IReadOnlyList<Encoder> Encoders(int kbps, int gop) => new[]
    {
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
        int gop = Math.Max(10, fps);   // 1 s entre quadros-chave (quem entra vê a tela em até ~1 s)
        var enc = Encoders(kbps, gop).FirstOrDefault(e => e.Id == encoderId) ?? Encoders(kbps, gop)[0];
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostdin", "-f", "lavfi", "-i", $"ddagrab=output_idx={Math.Max(0, monitor)}:framerate={fps}:draw_mouse=1" };
        a.AddRange(enc.Args);
        a.AddRange(new[] { "-bsf:v", "dump_extra=freq=keyframe", "-flush_packets", "1", "-f", "h264", "pipe:1" });
        return a;
    }

    public static int Run()
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        try { return RunAsync().GetAwaiter().GetResult(); }
        catch (Exception ex) { Send(new { t = "error", text = ex.Message }); return 1; }
        finally { Send(new { t = "done" }); }
    }

    static async Task<int> RunAsync()
    {
        var first = Console.In.ReadLine();
        if (string.IsNullOrWhiteSpace(first)) return 2;
        var cfg = JsonNode.Parse(first)!;
        string url = (string?)cfg["url"] ?? "", token = (string?)cfg["token"] ?? "", ffiPath = (string?)cfg["ffi"] ?? "", ffmpeg = (string?)cfg["ffmpeg"] ?? "";
        string encoder = (string?)cfg["encoder"] ?? "nvenc";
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

        var clock = Stopwatch.StartNew();
        var buf = new byte[1 << 18];
        var me = Process.GetCurrentProcess();
        var paramSets = new H264Stream.ParameterSets();
        bool published = false;
        long frames = 0, rejected = 0, keys = 0, keyReq = 0, framesWin = 0, bytesWin = 0, keyReqAtLastStats = 0;
        ulong? targetBps = null; double? targetFps = null;
        int width = 0, height = 0;
        var lastStats = clock.Elapsed; var lastKeyAt = clock.Elapsed; var lastKeyWarn = TimeSpan.Zero;
        TimeSpan myCpu0 = me.TotalProcessorTime;
        string enc = encoder;
        var tried = new HashSet<string> { encoder };
        int zeroRuns = 0;
        var restarts = new Queue<TimeSpan>();
        string lastTail = "";
        int exitCode = 0;

        try
        {
            while (!stop.IsCancellationRequested)
            {
                // ── abre (ou reabre) a captura e o codificador ──
                State("Abrindo a captura e o codificador…");
                var args = FfmpegArgs(enc, monitor, fps, kbps);
                LogLine("ffmpeg " + string.Join(' ', args));
                var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false, CreateNoWindow = true };
                foreach (var x in args) psi.ArgumentList.Add(x);
                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("O FFmpeg não abriu.");
                var errTail = new Queue<string>();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        string? l;
                        while ((l = await proc.StandardError.ReadLineAsync()) != null)
                        {
                            lock (errTail) { errTail.Enqueue(l); while (errTail.Count > 20) errTail.Dequeue(); }
                            LogLine("ffmpeg: " + l);
                        }
                    }
                    catch { }
                });
                var h264 = new H264Stream();
                var stdout = proc.StandardOutput.BaseStream;
                bool waitKey = true;
                long framesThisRun = 0;
                TimeSpan ffCpu0 = TimeSpan.Zero;
                Task<int>? readTask = null;
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        readTask ??= stdout.ReadAsync(buf, 0, buf.Length);
                        var done = await Task.WhenAny(readTask, Task.Delay(1000, CancellationToken.None));
                        if (done == readTask)
                        {
                            int n = await readTask; readTask = null;
                            if (n <= 0) break;   // o FFmpeg terminou
                            foreach (var raw in h264.Feed(buf.AsSpan(0, n)))
                            {
                                var au = paramSets.Fix(raw);   // v6.45: SPS/PPS antes de toda imagem completa (o AMF só manda no começo)
                                if (!published)
                                {
                                    if (!au.Key || H264Stream.SizeOf(au.Data) is not { } size) continue;
                                    (width, height) = size;
                                    State($"Publicando {width}×{height}…");
                                    await pub.PublishAsync(width, height, (ulong)kbps * 1000, fps);
                                    published = true;
                                }
                                if (waitKey)
                                {
                                    if (!au.Key) continue;
                                    waitKey = false;
                                    if (H264Stream.SizeOf(au.Data) is { } sz && sz != (width, height)) { LogLine($"A resolução mudou: {width}×{height} → {sz.Width}×{sz.Height}"); (width, height) = sz; }
                                    State($"Ao vivo: {width}×{height} {fps} fps ({Label(enc)})");
                                }
                                if (pub.Push(au.Data, au.Key, (long)(clock.Elapsed.TotalMilliseconds * 1000), width, height))
                                {
                                    frames++; framesThisRun++; framesWin++; bytesWin += au.Data.Length;
                                    if (au.Key) { keys++; lastKeyAt = clock.Elapsed; }
                                }
                                else rejected++;
                                var fb = pub.TakeFeedback();
                                if (fb.KeyframeRequested) keyReq++;
                                if (fb.TargetBps is ulong tb) { targetBps = tb; targetFps = fb.TargetFps; }
                            }
                        }
                        var now = clock.Elapsed;
                        if (now - lastStats >= TimeSpan.FromSeconds(1))
                        {
                            double secs = (now - lastStats).TotalSeconds; lastStats = now;
                            double ffCpu = 0, myCpu = 0;
                            try { proc.Refresh(); var c = proc.TotalProcessorTime; ffCpu = (c - ffCpu0).TotalSeconds / secs / Environment.ProcessorCount * 100; ffCpu0 = c; } catch { }
                            try { me.Refresh(); var c = me.TotalProcessorTime; myCpu = (c - myCpu0).TotalSeconds / secs / Environment.ProcessorCount * 100; myCpu0 = c; } catch { }
                            Send(new
                            {
                                t = "stats", width, height, fps = Math.Round(framesWin / secs, 1), mbps = Math.Round(bytesWin * 8 / secs / 1e6, 2),
                                frames, rejected, keys, keyReq, targetMbps = targetBps is ulong t ? Math.Round(t / 1e6, 2) : (double?)null, targetFps,
                                cpuFfmpeg = Math.Round(ffCpu, 1), cpuSelf = Math.Round(myCpu, 1), encoder = enc
                            });
                            framesWin = 0; bytesWin = 0;
                            // v6.45: alguém pede imagem completa e o codificador não manda há > 3 s → quem assiste pode estar com tela preta
                            if (keyReq > keyReqAtLastStats && published && now - lastKeyAt > TimeSpan.FromSeconds(3) && now - lastKeyWarn > TimeSpan.FromSeconds(10))
                            {
                                lastKeyWarn = now;
                                Send(new { t = "warn", text = $"Sem imagem completa há {(int)(now - lastKeyAt).TotalSeconds} s e quem assiste está pedindo — pode estar vendo tela preta." });
                            }
                            keyReqAtLastStats = keyReq;
                        }
                        if (proc.HasExited && readTask == null) break;
                    }
                }
                finally { try { if (!proc.HasExited) proc.Kill(true); } catch { } }
                lock (errTail) lastTail = string.Join("\n", errTail);
                if (stop.IsCancellationRequested) break;

                if (framesThisRun == 0)
                {
                    if (frames > 0)
                    {
                        // v6.46: já estava transmitindo e o Windows ainda não devolveu a captura ("Desktop duplication access denied":
                        // tela de permissão/administrador aberta, jogo trocando de modo) → tenta de novo a cada 1 s por até 1 minuto
                        if (++zeroRuns <= 60)
                        {
                            if (zeroRuns == 1) Send(new { t = "warn", text = "O Windows bloqueou a captura por enquanto (tela de permissão ou de administrador aberta?) — tentando de novo a cada 1 s…" });
                            await Task.Delay(1000);
                            continue;
                        }
                        Send(new { t = "error", text = "A captura ficou bloqueada pelo Windows por mais de 1 minuto — parei.\n" + lastTail });
                        exitCode = 3; break;
                    }
                    // v6.45/v6.46: o codificador escolhido não funcionou neste PC → tenta o próximo (NVIDIA → AMD direto → AMD com cópia)
                    var next = enc switch { "nvenc" => "amf", "amf" => "amf-copy", _ => null };
                    if (next != null && tried.Add(next))
                    {
                        Send(new { t = "warn", text = $"{Label(enc)} não funcionou neste PC — tentando {Label(next)}." });
                        enc = next;
                        continue;
                    }
                    Send(new { t = "error", text = "O FFmpeg não entregou imagem.\n" + lastTail });
                    exitCode = 3; break;
                }
                zeroRuns = 0;
                // v6.45: a captura caiu (o Windows tira a imagem do programa: janela de administrador, jogo em tela cheia
                // exclusiva, mudança de resolução...) → reabre sozinho (v6.46: até 10 vezes por minuto — trocar de janela num jogo derruba várias vezes)
                var t0 = clock.Elapsed;
                while (restarts.Count > 0 && t0 - restarts.Peek() > TimeSpan.FromMinutes(1)) restarts.Dequeue();
                if (restarts.Count >= 10) { Send(new { t = "error", text = "A captura caiu 10 vezes em 1 minuto — parei.\n" + lastTail }); exitCode = 3; break; }
                restarts.Enqueue(t0);
                Send(new { t = "warn", text = "A captura foi interrompida pelo Windows — reabrindo…" });
                await Task.Delay(700);
            }
        }
        finally
        {
            State("Encerrando…");
            await pub.DisconnectAsync();
        }
        return exitCode;
    }

    static string Label(string enc) => enc switch { "nvenc" => "NVIDIA", "amf" => "AMD direto", "amf-copy" => "AMD com cópia", "x264" => "processador", _ => enc };
}
