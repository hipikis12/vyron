using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Vyron.Server.Data;

/// <summary>
/// v6.4 — Banco de dados: SQLite (padrão, um arquivo em Data/) ou PostgreSQL (Database__Provider=postgres).
///  • SQLite: igual a antes (EnsureCreated + SchemaUpgrade).
///  • PostgreSQL: cria o que falta sozinho a cada início — tabelas novas, colunas novas e índices — a partir do modelo do EF.
///    Nada é apagado. Assim as próximas versões continuam atualizando o banco como hoje.
/// </summary>
public static class DbSetup
{
    public const string NpgsqlProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";

    public static bool IsPostgres(IConfiguration cfg) => string.Equals(cfg["Database:Provider"], "postgres", StringComparison.OrdinalIgnoreCase);
    public static bool IsPostgres(AppDbContext db) => db.Database.ProviderName == NpgsqlProvider;

    public static void Configure(DbContextOptionsBuilder o, IConfiguration cfg)
    {
        var cs = cfg.GetConnectionString("Default") ?? "Data Source=Data/vyron.db";
        if (IsPostgres(cfg))
        {
            // v6.17: falhar rápido — antes: 10 s para abrir × 4 tentativas com espera crescente (~40 s por pedido) quando a rede
            // entre as VPS piscava. Agora: até 4 s para abrir, 2 novas tentativas rápidas e o DbGate recusa na hora enquanto o banco
            // estiver fora (1 teste por segundo libera tudo quando voltar).
            o.UseNpgsql(Tune(cs), x => x.EnableRetryOnFailure(2, TimeSpan.FromSeconds(1), null));
            o.AddInterceptors(Vyron.Server.Services.DbGateInterceptor.Instance);
        }
        else o.UseSqlite(cs);
        o.AddInterceptors(Vyron.Server.Services.PermCacheInterceptor.Instance);   // v6.18: mudou permissão → cache de acesso aos canais limpo na hora
        o.ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, ProviderModelCacheKey>();
    }

    /// <summary>v6.17: tempo para abrir a conexão no máximo 4 s e "keepalive" (conexão parada que morreu é descoberta logo).</summary>
    public static string Tune(string cs)
    {
        try
        {
            var b = new Npgsql.NpgsqlConnectionStringBuilder(cs);
            if (b.Timeout <= 0 || b.Timeout > 4) b.Timeout = 4;
            if (b.KeepAlive <= 0) b.KeepAlive = 15;
            return b.ConnectionString;
        }
        catch { return cs; }
    }

    public static async Task InitAsync(AppDbContext db, ILogger? log = null)
    {
        if (!IsPostgres(db))
        {
            db.Database.EnsureCreated();
            await SchemaUpgrade.ApplyAsync(db);
            return;
        }
        await db.Database.EnsureCreatedAsync();
        await PostgresUpgrade(db, log);
    }

