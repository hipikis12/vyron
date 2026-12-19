using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Vyron.NativeVoice;

/// <summary>
/// v7.92 (teste) — ponte para o motor nativo de voz em Rust (native/vyron-core → vyron_core.dll).
/// O motor entra na sala LiveKit, publica o microfone pelo áudio do WebRTC (eco, ruído e ganho) e toca quem está na sala.
/// Os eventos chegam em JSON numa thread do motor; <see cref="Event"/> é disparado nessa thread (quem ouve passa para a interface).
/// Sem a DLL ao lado do VYRON.exe, <see cref="Available"/> é falso e nada muda no app.
/// </summary>
internal static class VyronCore
{
    const string Dll = "vyron_core";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void EventCallback(IntPtr json);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vy_version();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_callback(EventCallback? cb);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vy_devices();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_free(IntPtr p);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_connect(byte[] url, byte[] token, int micMuted);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_mic_muted(int muted);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_deaf(int deaf);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_user_enabled(byte[] identity, int enabled);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_set_mic_device(byte[] id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_set_speaker_device(byte[] id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_disconnect();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_volumes(byte[] json);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_debug_drop();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_set_ice(byte[] json);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_audio(byte[] json);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vy_audio_stats();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_set_pc_echo(int on);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_screen_audio_start();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_screen_audio_stop();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_screen_audio_push(byte[] data, nuint samples, int rate);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_camera_start(int width, int height, int fps);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_camera_stop();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vy_camera_push(IntPtr y, IntPtr uv, int width, int height, int strideY, int strideUv, long tsUs);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vy_push_pc(byte[] data, nuint samples, int rate, int channels);

    static readonly EventCallback Callback = OnNative;   // guardado: o motor chama este ponteiro enquanto o app roda
    static bool _hooked;

    /// <summary>Evento do motor (JSON já lido). Chega numa thread do motor.</summary>
    public static event Action<JsonNode>? Event;

    public static bool Available => File.Exists(Path.Combine(AppContext.BaseDirectory, "vyron_core.dll"));

    public static string Version
    {
        get { try { return Marshal.PtrToStringUTF8(vy_version()) ?? "?"; } catch (Exception ex) { return "indisponível (" + ex.Message + ")"; } }
    }

    static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s + "\0");

    static void Hook()
    {
        if (_hooked) return;
        vy_set_callback(Callback); _hooked = true;
    }

    static void OnNative(IntPtr p)
    {
        try
        {
            var s = Marshal.PtrToStringUTF8(p);
            if (string.IsNullOrEmpty(s)) return;
            if (JsonNode.Parse(s) is JsonNode n) Event?.Invoke(n);
        }
        catch { }   // nunca deixa exceção voltar para o código nativo
    }

    public static JsonNode? Devices()
    {
        var p = vy_devices();
        try { return JsonNode.Parse(Marshal.PtrToStringUTF8(p) ?? "{}"); }
        finally { vy_free(p); }
    }

    /// <summary>Quem está usando o motor agora (a sala ou o laboratório): cada um só ouve os eventos quando é o dono.</summary>
    public static object? Owner { get; private set; }

    /// <summary>v7.92: voz nativa nas salas (teste) — ligada no menu e com o motor ao lado do app.</summary>
    public static bool RoomsWanted => AppSettings.Current.NativeVoiceRooms && Available;
    /// <summary>v7.92: sala em que a voz voltou para a página (câmera ou tela pelo navegador) até você entrar em outra sala.</summary>
    public static int PageVoiceChannel;
    /// <summary>Pedir a voz nativa ao entrar nesta sala?</summary>
    public static bool RoomsWantedFor(int channelId) => RoomsWanted && channelId != PageVoiceChannel;

    static Task _stopping = Task.CompletedTask;
    static readonly object _gate = new();

    /// <summary>Começa a entrar (o resultado, "connected" ou "error", chega como evento). Espera uma saída anterior terminar
    /// (troca rápida de sala). false = o motor ainda está numa sala.</summary>
    /// <param name="iceJson">servidores STUN/TURN do VYRON (formato do navegador); null = os do servidor LiveKit.</param>
    public static async Task<bool> ConnectAsync(object owner, string url, string token, bool micMuted, string? iceJson = null)
    {
        Task prev; lock (_gate) prev = _stopping;
        await prev.ConfigureAwait(false);
        Hook(); Owner = owner;
        vy_set_ice(Utf8(iceJson ?? "[]"));   // sempre: uma entrada nunca herda a lista de outra
        SetAudio(AppSettings.Current);       // o tratamento do microfone com as configurações de agora
        return vy_connect(Utf8(url), Utf8(token), micMuted ? 1 : 0) == 0;
    }
    public static void SetMicMuted(bool muted) => vy_set_mic_muted(muted ? 1 : 0);
    public static void SetDeaf(bool deaf) => vy_set_deaf(deaf ? 1 : 0);
    public static void SetUserEnabled(string identity, bool on) => vy_set_user_enabled(Utf8(identity), on ? 1 : 0);
    /// <summary>Volume de cada pessoa: {"def":1,"g":{"identidade":0.5}} (1 = normal, até 10). Substitui a lista inteira.</summary>
    public static void SetVolumes(string json) => vy_set_volumes(Utf8(json));
    /// <summary>Servidores STUN/TURN para as próximas entradas, no formato do navegador ([{urls, username, credential}]);
    /// "[]" = os do servidor LiveKit. Devolve quantos o motor aceitou.</summary>
    public static int SetIce(string json) => vy_set_ice(Utf8(json));
    /// <summary>Tratamento do seu microfone com as configurações de voz do app: eco/ganho/ruído do WebRTC (a supressão do
    /// WebRTC fica desligada com a IA ligada — as duas faziam o mesmo), IA de ruído (RNNoise), corte de fundo e volume.
    /// Eco/ganho/ruído valem na próxima entrada; o resto na hora.</summary>
    public static void SetAudio(AppSettings s) => vy_set_audio(Utf8(System.Text.Json.JsonSerializer.Serialize(new
    {
        aec = s.EchoCancellation, agc = s.AutoGain, ns = s.NoiseSuppression, ai = s.AiNoiseSuppression,
        strong = s.StrongNoiseSuppression,   // v7.92: IA forte (DeepFilterNet 3) embutida no motor
        gate = s.NoiseGate, gateAuto = s.NoiseGateAuto, gateDb = s.NoiseGateDb, inVol = s.InputVolume
    })));
    /// <summary>Etapa 2: o som da tela transmitida sai pelo motor (a página da voz nativa não publica). Publica quando o
    /// primeiro bloco chegar; o resultado vem no evento "screenaudio". false = o motor não está numa sala.</summary>
    public static bool ScreenAudioStart() => vy_screen_audio_start() == 0;
    public static void ScreenAudioStop() => vy_screen_audio_stop();
    /// <summary>Etapa 5: publica a câmera pelo motor (o resultado vem no evento "camera"). false = o motor não está numa sala.</summary>
    public static bool CameraStart(int width, int height, int fps) => vy_camera_start(width, height, fps) == 0;
    public static void CameraStop() => vy_camera_stop();
    /// <summary>Um quadro NV12 da câmera (plano Y e plano UV). false = descartado (câmera do motor desligada).</summary>
    public static bool CameraPush(IntPtr y, IntPtr uv, int width, int height, int strideY, int strideUv, long tsUs) =>
        vy_camera_push(y, uv, width, height, strideY, strideUv, tsUs) == 1;
    /// <summary>Um bloco do som da tela (PCM 16 bits estéreo, como a captura entrega).</summary>
    public static void ScreenAudioPush(byte[] pcm, int bytes, int rate) =>
        vy_screen_audio_push(pcm, (nuint)(Math.Min(bytes, pcm.Length) / 2), rate);
    /// <summary>Anti-vazamento do som do PC no motor (o app manda o som com <see cref="PushPc"/>).</summary>
    public static void SetPcEcho(bool on) => vy_set_pc_echo(on ? 1 : 0);
    /// <summary>Som do PC (PCM 16 bits intercalado, como a captura entrega). Chamado na thread de captura.</summary>
    public static void PushPc(byte[] pcm, int bytes, int rate, int channels) =>
        vy_push_pc(pcm, (nuint)(Math.Min(bytes, pcm.Length) / 2), rate, channels);
    /// <summary>Números do tratamento do microfone: {"frames","ai","closed","rate","pc","pcDb"} (trechos de 10 ms;
    /// pc = trechos pelo anti-vazamento, pcDb = quanto ele tirou na última janela com som do PC).</summary>
    public static string AudioStats()
    {
        var p = vy_audio_stats();
        try { return Marshal.PtrToStringUTF8(p) ?? "{}"; } finally { vy_free(p); }
    }
    /// <summary>Só para teste: derruba a conexão do motor como uma queda de rede.</summary>
    public static void DebugDrop() => vy_debug_drop();
    public static bool SetMicDevice(string id) => vy_set_mic_device(Utf8(id)) == 0;
    public static bool SetSpeakerDevice(string id) => vy_set_speaker_device(Utf8(id)) == 0;
    /// <summary>Sai da sala (até 3 s) numa thread de fundo; as saídas ficam em fila e a próxima entrada espera por elas.</summary>
    public static Task DisconnectAsync()
    {
        lock (_gate) return _stopping = _stopping.ContinueWith(_ => vy_disconnect(), TaskScheduler.Default);
    }

    /// <summary>O id do dispositivo do motor com este nome (o app guarda o nome do Windows); vazio = o padrão do Windows.</summary>
    public static string DeviceIdByName(bool mic, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        try
        {
            if (Devices()?[mic ? "mics" : "speakers"] is not JsonArray list) return "";
            foreach (var d in list) if (string.Equals((string?)d?["name"], name, StringComparison.OrdinalIgnoreCase)) return (string?)d!["id"] ?? "";
            foreach (var d in list)   // nomes um pouco diferentes entre os motores ("Microfone (Realtek(R) Audio)" × "Realtek(R) Audio")
            {
                var n = (string?)d?["name"] ?? "";
                if (n.Length > 0 && (n.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(n, StringComparison.OrdinalIgnoreCase))) return (string?)d!["id"] ?? "";
            }
        }
        catch { }
        return "";
    }
}
