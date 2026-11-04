// v6.44 — Teste da ponte da tela nativa (rodado no GitHub Actions, Windows, sem placa de vídeo):
//   1) o leitor de H.264 corta o arquivo de teste nos quadros certos, em pedaços de qualquer tamanho;
//   2) com o livekit_ffi.dll e um livekit-server --dev: "u2_teste.tela" publica o H.264 já codificado
//      (NativeScreenPublisher, o mesmo código do app) e "u1_assiste" precisa receber e decodificar os quadros.
// Uso: nativecheck <livekit_ffi.dll> <ws://127.0.0.1:7880> <teste.h264>
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveKit.Proto;
using Vyron.NativeShare;
using Vyron;   // v7.17: PcTier

int fails = 0;
void Check(string label, bool ok) { Console.WriteLine((ok ? "OK    " : "FALHA ") + label); if (!ok) { fails++; Console.WriteLine("::error::" + label); } }
AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.WriteLine("::error::exceção: " + e.ExceptionObject);
TaskScheduler.UnobservedTaskException += (_, e) => Console.WriteLine("::warning::tarefa: " + e.Exception.Message);

string dll = args[0], url = args[1], file = args[2];
bool onlyMf = args.Length > 3 && args[3] == "mf";   // v6.47: o teste do codificador do Windows roda antes, num processo separado
var data = File.ReadAllBytes(file);

// ── 1) leitor de H.264 ───────────────────────────────────────
var rnd = new Random(7);
for (int trial = 0; trial < 5; trial++)
{
    var s = new H264Stream(); var aus = new List<H264Stream.AccessUnit>();
    for (int i = 0; i < data.Length;)
    {
        int n = Math.Min(data.Length - i, trial == 0 ? 1 : rnd.Next(1, 70000));
        aus.AddRange(s.Feed(data.AsSpan(i, n))); i += n;
    }
    aus.AddRange(s.Flush());
    Check($"H.264 em pedaços (tentativa {trial + 1}): 180 quadros, 6 quadros-chave, nada perdido",
        aus.Count == 180 && aus.Count(a => a.Key) == 6 && aus.Sum(a => (long)a.Data.Length) == data.Length);
    if (trial == 0) Check("tamanho lido do SPS = 640×360", H264Stream.SizeOf(aus[0].Data) == (640, 360));
}
// v6.45: imagens completas sem SPS/PPS (como o AMF manda) ganham SPS/PPS de novo — senão quem entra depois não começa
{
    var s0 = new H264Stream(); var all = s0.Feed(data); all.AddRange(s0.Flush());
    var fixer = new H264Stream.ParameterSets();
    int keysSeen = 0, keysOk = 0;
    foreach (var au in all)
    {
        var d = au.Data;
        if (au.Key && keysSeen++ > 0)
        {   // tira SPS (7) e PPS (8) das imagens completas depois da primeira
            var keep = new List<byte>();
            foreach (var (s1, p1, e1) in H264Stream.Nals(d)) { int t = d[p1] & 0x1F; if (t != 7 && t != 8) keep.AddRange(d.AsSpan(s1, e1 - s1).ToArray()); }
            d = keep.ToArray();
            if (H264Stream.SizeOf(d) != null) { Check("o teste tirou o SPS", false); break; }
        }
        var fixedAu = fixer.Fix(new H264Stream.AccessUnit(d, au.Key));
        if (au.Key && H264Stream.SizeOf(fixedAu.Data) == (640, 360)) keysOk++;
    }
    Check($"SPS/PPS repostos em todas as imagens completas ({keysOk}/{keysSeen})", keysSeen == 6 && keysOk == 6);
}
var whole = new H264Stream();
var frames = whole.Feed(data); frames.AddRange(whole.Flush());

