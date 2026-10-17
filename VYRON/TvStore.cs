using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v6.23 — O que é da pessoa no canal de TV: as listas dela (servidor IPTV + usuário + senha, ou endereço de uma lista
/// M3U), os favoritos e as preferências do tocador. Fica em %LocalAppData%\VYRON\tv.dat criptografado com o DPAPI do
/// Windows (só a mesma conta do Windows, neste computador, abre). Nada disso é enviado ao servidor do VYRON.
/// </summary>
internal static class TvStore
{
    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    public sealed class Account
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "xtream";      // xtream | m3u
        public string Server { get; set; } = "";          // xtream: http://host (sem a porta)
        public int Port { get; set; }                     // 0 = a do endereço
        public string User { get; set; } = "";
        public string Pass { get; set; } = "";
        public string M3uUrl { get; set; } = "";
        public string LiveFormat { get; set; } = "ts";    // ts | m3u8
    }

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    public sealed class Favorite
    {
        public string Source { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Ext { get; set; } = "";
        public string Url { get; set; } = "";             // só listas M3U (o endereço do canal)
        public string Icon { get; set; } = "";            // v6.24: capa/logo
    }

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    public sealed class Data
    {
        public List<Account> Accounts { get; set; } = new();
        public List<Favorite> Favorites { get; set; } = new();
        public string LastSource { get; set; } = "";
        public int Volume { get; set; } = 100;
        public int Boost { get; set; } = 1;               // v6.24: reforço de áudio 0 normal, 1 alto, 2 máximo
        public int BufferMs { get; set; } = 1500;
        public bool HideAdult { get; set; } = true;
        public string ShareQuality { get; set; } = "720p30";   // v6.33: qualidade da transmissão da TV na sala
        public bool ShareAudio { get; set; } = true;
    }

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON.tv.v1");
    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "tv.dat");
    static Data? _data;

    public static Data Current => _data ??= Load();

    static Data Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Data();
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Data>(plain) ?? new Data();
        }
        catch { return new Data(); }   // outro usuário/computador ou arquivo estragado: começa do zero
    }

    public static void Save()
    {
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(Current);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser));
            File.Move(tmp, FilePath, true);
        }
        catch { /* sem permissão de escrita: só não fica lembrado */ }
    }

    public static bool IsFavorite(string source, string kind, string id) =>
        Current.Favorites.Any(f => f.Source == source && f.Kind == kind && f.Id == id);

    public static bool ToggleFavorite(string source, TvItem it)
    {
        var d = Current;
        var old = d.Favorites.FirstOrDefault(f => f.Source == source && f.Kind == it.Kind && f.Id == it.Id);
        if (old != null) d.Favorites.Remove(old);
        else d.Favorites.Add(new Favorite { Source = source, Kind = it.Kind, Id = it.Id, Name = it.Name, Ext = it.Ext, Url = it.Url, Icon = it.Icon });
        Save();
        return old == null;
    }
}
