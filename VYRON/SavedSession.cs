using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v4.0 — "Manter conectado neste computador".
/// Guarda o token em %LocalAppData%\VYRON\session.dat criptografado com o DPAPI do Windows
/// (só a mesma conta do Windows, neste computador, consegue abrir). A senha nunca é salva.
/// </summary>
internal static class SavedSession
{
    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]   // vai para JSON
    sealed record Data(string ServerUrl, string Token, int UserId, string Username);

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON.session.v1");

    static string FilePath => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "VYRON", "session.dat");

    /// <summary>Existe uma sessão salva para o servidor atual? Se sim, já preenche o ClientSession.</summary>
    public static bool TryRestore()
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser);
            var d = JsonSerializer.Deserialize<Data>(plain);
            if (d == null || string.IsNullOrWhiteSpace(d.Token) || !ServerConfig.IsKnown(d.ServerUrl)   /* v6.4: endereço novo ou antigo */) { Clear(); return false; }
            ClientSession.ServerUrl = ServerConfig.Url;
            ClientSession.Token = d.Token; ClientSession.UserId = d.UserId; ClientSession.Username = d.Username;
            return true;
        }
        catch { Clear(); return false; }   // arquivo de outro usuário/computador ou corrompido
    }

    /// <summary>Salva (ou atualiza) a sessão atual do ClientSession.</summary>
    public static void Save()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(ClientSession.Token)) return;
            var json = JsonSerializer.SerializeToUtf8Bytes(new Data(ClientSession.ServerUrl, ClientSession.Token, ClientSession.UserId, ClientSession.Username));
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllBytes(FilePath, ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser));
        }
        catch { /* sem permissão de escrita: só não fica lembrado */ }
    }

    /// <summary>Atualiza o token salvo, se houver um (ex.: depois de trocar a senha ou renovar).</summary>
    public static void UpdateIfSaved() { if (Exists) Save(); }

    public static bool Exists => File.Exists(FilePath);

    public static void Clear()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
    }

    static bool SameServer(string a, string b) => string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