// ── 1a) v6.54: qualidade automática (só a lógica, com relógio simulado)
{
    var g = new QualityGovernor(QualityGovernor.GpuLadder, 60);
    int? Tick(int sec, bool bad) => g.Tick(TimeSpan.FromSeconds(sec), bad ? 40 : 60, 60, bad ? 10 : 0, false);
    int t = 0, changes = 0;
    for (; t < 20; t++) if (Tick(t, false) != null) changes++;
    Check("qualidade: PC folgado fica em 60 quadros/s", changes == 0 && g.Fps == 60);
    int? r = null; for (int i = 0; i < 3; i++) r = Tick(t++, true);
    Check("qualidade: 3 segundos ruins → desce para 45", r == 45 && g.Fps == 45);
    for (int i = 0; i < 60; i++) Tick(t++, true);
    Check("qualidade: continua ruim → desce até 15 e para", g.Fps == 15);
    var g2 = new QualityGovernor(QualityGovernor.GpuLadder, 60);
    int t2 = 0; for (int i = 0; i < 3; i++) g2.Tick(TimeSpan.FromSeconds(t2++), 30, 60, 10, false);
    int? up = null; int upAt = -1;
    for (int i = 0; i < 200 && up == null; i++) { up = g2.Tick(TimeSpan.FromSeconds(t2), 45, 45, 0, false); if (up != null) upAt = t2; t2++; }
    Check($"qualidade: depois de folga sobe de novo para 60 (em {upAt} s)", up == 60 && upAt >= 60);
    var g3 = new QualityGovernor(QualityGovernor.GpuLadder, 30);
    Check("qualidade: escolheu 30 → começa e nunca passa de 30", g3.Fps == 30 && g3.TopFps == 30);
    var g4 = new QualityGovernor(QualityGovernor.GpuLadder, 60); int t4 = 0, flips = 0;
    for (int i = 0; i < 600; i++) { bool bad = i % 7 < 3; if (g4.Tick(TimeSpan.FromSeconds(t4++), bad ? 40 : 60, 60, bad ? 10 : 0, false) != null) flips++; }
    Check($"qualidade: não fica subindo e descendo à toa ({flips} trocas em 10 min)", flips <= 6);
    Console.WriteLine($"::notice::qualidade automática: ok (taxa em 30 quadros/s = {g.KbpsFor(8000, 30)} kbps de 8000)");
    // v7.17: no ritmo mais leve e ainda ruim → pede resolução menor; internet de quem assiste (storm) não conta
    var g5 = new QualityGovernor(QualityGovernor.GpuLadder, 60); int t5 = 0;
    for (int i = 0; i < 40 && g5.Fps > 15; i++) g5.Tick(TimeSpan.FromSeconds(t5++), 5, 10, 10, false);
    bool early = g5.WantsSmaller;
    for (int i = 0; i < 16; i++) g5.Tick(TimeSpan.FromSeconds(t5++), 5, 10, 10, false);
    Check($"qualidade: em 15 quadros/s e ainda travando → pede resolução menor", g5.Fps == 15 && g5.WantsSmaller && !early);
    var g6 = new QualityGovernor(QualityGovernor.GpuLadder, 60); int t6 = 0;
    for (int i = 0; i < 80; i++) g6.Tick(TimeSpan.FromSeconds(t6++), 60, 60, 0, true);
    Check("qualidade: só a internet de quem assiste ruim não diminui a resolução", !g6.WantsSmaller);
    // v7.17: PC fraco começa leve (mesmos critérios da web)
    var weak = PcTier.Classify(4, 8, true, 128, 0x8086);
    var noenc = PcTier.Classify(2, 4, false, 0, 0);
    var strong = PcTier.Classify(12, 32, true, 8192, 0x10DE);
    var mid = PcTier.Classify(8, 16, true, 128, 0x8086);
    Check($"PC: Intel integrada, 4 núcleos → 720p 30 sem camada extra ({weak.Level} {weak.MaxHeight}p{weak.Fps})", weak.Level == PcTier.Level.Fraco && weak.MaxHeight == 720 && weak.Fps == 30 && !weak.LowLayer);
    Check($"PC: sem codificador, 2 núcleos → 540p 20 ({noenc.Level})", noenc.Level == PcTier.Level.MuitoFraco && noenc.MaxHeight == 540 && noenc.Fps == 20);
    Check($"PC: placa dedicada, 12 núcleos → limite do plano ({strong.Level})", strong.Level == PcTier.Level.Forte && strong.MaxHeight == 0 && strong.Fps == 60);
    Check($"PC: integrada com 8 núcleos → 1080p60 ({mid.Level})", mid.Level == PcTier.Level.Medio && mid.MaxHeight == 1080);
}

