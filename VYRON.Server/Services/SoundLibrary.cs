using System.Text.Json;

namespace Vyron.Server.Services;

/// <summary>
/// v6.22 — Sons do VYRON escolhidos no painel (/admin › Sons): a biblioteca tem os sons prontos do VYRON (gerados pelo
/// próprio servidor, sem arquivo de fora) e os que a equipe enviar (MP3 ou WAV, até 1 MB). Para cada evento — chamada
/// recebida, chamando, você entrou/saiu da sala, outra pessoa entrou/saiu, notificação, mensagem direta e aviso de sala —
/// escolhe-se um som (ou "sem som"). O app e a web baixam a escolha e tocam; quando muda, recebem "SoundsChanged".
/// Guardado em Data/sounds.json e Data/sounds/.
/// </summary>
public sealed class SoundLibrary(IConfiguration cfg, ILogger<SoundLibrary> log)
{
    public sealed record Slot(string Key, string Label, string Hint, bool Loop, string Default);
    public static readonly Slot[] Slots =
    [
        new("ringIn", "Chamada recebida", "Toca (repetindo) enquanto alguém te liga.", true, "toque-digital"),
        new("ringOut", "Chamando", "Toca (repetindo) enquanto você espera a pessoa atender.", true, "chamando"),
        new("selfJoin", "Você entrou na sala", "Ao conectar numa sala de voz ou chamada.", false, "entrar"),
        new("selfLeave", "Você saiu da sala", "Ao sair da sala de voz ou desligar.", false, "sair"),
        new("otherJoin", "Alguém entrou na sua sala", "Outra pessoa conectou na sala em que você está.", false, "entrar-suave"),
        new("otherLeave", "Alguém saiu da sua sala", "Outra pessoa saiu da sala em que você está.", false, "sair-suave"),
        new("notify", "Notificação", "Menção e mensagem nova (com o VYRON em segundo plano).", false, "vyron"),
        new("dm", "Mensagem direta", "Mensagem direta nova (com o VYRON em segundo plano).", false, "gota"),
        new("voiceAlert", "Aviso de sala de voz", "Alguém entrou numa sala de voz do servidor (se o aviso estiver ligado).", false, "alerta-sala"),
    ];

    public sealed record Sound(string Id, string Name, bool Builtin, string Ext, long Size, DateTime At);
    sealed class Store { public Dictionary<string, string> Slots { get; set; } = new(); public List<Sound> Custom { get; set; } = new(); public long Version { get; set; } }

    // sons prontos: (id, nome, tons [frequência Hz, segundos, volume], silêncio no fim para os que repetem)
    static readonly (string Id, string Name, (double Hz, double Sec, double Vol)[] Tones, double Tail, string Kind)[] Builtins =
    [
        ("vyron", "VYRON (dois toques)", [(1318.5, 0.085, 1), (1760.0, 0.16, 1)], 0, "pluck"),
        ("gota", "Gota", [(1567.98, 0.06, 1), (2093.0, 0.12, 0.8)], 0, "drop"),
        ("pop", "Pop", [(660, 0.07, 1)], 0, "pop"),
        ("sino", "Sino", [(1046.5, 0.9, 1)], 0, "bell"),
        ("duplo", "Duplo", [(988, 0.08, 1), (0, 0.06, 0), (988, 0.08, 1)], 0, "pluck"),
        ("acorde", "Acorde", [(523.25, 0.12, 0.8), (659.25, 0.12, 0.8), (783.99, 0.28, 0.9)], 0, "pluck"),
        ("entrar", "Entrar (subindo)", [(587.33, 0.075, 1), (880.0, 0.17, 1)], 0, "soft"),
        ("sair", "Sair (descendo)", [(880.0, 0.075, 1), (523.25, 0.17, 1)], 0, "soft"),
        ("entrar-suave", "Entrar suave (três notas)", [(523.25, 0.07, 0.7), (659.25, 0.07, 0.8), (783.99, 0.16, 0.9)], 0, "soft"),
        ("sair-suave", "Sair suave (três notas)", [(783.99, 0.07, 0.8), (659.25, 0.07, 0.7), (523.25, 0.16, 0.7)], 0, "soft"),
        ("alerta-sala", "Aviso de sala", [(784, 0.1, 0.8), (988, 0.1, 0.9), (1175, 0.3, 1)], 0, "bell"),
        ("toque-digital", "Toque digital", [(1046.5, 0.12, 1), (1318.5, 0.12, 1), (1568, 0.12, 1), (1318.5, 0.12, 1), (1568, 0.25, 1)], 1.6, "pluck"),
        ("toque-classico", "Toque clássico (telefone)", [(440, 0.4, 1), (0, 0.2, 0), (440, 0.4, 1)], 2.0, "dual"),
        ("chamando", "Chamando (espera)", [(425, 1.0, 0.7)], 3.0, "flat"),
    ];