    /// <summary>Índices que o SQLite ganhava pelo SchemaUpgrade (mesmos nomes), no formato do PostgreSQL.</summary>
    static readonly string[] PgIndexes =
    {
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ServerBans_ServerId_UserId\" ON \"ServerBans\" (\"ServerId\", \"UserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ServerInvites_Code\" ON \"ServerInvites\" (\"Code\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ChannelAccesses_ChannelId_UserId\" ON \"ChannelAccesses\" (\"ChannelId\", \"UserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_UserProfiles_UserId\" ON \"UserProfiles\" (\"UserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Friendships_RequesterUserId_AddresseeUserId\" ON \"Friendships\" (\"RequesterUserId\", \"AddresseeUserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_UserBlocks_BlockerUserId_BlockedUserId\" ON \"UserBlocks\" (\"BlockerUserId\", \"BlockedUserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_DirectConversations_User1Id_User2Id\" ON \"DirectConversations\" (\"User1Id\", \"User2Id\")",
        "CREATE INDEX IF NOT EXISTS \"IX_DirectMessages_ConversationId_Id\" ON \"DirectMessages\" (\"ConversationId\", \"Id\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_DirectReadStates_ConversationId_UserId\" ON \"DirectReadStates\" (\"ConversationId\", \"UserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_MessageReactions_Scope_MessageId_UserId_Emoji\" ON \"MessageReactions\" (\"Scope\", \"MessageId\", \"UserId\", \"Emoji\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ChannelReadStates_ChannelId_UserId\" ON \"ChannelReadStates\" (\"ChannelId\", \"UserId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Attachments_Scope_MessageId\" ON \"Attachments\" (\"Scope\", \"MessageId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Messages_ChannelId_Id\" ON \"Messages\" (\"ChannelId\", \"Id\")",
        "CREATE INDEX IF NOT EXISTS \"IX_ChannelCategories_ServerId\" ON \"ChannelCategories\" (\"ServerId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_ServerRoles_ServerId\" ON \"ServerRoles\" (\"ServerId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_MemberRoles_ServerId_UserId_RoleId\" ON \"MemberRoles\" (\"ServerId\", \"UserId\", \"RoleId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_AuditEntries_ServerId_Id\" ON \"AuditEntries\" (\"ServerId\", \"Id\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Messages_ExpiresAt\" ON \"Messages\" (\"ExpiresAt\") WHERE \"ExpiresAt\" IS NOT NULL",
        "CREATE INDEX IF NOT EXISTS \"IX_DirectMessages_ExpiresAt\" ON \"DirectMessages\" (\"ExpiresAt\") WHERE \"ExpiresAt\" IS NOT NULL",
        "CREATE INDEX IF NOT EXISTS \"IX_ErrorReports_Fingerprint_LastAt\" ON \"ErrorReports\" (\"Fingerprint\", \"LastAt\")",
        "CREATE INDEX IF NOT EXISTS \"IX_ErrorReports_LastAt\" ON \"ErrorReports\" (\"LastAt\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Messages_ThreadId\" ON \"Messages\" (\"ThreadId\") WHERE \"ThreadId\" IS NOT NULL",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ServerEmojis_ServerId_Name\" ON \"ServerEmojis\" (\"ServerId\", \"Name\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Webhooks_ChannelId\" ON \"Webhooks\" (\"ChannelId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Users_Username_Lower\" ON \"Users\" (lower(\"Username\"))",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Users_Email\" ON \"Users\" (\"Email\") WHERE \"Email\" IS NOT NULL",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Payments_ExternalRef\" ON \"Payments\" (\"ExternalRef\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Payments_UserId\" ON \"Payments\" (\"UserId\")",
        "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_TrtcUsageDays_Day_Scope\" ON \"TrtcUsageDays\" (\"Day\", \"Scope\")",
        "CREATE INDEX IF NOT EXISTS \"IX_UserSessions_UserId\" ON \"UserSessions\" (\"UserId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_AdminAudit_At\" ON \"AdminAudit\" (\"At\")",
        "CREATE INDEX IF NOT EXISTS \"IX_AccessLog_At\" ON \"AccessLog\" (\"At\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Reports_Level_Status\" ON \"Reports\" (\"Level\", \"Status\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Reports_ServerId_Status\" ON \"Reports\" (\"ServerId\", \"Status\")",
        "CREATE INDEX IF NOT EXISTS \"IX_FilterRules_ServerId\" ON \"FilterRules\" (\"ServerId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Infractions_UserId_ServerId\" ON \"Infractions\" (\"UserId\", \"ServerId\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Sanctions_UserId_Until\" ON \"Sanctions\" (\"UserId\", \"Until\")",
        "CREATE INDEX IF NOT EXISTS \"IX_Broadcasts_CreatedAt\" ON \"Broadcasts\" (\"CreatedAt\")",
        "CREATE INDEX IF NOT EXISTS \"IX_PushSubs_SessionId\" ON \"PushSubs\" (\"SessionId\")",   // v6.82
    };

