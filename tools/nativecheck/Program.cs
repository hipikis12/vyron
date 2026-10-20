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

int fails = 0;
void Check(string label, bool ok) { Console.WriteLine((ok ? "OK    " : "FALHA ") + label); if (!ok) { fails++; Console.WriteLine("::error::" + label); } }
AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.WriteLine("::error::exceção: " + e.ExceptionObject);
TaskScheduler.UnobservedTaskException += (_, e) => Console.WriteLine("::warning::tarefa: " + e.Exception.Message);

string dll = args[0], url = args[1], file = args[2];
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
int got = 0; var sizes = new HashSet<(uint, uint)>();
ffi.VideoStreamEvent += ev =>
{
    if (ev.MessageCase != VideoStreamEvent.MessageOneofCase.FrameReceived) return;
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
ffi.Request(new FfiRequest { NewVideoStream = new NewVideoStreamRequest { TrackHandle = track.Handle.Id, Type = VideoStreamType.VideoStreamNative, Format = VideoBufferType.I420, QueueSizeFrames = 0 } });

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