    readonly object _gate = new();
    Store? _store;
    string DataDir => cfg["Storage:Data"] ?? "Data";
    string Dir => Path.Combine(DataDir, "sounds");
    string FilePath => Path.Combine(DataDir, "sounds.json");

    Store Load()
    {
        if (_store != null) return _store;
        lock (_gate)
        {
            if (_store != null) return _store;
            Store s = new();
            try { if (File.Exists(FilePath)) s = JsonSerializer.Deserialize<Store>(File.ReadAllText(FilePath)) ?? new(); }
            catch (Exception ex) { log.LogWarning("sounds.json ilegível: {Error}", ex.Message); }
            if (s.Version == 0) s.Version = 1;
            return _store = s;
        }
    }

    void Save(Store s)
    {
        s.Version = DateTime.UtcNow.Ticks;
        Directory.CreateDirectory(DataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, true);
    }

    public long Version => Load().Version;

    public List<Sound> All()
    {
        var s = Load();
        return Builtins.Select(b => new Sound(b.Id, b.Name, true, "wav", 0, DateTime.MinValue)).Concat(s.Custom).ToList();
    }

    /// <summary>Som escolhido para cada evento (id, ou "" = sem som).</summary>
    public Dictionary<string, string> Choices()
    {
        var s = Load(); var ids = All().Select(x => x.Id).ToHashSet();
        return Slots.ToDictionary(x => x.Key, x => s.Slots.TryGetValue(x.Key, out var v) ? (v == "" || ids.Contains(v) ? v : x.Default) : x.Default);
    }

    public string? SetChoices(Dictionary<string, string> choices)
    {
        lock (_gate)
        {
            var s = Load(); var ids = All().Select(x => x.Id).ToHashSet();
            foreach (var (k, v) in choices)
            {
                if (!Slots.Any(x => x.Key == k)) continue;
                if (v != "" && !ids.Contains(v)) return "Som desconhecido: " + v;
                s.Slots[k] = v;
            }
            Save(s); return null;
        }
    }

    /// <summary>Caminho do arquivo do som (gera os prontos na primeira vez). Null = não existe.</summary>
    public (string Path, string Type)? FileOf(string id)
    {
        var b = Builtins.FirstOrDefault(x => x.Id == id);
        if (b.Id != null)
        {
            var p = Path.Combine(Dir, "builtin-" + b.Id + ".wav");
            if (!File.Exists(p)) { Directory.CreateDirectory(Dir); var tmp = p + ".tmp"; File.WriteAllBytes(tmp, Synth(b.Tones, b.Tail, b.Kind)); File.Move(tmp, p, true); }
            return (p, "audio/wav");
        }
        var c = Load().Custom.FirstOrDefault(x => x.Id == id);
        if (c == null) return null;
        var cp = Path.Combine(Dir, c.Id + "." + c.Ext);
        return File.Exists(cp) ? (cp, c.Ext == "mp3" ? "audio/mpeg" : "audio/wav") : null;
    }

    public const long MaxBytes = 1024 * 1024;