    static async Task<HashSet<string>> Names(AppDbContext db, string sql, params object[] args) =>
        (await db.Database.SqlQueryRaw<string>(sql, args).ToListAsync()).ToHashSet(StringComparer.Ordinal);

    /// <summary>Cria tabelas, colunas e índices que faltam (aditivo: nunca apaga nada).</summary>
    public static async Task PostgresUpgrade(AppDbContext db, ILogger? log = null)
    {
        var tables = await Names(db, "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'");
        var created = new HashSet<string>(StringComparer.Ordinal);
        var script = db.Database.GenerateCreateScript();
        foreach (var raw in Regex.Split(script, @";\s*(\r?\n|$)"))
        {
            var st = raw.Trim();
            if (st.Length == 0) continue;
            var t = Regex.Match(st, "^CREATE TABLE \"([^\"]+)\"");
            if (t.Success)
            {
                if (tables.Contains(t.Groups[1].Value)) continue;
                await db.Database.ExecuteSqlRawAsync(st);
                created.Add(t.Groups[1].Value);
                log?.LogInformation("Banco: tabela nova {Table}", t.Groups[1].Value);
                continue;
            }
            if (Regex.IsMatch(st, "^CREATE (UNIQUE )?INDEX "))
            {
                var ifne = Regex.Replace(st, "^CREATE (UNIQUE )?INDEX (IF NOT EXISTS )?", m => "CREATE " + m.Groups[1].Value + "INDEX IF NOT EXISTS ");
                try { await db.Database.ExecuteSqlRawAsync(ifne); } catch (Exception ex) { log?.LogWarning("Banco: índice não criado ({Erro})", ex.Message); }
                continue;
            }
            var fk = Regex.Match(st, "^ALTER TABLE \"([^\"]+)\" ADD CONSTRAINT");
            if (fk.Success && created.Contains(fk.Groups[1].Value))
                try { await db.Database.ExecuteSqlRawAsync(st); } catch (Exception ex) { log?.LogWarning("Banco: restrição não criada ({Erro})", ex.Message); }
        }

        // colunas novas (versões futuras): ALTER TABLE ... ADD COLUMN IF NOT EXISTS, com valor padrão quando não aceita nulo
        foreach (var et in db.Model.GetEntityTypes())
        {
            var table = et.GetTableName();
            if (table == null || et.IsOwned()) continue;
            var cols = await Names(db, "SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_schema = 'public' AND table_name = {0}", table);
            if (cols.Count == 0) continue;
            var so = StoreObjectIdentifier.Table(table, null);
            foreach (var p in et.GetProperties())
            {
                var col = p.GetColumnName(so);
                if (col == null || cols.Contains(col)) continue;
                var type = p.GetColumnType();
                var nullable = p.IsColumnNullable(so);
                var sql = $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{col}\" {type}" + (nullable ? "" : " NOT NULL DEFAULT " + DefaultFor(p.ClrType));
                await db.Database.ExecuteSqlRawAsync(sql);
                log?.LogInformation("Banco: coluna nova {Table}.{Col}", table, col);
            }
        }
        foreach (var ix in PgIndexes)
            try { await db.Database.ExecuteSqlRawAsync(ix); } catch (Exception ex) { log?.LogWarning("Banco: índice não criado ({Erro})", ex.Message); }
    }

    /// <summary>O modelo do EF fica guardado por provedor (SQLite e PostgreSQL no mesmo processo, na cópia dos dados).</summary>
    public sealed class ProviderModelCacheKey : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.GetType(), context.Database.ProviderName, designTime);
        public object Create(DbContext context) => Create(context, false);
    }

    static string DefaultFor(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(bool)) return "false";
        if (t == typeof(string)) return "''";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "'1970-01-01'";
        if (t == typeof(Guid)) return "'00000000-0000-0000-0000-000000000000'";
        if (t.IsEnum || t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(decimal) || t == typeof(double) || t == typeof(float)) return "0";
        return "''";
    }
}
