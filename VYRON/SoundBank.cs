using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v6.22 — Sons escolhidos no painel do VYRON (/admin › Sons): chamada recebida, chamando, você entrou/saiu, alguém
/// entrou/saiu da sua sala, notificação, mensagem direta e aviso de sala. O app baixa a escolha do servidor e guarda os
/// arquivos em %LocalAppData%\VYRON\sounds (o som não muda de conteúdo: id novo = som novo). Toca MP3 e WAV pelo próprio
/// Windows (MCI). Sem som baixado ainda, usa os tons gerados de antes (NotifySound / VoiceSounds).
/// </summary>
internal static class SoundBank
{
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern int mciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr callback);

    static readonly Dictionary<string, (string Path, bool Loop)?> Slots = new();   // null = "sem som"
    static readonly HashSet<string> Open = new();
    static Control? _ui;
    static long _version;
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "sounds");

    /// <summary>A janela principal: os comandos do MCI rodam sempre na thread dela.</summary>
    public static void Attach(Control ui) => _ui = ui;

    /// <summary>true = o painel escolheu um som (ou "sem som") para esse evento; false = ainda não baixou → tom de antes.</summary>
    public static bool Knows(string slot) => Slots.ContainsKey(slot);

    /// <summary>Busca a escolha do painel e baixa os sons que faltam (ao entrar e quando o painel muda).</summary>
    public static async Task Refresh(long version = 0)
    {
        if (version != 0 && version == _version) return;
        try
        {
            using var http = NetFix.Client(TimeSpan.FromSeconds(15));
            var json = await http.GetStringAsync(ClientSession.ServerUrl.TrimEnd('/') + "/api/sounds");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            Directory.CreateDirectory(Dir);
            var next = new Dictionary<string, (string Path, bool Loop)?>();
            foreach (var p in root.GetProperty("slots").EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Object) { next[p.Name] = null; continue; }
                var id = p.Value.GetProperty("id").GetString() ?? "";
                var ext = p.Value.GetProperty("ext").GetString() ?? "wav";
                if (id.Length == 0 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || (ext != "wav" && ext != "mp3")) continue;
                var file = Path.Combine(Dir, id + "." + ext);
                if (!File.Exists(file))
                {
                    var bytes = await http.GetByteArrayAsync(ClientSession.ServerUrl.TrimEnd('/') + p.Value.GetProperty("url").GetString());
                    if (bytes.Length > 2 * 1024 * 1024) continue;
                    var tmp = file + ".tmp"; await File.WriteAllBytesAsync(tmp, bytes); File.Move(tmp, file, true);
                }
                next[p.Name] = (file, p.Value.TryGetProperty("loop", out var l) && l.GetBoolean());
            }
            void apply() { foreach (var k in Slots.Keys.ToList()) Stop(k); Slots.Clear(); foreach (var kv in next) Slots[kv.Key] = kv.Value; }
            if (_ui != null && _ui.IsHandleCreated && _ui.InvokeRequired) _ui.BeginInvoke(new Action(apply)); else apply();
            _version = root.TryGetProperty("version", out var v) ? v.GetInt64() : 0;
        }
        catch (Exception ex) { ErrorReporter.Crumb("sons", "não baixou os sons: " + ex.Message); }
    }

    /// <summary>Toca o som do evento. Devolve false se ainda não há som do painel (quem chamou toca o tom de antes).</summary>
    public static bool Play(string slot, bool loop = false)
    {
        if (!Slots.TryGetValue(slot, out var s)) return false;
        if (s == null) return true;   // "sem som" escolhido no painel
        var (path, slotLoop) = s.Value;
        Run(() =>
        {
            var alias = "vy_" + slot;
            if (Open.Contains(alias)) { mciSendString($"stop {alias}", null, 0, IntPtr.Zero); mciSendString($"close {alias}", null, 0, IntPtr.Zero); Open.Remove(alias); }
            if (mciSendString($"open \"{path}\" type mpegvideo alias {alias}", null, 0, IntPtr.Zero) != 0) return;
            Open.Add(alias);
            mciSendString($"play {alias} from 0{(loop || slotLoop ? " repeat" : "")}", null, 0, IntPtr.Zero);
        });
        return true;
    }

    public static void Stop(string slot)
    {
        Run(() =>
        {
            var alias = "vy_" + slot;
            if (!Open.Remove(alias)) return;
            mciSendString($"stop {alias}", null, 0, IntPtr.Zero);
            mciSendString($"close {alias}", null, 0, IntPtr.Zero);
        });
    }

    static void Run(Action a)
    {
        try
        {
            if (_ui != null && _ui.IsHandleCreated && _ui.InvokeRequired) _ui.BeginInvoke(a);
            else a();
        }
        catch { }
    }
}
