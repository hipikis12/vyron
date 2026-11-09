using System.IO;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v5.5 — Volume e "silenciar para você" que você escolhe para cada pessoa. Ficam salvos neste computador
/// (…\AppData\Local\VYRON\user-audio.json) e voltam sozinhos quando a pessoa aparece de novo em qualquer sala,
/// mesmo depois de fechar o app.
/// </summary>
internal static class UserAudioPrefs
{
    /// <param name="Curve">v7.37: 1 = volume já na barra nova (curva do ouvido); 0 = guardado na escala antiga (convertido ao ler).</param>
    public sealed class Entry { public int Volume { get; set; } = 100; public bool Muted { get; set; } public int Curve { get; set; } }

    static Dictionary<string, Entry>? _map;
    static System.Threading.Timer? _saveTimer;
    static readonly object Lock = new();

    static string FilePath => Path.Combine(AppPaths.LocalAppData, "VYRON", "user-audio.json");
    static readonly object WriteLock = new();
    static bool _dirty;

    /// <summary>Cada conta em cada servidor tem as suas (o usuário 12 de um servidor não é o 12 de outro).</summary>
    static string Scope => $"{ClientSession.ServerUrl.TrimEnd('/').ToLowerInvariant()}|{ClientSession.UserId}|";

    static Dictionary<string, Entry> Map
    {
        get
        {
            if (_map != null) return _map;
            try { if (File.Exists(FilePath)) _map = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(FilePath)); } catch { }
            _map ??= new();
            // v7.37: volumes guardados na escala antiga viram a posição da barra nova com o mesmo som
            foreach (var e in _map.Values) if (e.Curve == 0) { e.Volume = VolumeCurve.FromOldLinear(e.Volume); e.Curve = 1; _dirty = true; }
            return _map;
        }
    }

    public static int? Volume(int userId) { lock (Lock) return Map.TryGetValue(Scope + userId, out var e) && e.Volume != 100 ? e.Volume : null; }
    public static bool Muted(int userId) { lock (Lock) return Map.TryGetValue(Scope + userId, out var e) && e.Muted; }

    public static void SetVolume(int userId, int volume) => Update(userId, e => e.Volume = Math.Clamp(volume, 0, 200));
    public static void SetMuted(int userId, bool muted) => Update(userId, e => e.Muted = muted);

    static void Update(int userId, Action<Entry> change)
    {
        if (userId <= 0) return;
        lock (Lock)
        {
            var key = Scope + userId;
            if (!Map.TryGetValue(key, out var e)) Map[key] = e = new Entry { Curve = 1 };
            change(e);
            if (e.Volume == 100 && !e.Muted) Map.Remove(key);   // padrão: não precisa guardar
            _dirty = true;
            // salva meio segundo depois da última mudança (arrastar a barra não grava o arquivo a cada pixel)
            _saveTimer ??= new System.Threading.Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
            _saveTimer.Change(500, Timeout.Infinite);
        }
    }

    /// <summary>Grava agora se tiver algo pendente (chamado ao fechar o app).</summary>
    public static void Flush() { if (_dirty) Save(); }

    static void Save()
    {
        lock (WriteLock)   // uma gravação de cada vez: a mais nova nunca é a que se perde
        {
            try
            {
                string json;
                lock (Lock) { json = JsonSerializer.Serialize(Map); _dirty = false; }
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch { _dirty = true; }
        }
    }
}