// ── 1b) v6.47: codificador H.264 do Windows (Media Foundation) — no GitHub não há placa: usa o do Windows por software
//        (o mesmo código, no modo síncrono). Se o Windows do teste não tiver Media Foundation, só avisa.
var mfFrames = new List<H264Stream.AccessUnit>();
if (onlyMf) MfH264Encoder.Trace = step => Console.WriteLine("MF: " + step);
bool firstMfOut = true;
try
{
    using var enc = new MfH264Encoder(640, 360, 30, 1_500_000, hardware: false);
    var err = enc.WaitReady(TimeSpan.FromSeconds(20));
    if (err != null) Console.WriteLine("::notice::Media Foundation indisponível neste Windows do GitHub — teste do codificador pulado: " + err);
    else
    {
        Console.WriteLine($"::notice::codificador do Windows: {enc.Encoder?.Name} (placa: {enc.Encoder?.Hardware}, assíncrono: {enc.Encoder?.Async})");
        Console.WriteLine("::notice::MF: taxa aceita (lida de volta): " + enc.RateInfo);
        var outs = new List<byte[]>();
        enc.Output += (d, _) => { lock (outs) { outs.Add(d); if (firstMfOut) { firstMfOut = false; Console.WriteLine($"::notice::MF: 1º quadro ({d.Length} bytes)"); } } };
        enc.Failed += e => Console.WriteLine("::error::MF parou: " + e);
        var fixer2 = new H264Stream.ParameterSets();
        if (enc.SequenceHeader != null) fixer2.Fix(new H264Stream.AccessUnit(enc.SequenceHeader, false));
        int forcedAt = -1, keyAfterForce = -1;
        for (int i = 0; i < 180; i++)
        {
            var f = enc.Rent();
            int w = 640, h = 360;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) f[y * w + x] = (byte)((x + y + i * 4) & 0xFF);   // Y: faixas que andam
            for (int k = w * h; k < f.Length; k += 2) { f[k] = (byte)(128 + (i % 40)); f[k + 1] = 128; }        // UV
            if (i == 60) enc.SetBitrate(600_000);
            if (i == 90) { enc.ForceKeyframe(); lock (outs) forcedAt = outs.Count; }
            enc.Encode(f, i * 333_333L);
            if (i == 0) Console.WriteLine("::notice::MF: 1º quadro entregue ao codificador");
            var until = DateTime.UtcNow.AddMilliseconds(500);
            while (DateTime.UtcNow < until) { lock (outs) if (outs.Count >= i - 3) break; Thread.Sleep(2); }   // sem descartar quadros
        }
        var end = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < end) { lock (outs) if (outs.Count >= 176) break; Thread.Sleep(10); }
        List<byte[]> all2; lock (outs) all2 = outs.ToList();
        int idr = 0;
        for (int i = 0; i < all2.Count; i++)
        {
            bool key = H264Stream.Nals(all2[i]).Any(n => (all2[i][n.P] & 0x1F) == 5);
            if (key) { idr++; if (forcedAt >= 0 && i >= forcedAt && keyAfterForce < 0) keyAfterForce = i - forcedAt; }
            mfFrames.Add(fixer2.Fix(new H264Stream.AccessUnit(all2[i], key)));
        }
        if (onlyMf)
        {
            // amostra do vídeo para conferir fora do GitHub: 3 primeiros quadros e a imagem completa pedida (+2)
            var pick = new List<int> { 0, 1, 2 };
            if (forcedAt >= 0) for (int q = forcedAt; q < Math.Min(all2.Count, forcedAt + 6); q++) pick.Add(q);
            foreach (var q in pick.Distinct().Where(q => q < all2.Count))
            {
                var b64 = Convert.ToBase64String(all2[q]);
                for (int part = 0; part * 3800 < b64.Length; part++)   // o GitHub corta anotações em 4096 caracteres
                    Console.WriteLine($"::notice title=MF quadro {q} parte {part}::" + b64.Substring(part * 3800, Math.Min(3800, b64.Length - part * 3800)));
            }
        }
        Console.WriteLine($"::notice::codificador do Windows: {all2.Count} quadros, {idr} imagens completas, pulados {enc.Dropped}, taxa agora {enc.AppliedBitrate} bps, imagem completa pedida chegou em {keyAfterForce} quadro(s)");
        Check("codificador do Windows entregou ≥ 170 quadros", all2.Count >= 170);
        Check("o 1º quadro é imagem completa com SPS de 640×360", mfFrames.Count > 0 && mfFrames[0].Key && H264Stream.SizeOf(mfFrames[0].Data) == (640, 360));
        Check("trocou a taxa no meio (600 kbps)", enc.AppliedBitrate == 600_000);
        Check("imagem completa pedida saiu em até 5 quadros", keyAfterForce is >= 0 and <= 5);
    }
}
catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Console.WriteLine("::notice::Media Foundation não existe neste Windows do GitHub — teste do codificador pulado (" + ex.Message + ")"); }
// ── 1c) v6.48: captura direto na placa. O Windows do GitHub não tem placa de vídeo nem tela de verdade: só informa
//        até onde chegou (placa Direct3D, Desktop Duplication, codificador com textura). Não reprova o teste.
if (onlyMf)
{
    GpuCapture.Trace = step => Console.WriteLine("GPU: " + step);
    try
    {
        using var cap = new GpuCapture(0);
        Console.WriteLine($"::notice::direto na placa: {cap.AdapterName} (0x{cap.VendorId:X4}), Desktop Duplication {cap.Width}×{cap.Height}");
        int got = 0;
        for (int i = 0; i < 10; i++) { var t = cap.NextFrame(50); if (t != IntPtr.Zero) { got++; GpuCapture.Release(t); } }
        Console.WriteLine($"::notice::direto na placa: {got} texturas NV12 convertidas ({cap.NewFrames} imagens novas)");
        using var genc = new MfH264Encoder(cap.Width, cap.Height, 30, 2_000_000, hardware: false, d3dDevice: cap.Device);
        var gerr = genc.WaitReady(TimeSpan.FromSeconds(20));
        if (gerr != null) Console.WriteLine("::notice::direto na placa: o codificador por software não aceita textura (esperado sem placa): " + gerr);
        else
        {
            int outs = 0; genc.Output += (_, _) => Interlocked.Increment(ref outs);
            for (int i = 0; i < 30; i++) { genc.EncodeTexture(cap.NextFrame(30), i * 333_333L); Thread.Sleep(30); }
            Thread.Sleep(1500);
            Console.WriteLine($"::notice::direto na placa: codificador {genc.Encoder?.Name} entregou {outs} quadros de 30 texturas");
        }
    }
    catch (Exception ex) { Console.WriteLine("::notice::direto na placa indisponível no GitHub (sem placa/tela): " + ex.GetType().Name + ": " + ex.Message); }
}
if (onlyMf) { Console.WriteLine(fails == 0 ? "MF OK" : "MF FALHOU"); return fails == 0 ? 0 : 1; }
bool mfOk = mfFrames.Count >= 170;

