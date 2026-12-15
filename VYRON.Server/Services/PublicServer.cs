using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.30 — Servidor geral do VYRON: um servidor aberto que aparece para todo mundo.
///  • Criado no painel (/admin › Servidor geral) pelo dono do VYRON: canais "geral" (texto), "Geral" (voz) e "Ausente";
///    ícone = a imagem do VYRON (o dono do servidor pode trocar como em qualquer servidor).
///  • Dono: quem o painel indicar (padrão: o próprio dono do VYRON). Se for outra pessoa, o dono do VYRON entra como Admin.
///  • Todo mundo vê: ao carregar a lista de servidores, a pessoa entra sozinha (sem mensagem de "entrou" no canal).
///    Quem sair não volta sozinho — entra de novo pelo convite permanente. Banidos do servidor não entram.
///  • Pode ser encerrado pelo dono (excluir o servidor, como sempre) ou pelo painel.
/// Guardado em Data/public-server.json (o servidor em si é um servidor comum no banco — nada muda nos outros).
/// </summary>
public static class PublicServer
{
    public sealed class State
    {
        public int ServerId { get; set; }
        public string InviteCode { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public HashSet<int> Left { get; set; } = new();
    }

    static readonly object Gate = new();
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    static string FilePath => Path.Combine("Data", "public-server.json");
    static State? _state;
    static bool _loaded;

    public static State? Current
    {
        get
        {
            lock (Gate)
            {
                if (!_loaded)
                {
                    _loaded = true;
                    try { if (File.Exists(FilePath)) _state = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath), Json); } catch { _state = null; }
                    if (_state != null && _state.ServerId <= 0) _state = null;
                }
                return _state;
            }
        }
    }

    public static int? Id => Current?.ServerId;
    public static bool Is(int serverId) => Current?.ServerId == serverId;

    static void Save()
    {
        try
        {
            Directory.CreateDirectory("Data");
            if (_state == null) { if (File.Exists(FilePath)) File.Delete(FilePath); return; }
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_state, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }

    public static void Set(int serverId, string inviteCode) { lock (Gate) { _loaded = true; _state = new State { ServerId = serverId, InviteCode = inviteCode }; Save(); } }

    /// <summary>O servidor geral foi excluído (pelo dono ou pelo painel).</summary>
    public static void Forget(int serverId) { lock (Gate) { if (Current?.ServerId != serverId) return; _state = null; Save(); } }

    public static void MarkLeft(int serverId, int userId) { lock (Gate) { if (Current is { } s && s.ServerId == serverId && s.Left.Add(userId)) Save(); } }
    /// <summary>v7.40: a pessoa saiu do servidor geral (não é mais membro dele).</summary>
    public static bool HasLeft(int serverId, int userId) { lock (Gate) return Current is { } s && s.ServerId == serverId && s.Left.Contains(userId); }
    public static void MarkBack(int serverId, int userId) { lock (Gate) { if (Current is { } s && s.ServerId == serverId && s.Left.Remove(userId)) Save(); } }

    /// <summary>Coloca a pessoa no servidor geral (se existir, se ela não saiu e não está banida). Devolve true se entrou agora.</summary>
    public static async Task<bool> EnsureMember(AppDbContext db, int userId)
    {
        var st = Current; if (st == null) return false;
        int sid = st.ServerId;
        lock (Gate) { if (st.Left.Contains(userId)) return false; }
        if (await db.ServerMembers.AnyAsync(m => m.ServerId == sid && m.UserId == userId)) return false;
        if (!await db.Servers.AnyAsync(s => s.Id == sid)) { Forget(sid); return false; }
        if (await db.ServerBans.AnyAsync(b => b.ServerId == sid && b.UserId == userId)) return false;
        try
        {
            db.ServerMembers.Add(new ServerMember { ServerId = sid, UserId = userId, Role = "Member" });
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return false; }   // entrou por outro pedido ao mesmo tempo
    }
}