    /// <summary>Som enviado pela equipe: MP3 ou WAV de verdade (confere o começo do arquivo), até 1 MB.</summary>
    public (Sound? Sound, string? Error) Add(string name, byte[] data)
    {
        if (data.Length == 0 || data.Length > MaxBytes) return (null, "O som precisa ter até 1 MB.");
        string? ext = data.Length > 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E' ? "wav"
            : data.Length > 3 && ((data[0] == 'I' && data[1] == 'D' && data[2] == '3') || (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0)) ? "mp3" : null;
        if (ext == null) return (null, "Envie um arquivo MP3 ou WAV (o app para Windows toca esses dois).");
        name = (name ?? "").Trim(); if (name.Length == 0) name = "Som"; if (name.Length > 40) name = name[..40];
        lock (_gate)
        {
            var s = Load();
            if (s.Custom.Count >= 60) return (null, "Limite de 60 sons enviados. Apague algum antes.");
            var snd = new Sound("s" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(), name, false, ext, data.Length, DateTime.UtcNow);
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(Path.Combine(Dir, snd.Id + "." + ext), data);
            s.Custom.Add(snd); Save(s);
            return (snd, null);
        }
    }

    public string? Rename(string id, string name)
    {
        name = (name ?? "").Trim(); if (name.Length == 0) return "Dê um nome ao som."; if (name.Length > 40) name = name[..40];
        lock (_gate)
        {
            var s = Load(); var i = s.Custom.FindIndex(x => x.Id == id);
            if (i < 0) return "Só os sons enviados podem ser renomeados.";
            s.Custom[i] = s.Custom[i] with { Name = name }; Save(s); return null;
        }
    }

    /// <summary>Apaga um som enviado; os eventos que usavam voltam para o som padrão.</summary>
    public string? Delete(string id)
    {
        lock (_gate)
        {
            var s = Load(); var c = s.Custom.FirstOrDefault(x => x.Id == id);
            if (c == null) return "Os sons prontos do VYRON não podem ser apagados.";
            s.Custom.Remove(c);
            foreach (var k in s.Slots.Where(x => x.Value == id).Select(x => x.Key).ToList()) s.Slots.Remove(k);
            Save(s);
            try { File.Delete(Path.Combine(Dir, c.Id + "." + c.Ext)); } catch { }
            return null;
        }
    }

    /// <summary>Gera o som pronto: WAV 16-bit mono 44,1 kHz.</summary>
    static byte[] Synth((double Hz, double Sec, double Vol)[] tones, double tail, string kind)
    {
        const int rate = 44100;
        var samples = new List<short>();
        foreach (var (hz, sec, vol) in tones)
        {
            int n = (int)(sec * rate);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate, v = 0;
                if (hz > 0)
                {
                    double atk = Math.Min(1, i / (rate * 0.005)), rel = Math.Min(1, (n - i) / (rate * 0.012));
                    double env = kind switch
                    {
                        "bell" => atk * Math.Exp(-t * 4.5),
                        "pop" => atk * Math.Exp(-t * 40),
                        "drop" => atk * Math.Exp(-t * 16),
                        "soft" => atk * Math.Exp(-t * 11) * rel,
                        "flat" or "dual" => atk * rel,
                        _ => atk * Math.Exp(-t * 18) * rel,
                    };
                    double f = kind == "drop" ? hz * (1 + 0.25 * Math.Exp(-t * 30)) : kind == "pop" ? hz * (1.6 - 0.6 * Math.Min(1, t * 20)) : hz;
                    v = kind switch
                    {
                        "bell" => Math.Sin(2 * Math.PI * f * t) * 0.6 + Math.Sin(2 * Math.PI * f * 2.76 * t) * 0.25 * Math.Exp(-t * 6) + Math.Sin(2 * Math.PI * f * 5.4 * t) * 0.15 * Math.Exp(-t * 9),
                        "dual" => (Math.Sin(2 * Math.PI * f * t) + Math.Sin(2 * Math.PI * (f + 40) * t)) * 0.5,
                        _ => Math.Sin(2 * Math.PI * f * t) * 0.8 + Math.Sin(4 * Math.PI * f * t) * 0.2,
                    } * env * vol;
                }
                samples.Add((short)(Math.Clamp(v, -1, 1) * 0.32 * short.MaxValue));
            }
        }
        for (int i = 0; i < (int)(tail * rate); i++) samples.Add(0);
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + samples.Count * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(samples.Count * 2);
            foreach (var x in samples) w.Write(x);
        }
        return ms.ToArray();
    }
}