// ── 2) LiveKit de verdade ─────────────────────────────────────
var ffi = LiveKitFfi.Load(dll, captureLogs: true);
string? panic = null;
ffi.Panic += m => { panic = m; Console.WriteLine("::error::livekit_ffi: " + m); };
ffi.Log += (lvl, msg) => { if (lvl is "LogError" or "LogWarn") Console.WriteLine("::warning::ffi " + lvl + ": " + msg); };
try
{
string room = "teste-" + Environment.TickCount64;

// quem assiste (direto no protocolo)
ulong subRoom = 0; var subscribed = new TaskCompletionSource<OwnedTrack>(TaskCreationOptions.RunContinuationsAsynchronously);
string? fromIdentity = null;
ffi.RoomEvent += ev =>
{
    if (ev.RoomHandle == subRoom && ev.MessageCase == RoomEvent.MessageOneofCase.TrackSubscribed)
    { fromIdentity = ev.TrackSubscribed.ParticipantIdentity; subscribed.TrySetResult(ev.TrackSubscribed.Track); }
};
int got = 0; var sizes = new HashSet<(uint, uint)>(); ulong stream1 = 0;
ffi.VideoStreamEvent += ev =>
{
    if (ev.StreamHandle != stream1 || ev.MessageCase != VideoStreamEvent.MessageOneofCase.FrameReceived) return;
    var b = ev.FrameReceived.Buffer;
    Interlocked.Increment(ref got); lock (sizes) sizes.Add((b.Info.Width, b.Info.Height));
    ffi.Drop(b.Handle.Id);
};
{
    var (id, done) = ffi.NewAsync(TimeSpan.FromSeconds(20));
    ffi.Request(new FfiRequest { Connect = new ConnectRequest { Url = url, Token = Token("u1_assiste", room, true, true, null), RequestAsyncId = id, Options = new RoomOptions { AutoSubscribe = true } } });
    var cb = (await done).Connect;
    Check("quem assiste conectou", cb.MessageCase == ConnectCallback.MessageOneofCase.Result);
    if (cb.MessageCase != ConnectCallback.MessageOneofCase.Result) { Console.WriteLine(cb.Error); return 1; }
    subRoom = cb.Result.Room.Handle.Id;
    ffi.Request(new FfiRequest { ReadyForRoomEvent = new ReadyForRoomEventRequest { RoomHandle = subRoom } });
}

// quem transmite (o mesmo código do app)
var pub = new NativeScreenPublisher(ffi);
await pub.ConnectAsync(url, Token("u2_teste.tela", room, true, false, new[] { "screen_share" }));
Check("a tela conectou com o passe só de tela", true);
await pub.PublishAsync(640, 360, 2_000_000, 30);
Check("a tela foi publicada (H.264, pré-codificado, sem simulcast)", pub.Published);

var track = await subscribed.Task.WaitAsync(TimeSpan.FromSeconds(15));
Check("quem assiste recebeu a faixa de u2_teste.tela", fromIdentity == "u2_teste.tela");
stream1 = ffi.Request(new FfiRequest { NewVideoStream = new NewVideoStreamRequest { TrackHandle = track.Handle.Id, Type = VideoStreamType.VideoStreamNative, Format = VideoBufferType.I420, QueueSizeFrames = 0 } }).NewVideoStream.Stream.Handle.Id;

int rejected = 0, keyReq = 0, rates = 0; ulong lastRate = 0;
var clock = Stopwatch.StartNew();
for (int i = 0; i < frames.Count; i++)
{
    var au = frames[i];
    if (!pub.Push(au.Data, au.Key, (long)(clock.Elapsed.TotalMilliseconds * 1000))) rejected++;
    var fb = pub.TakeFeedback();
    if (fb.KeyframeRequested) keyReq++;
    if (fb.TargetBps is ulong t) { rates++; lastRate = t; }
    var wait = TimeSpan.FromSeconds((i + 1) / 30.0) - clock.Elapsed;
    if (wait > TimeSpan.Zero) await Task.Delay(wait);
}
await Task.Delay(1500);
Console.WriteLine($"::notice::enviados {frames.Count}, recusados {rejected}, decodificados {got} {string.Join(",", sizes)}, pedidos de quadro-chave {keyReq}, taxa alvo {lastRate} bps ({rates}x)");
Check("o LiveKit aceitou os quadros", rejected == 0);
Check("quem assiste decodificou ≥ 60 quadros", got >= 60);
Check("na resolução certa (640×360)", sizes.Count == 1 && sizes.Contains((640u, 360u)));
Check("o LiveKit mandou a taxa alvo", rates > 0 && lastRate > 0);
Check("o LiveKit pediu quadro-chave para quem entrou (o app vai atender na etapa 2)", keyReq > 0);
await pub.DisconnectAsync();

// ── 3) v6.47: o codificador do Windows AO VIVO numa sala nova, seguindo o LiveKit (EncoderFollower, o mesmo do app):
//        responde aos pedidos de imagem completa e à taxa — quem entra precisa ver o vídeo em pouco tempo.
if (mfOk)
{
    string room2 = room + "-mf";
    int got2 = 0; var sizes2 = new HashSet<(uint, uint)>(); ulong subRoom2 = 0;
    var subscribed2 = new TaskCompletionSource<OwnedTrack>(TaskCreationOptions.RunContinuationsAsynchronously);
    // v6.58: a mesma pessoa publica duas faixas de tela — a normal ("tela") e a leve ("tela-leve")
    var subscribedLow = new TaskCompletionSource<OwnedTrack>(TaskCreationOptions.RunContinuationsAsynchronously);
    ffi.RoomEvent += ev =>
    {
        if (subRoom2 == 0 || ev.RoomHandle != subRoom2 || ev.MessageCase != RoomEvent.MessageOneofCase.TrackSubscribed) return;
        if (ev.TrackSubscribed.Track.Info.Name == NativeScreenPublisher.LowName) subscribedLow.TrySetResult(ev.TrackSubscribed.Track);
        else subscribed2.TrySetResult(ev.TrackSubscribed.Track);
    };
    ulong stream2 = 0, streamLow = 0; double firstFrameAt = -1; var clock2 = Stopwatch.StartNew();
    int gotLow = 0; var sizesLow = new HashSet<(uint, uint)>();
    ffi.VideoStreamEvent += ev =>
    {
        if (streamLow != 0 && ev.StreamHandle == streamLow && ev.MessageCase == VideoStreamEvent.MessageOneofCase.FrameReceived)
        {
            Interlocked.Increment(ref gotLow); lock (sizesLow) sizesLow.Add((ev.FrameReceived.Buffer.Info.Width, ev.FrameReceived.Buffer.Info.Height));
            ffi.Drop(ev.FrameReceived.Buffer.Handle.Id); return;
        }
        if (ev.StreamHandle != stream2 || ev.MessageCase != VideoStreamEvent.MessageOneofCase.FrameReceived) return;
        var b = ev.FrameReceived.Buffer;
        if (Interlocked.Increment(ref got2) == 1) firstFrameAt = clock2.Elapsed.TotalSeconds;
        lock (sizes2) sizes2.Add((b.Info.Width, b.Info.Height));
        ffi.Drop(b.Handle.Id);
    };
    {
        var (id, done) = ffi.NewAsync(TimeSpan.FromSeconds(20));
        ffi.Request(new FfiRequest { Connect = new ConnectRequest { Url = url, Token = Token("u3_assiste", room2, true, true, null), RequestAsyncId = id, Options = new RoomOptions { AutoSubscribe = true } } });
        var cb = (await done).Connect;
        subRoom2 = cb.Result.Room.Handle.Id;
        ffi.Request(new FfiRequest { ReadyForRoomEvent = new ReadyForRoomEventRequest { RoomHandle = subRoom2 } });
    }
    var pub2 = new NativeScreenPublisher(ffi);
    await pub2.ConnectAsync(url, Token("u4_teste.tela", room2, true, false, new[] { "screen_share" }));
    await pub2.PublishAsync(640, 360, 2_000_000, 30);
    var track2 = await subscribed2.Task.WaitAsync(TimeSpan.FromSeconds(15));
    stream2 = ffi.Request(new FfiRequest { NewVideoStream = new NewVideoStreamRequest { TrackHandle = track2.Handle.Id, Type = VideoStreamType.VideoStreamNative, Format = VideoBufferType.I420, QueueSizeFrames = 0 } }).NewVideoStream.Stream.Handle.Id;
    bool lowOk = false;
    try { await pub2.PublishLowAsync(320, 180, 400_000, 30); lowOk = pub2.LowPublished; } catch (Exception ex) { Console.WriteLine("::warning::camada leve: " + ex.Message); }
    Check("camada leve publicada (segunda faixa de tela da mesma pessoa)", lowOk);
    try
    {
        var tl = await subscribedLow.Task.WaitAsync(TimeSpan.FromSeconds(15));
        streamLow = ffi.Request(new FfiRequest { NewVideoStream = new NewVideoStreamRequest { TrackHandle = tl.Handle.Id, Type = VideoStreamType.VideoStreamNative, Format = VideoBufferType.I420, QueueSizeFrames = 0 } }).NewVideoStream.Stream.Handle.Id;
    }
    catch (TimeoutException) { }
    Check("quem assiste recebeu a faixa 'tela-leve'", streamLow != 0);
    using var encLow = new MfH264Encoder(320, 180, 30, 400_000, hardware: false);
    Check("codificador da camada leve abriu", encLow.WaitReady(TimeSpan.FromSeconds(20)) == null);
    var followerLow = new EncoderFollower(400_000, 400_000);
    var fixerLow = new H264Stream.ParameterSets();
    if (encLow.SequenceHeader != null) fixerLow.Fix(new H264Stream.AccessUnit(encLow.SequenceHeader, false));
    long lastTsLow = -1;
    encLow.Output += (d, t100) =>
    {
        bool key = H264Stream.Nals(d).Any(n => (d[n.P] & 0x1F) == 5);
        var au = fixerLow.Fix(new H264Stream.AccessUnit(d, key));
        lock (pub2)
        {
            long ts = t100 > 0 ? t100 / 10 : 1; if (ts <= lastTsLow) ts = lastTsLow + 1; lastTsLow = ts;
            pub2.PushLow(au.Data, au.Key, ts);
            followerLow.OnFeedback(pub2.TakeLowFeedback(), null, clock2.Elapsed, encLow.ForceKeyframe, encLow.SetBitrate);
        }
    };

    using var enc2 = new MfH264Encoder(640, 360, 30, 2_000_000, hardware: false);
    Check("codificador do Windows abriu de novo (ao vivo)", enc2.WaitReady(TimeSpan.FromSeconds(20)) == null);
    var follower = new EncoderFollower(2_000_000, 2_000_000);
    var fixer3 = new H264Stream.ParameterSets();
    if (enc2.SequenceHeader != null) fixer3.Fix(new H264Stream.AccessUnit(enc2.SequenceHeader, false));
    var gate = new object(); int rej2 = 0, keys2 = 0, req2 = 0; ulong? target2 = null;
    clock2.Restart();
    long lastTs2 = -1;
    enc2.Output += (d, t100) =>
    {
        bool key = H264Stream.Nals(d).Any(n => (d[n.P] & 0x1F) == 5);
        var au = fixer3.Fix(new H264Stream.AccessUnit(d, key));
        lock (gate)
        {
            long ts = t100 > 0 ? t100 / 10 : (long)(clock2.Elapsed.TotalMilliseconds * 1000);   // v6.53: hora da captura, como o app
            if (ts <= lastTs2) ts = lastTs2 + 1; lastTs2 = ts;
            if (!pub2.Push(au.Data, au.Key, ts)) rej2++;
            if (key) keys2++;
            var fb = pub2.TakeFeedback();
            if (fb.KeyframeRequested) req2++;
            if (fb.TargetBps is ulong tb) target2 = tb;
            follower.OnFeedback(fb, target2, clock2.Elapsed, enc2.ForceKeyframe, enc2.SetBitrate);
        }
    };
    for (int i = 0; i < 180; i++)
    {
        var f = enc2.Rent();
        for (int y = 0; y < 360; y++) for (int x = 0; x < 640; x++) f[y * 640 + x] = (byte)((x * 2 + y + i * 6) & 0xFF);
        for (int k = 640 * 360; k < f.Length; k += 2) { f[k] = (byte)(100 + (i % 60)); f[k + 1] = (byte)(160 - (i % 60)); }
        enc2.Encode(f, clock2.Elapsed.Ticks);
        { var fl = encLow.Rent(); for (int k = 0; k < fl.Length; k++) fl[k] = (byte)((k + i * 3) & 0xFF); encLow.Encode(fl, clock2.Elapsed.Ticks); }   // v6.58: camada leve
        var wait = TimeSpan.FromSeconds((i + 1) / 30.0) - clock2.Elapsed;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
    }
    await Task.Delay(1500);
    Console.WriteLine($"::notice::ao vivo: decodificados {got2} {string.Join(",", sizes2)}, 1º quadro em {firstFrameAt:0.00} s, imagens completas {keys2} (forçadas {follower.KeysForced}), pedidos {req2}, recusados {rej2}, taxa {follower.Bitrate} bps, pulados {enc2.Dropped}");
    Check("ao vivo: quem assiste decodificou ≥ 100 quadros", got2 >= 100);
    Check("ao vivo: vídeo apareceu em até 2,5 s", firstFrameAt is > 0 and <= 2.5);
    Check("ao vivo: na resolução certa (640×360)", sizes2.Count == 1 && sizes2.Contains((640u, 360u)));
    Check("ao vivo: respondeu aos pedidos de imagem completa", follower.KeysForced > 0);
    Console.WriteLine($"::notice::camada leve: decodificados {gotLow} {string.Join(",", sizesLow)}, imagens forçadas {followerLow.KeysForced}");
    Check("camada leve: quem assiste decodificou ≥ 60 quadros em 320×180", gotLow >= 60 && sizesLow.Contains((320u, 180u)));
    await pub2.DisconnectAsync();
}
Check("sem erro grave no livekit_ffi", panic == null);
ffi.Dispose();
}
catch (Exception ex) { fails++; Console.WriteLine("::error::" + ex.GetType().Name + ": " + ex.Message.Replace("\n", " ") + " @ " + (ex.StackTrace ?? "").Replace("\r", "").Replace("\n", " | ")); }
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHA(S)");
return fails == 0 ? 0 : 1;

// passe do livekit-server --dev (chave "devkey", segredo "secret")
static string Token(string identity, string room, bool publish, bool subscribe, string[]? sources)
{
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var grant = new Dictionary<string, object> { ["room"] = room, ["roomJoin"] = true, ["canPublish"] = publish, ["canSubscribe"] = subscribe };
    if (sources != null) grant["canPublishSources"] = sources;
    var h = B64(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
    var p = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["iss"] = "devkey", ["sub"] = identity, ["nbf"] = now - 10, ["exp"] = now + 600, ["video"] = grant, ["name"] = identity }));
    var sig = B64(HMACSHA256.HashData(Encoding.UTF8.GetBytes("secret"), Encoding.UTF8.GetBytes(h + "." + p)));
    return h + "." + p + "." + sig;
}
