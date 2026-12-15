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

    // ── v7.40: tarefas de fundo com conexões próprias ─────────────────────────────────────────────
    // As 17 tarefas de fundo (limpezas, pérolas, mensagens temporárias, Steam, pagamentos…) usavam as mesmas conexões dos pedidos.
    // Quando várias acordavam juntas, o envio de mensagem esperava conexão livre. Agora cada tarefa marca o próprio fluxo
    // (DbSetup.Background()) e o banco dela sai de um grupo separado e pequeno (Database:BackgroundMaxPool, padrão 3).
    static readonly AsyncLocal<bool> _background = new();
    public static bool InBackground => _background.Value;
    /// <summary>Marca este fluxo (e o que ele chamar) como tarefa de fundo. Use no começo do ExecuteAsync: using var _ = DbSetup.Background();</summary>
    public static IDisposable Background() { var prev = _background.Value; _background.Value = true; return new Restore(prev); }
    sealed class Restore(bool prev) : IDisposable { public void Dispose() => _background.Value = prev; }

    public static void Configure(DbContextOptionsBuilder o, IConfiguration cfg)
    {
        var cs = cfg.GetConnectionString("Default") ?? "Data Source=Data/vyron.db";
        if (IsPostgres(cfg))
        {
            // v6.17: falhar rápido — antes: 10 s para abrir × 4 tentativas com espera crescente (~40 s por pedido) quando a rede
            // entre as VPS piscava. Agora: até 4 s para abrir, 2 novas tentativas rápidas e o DbGate recusa na hora enquanto o banco
            // estiver fora (1 teste por segundo libera tudo quando voltar).
            var tuned = Tune(cs, cfg);
            if (InBackground) tuned = BackgroundPool(tuned, cfg);   // v7.40
            o.UseNpgsql(tuned, x => x.EnableRetryOnFailure(2, TimeSpan.FromSeconds(1), null));
            o.AddInterceptors(Vyron.Server.Services.DbGateInterceptor.Instance);
        }
        else o.UseSqlite(cs);
        o.AddInterceptors(Vyron.Server.Services.PermCacheInterceptor.Instance);   // v6.18: mudou permissão → cache de acesso aos canais limpo na hora
        o.ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, ProviderModelCacheKey>();
    }

    /// <summary>v6.17: tempo para abrir a conexão no máximo 4 s e "keepalive" (conexão parada que morreu é descoberta logo).</summary>
    public static string Tune(string cs) => Tune(cs, null);

    /// <summary>v6.99: banco na Supabase (*.supabase.com / *.supabase.co).</summary>
    public static bool IsSupabaseHost(string? host) =>
        !string.IsNullOrEmpty(host) && (host.EndsWith(".supabase.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".supabase.co", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// v6.99 — Supabase (banco gerenciado): conexão sempre criptografada (SSL obrigatório, nunca cai para sem SSL) e
    /// poucas conexões ao mesmo tempo (o "pooler" da Supabase tem limite por projeto: Database__MaxPool, padrão 10).
    /// Use o pooler em modo SESSÃO (porta 5432); o modo transação (6543) não serve para um servidor sempre ligado.
    /// </summary>
    public static string Tune(string cs, IConfiguration? cfg)
    {
        try
        {
            var b = new Npgsql.NpgsqlConnectionStringBuilder(cs);
            if (b.Timeout <= 0 || b.Timeout > 4) b.Timeout = 4;
            if (b.KeepAlive <= 0) b.KeepAlive = 15;
            if (IsSupabaseHost(b.Host))
            {
                if (b.SslMode is Npgsql.SslMode.Disable or Npgsql.SslMode.Allow or Npgsql.SslMode.Prefer) b.SslMode = Npgsql.SslMode.Require;
                var max = cfg?.GetValue<int?>("Database:MaxPool") ?? 10;
                b.MaxPoolSize = Math.Clamp(max, 2, 200);
                // v7.02: conexão nova até o pooler (TLS + senha, outra empresa) pode levar alguns segundos — 8 s para abrir, e
                // 2 conexões sempre abertas e prontas (o normal é reaproveitar, sem abrir conexão nova a cada pedido)
                if (b.Timeout < 8) b.Timeout = 8;
                if (b.MinPoolSize == 0) b.MinPoolSize = Math.Min(2, b.MaxPoolSize);
                if (b.MinPoolSize > b.MaxPoolSize) b.MinPoolSize = 0;
            }
            else if (cfg?.GetValue<int?>("Database:MaxPool") is int mp && mp > 0) b.MaxPoolSize = Math.Clamp(mp, 2, 500);
            // v7.41: teto por consulta — uma consulta presa não segura a conexão (nem a página) por muito tempo.
            // Pedidos: 20 s (Database:CommandTimeoutSeconds). Tarefas de fundo: 120 s. Ao ligar (tabelas e índices): sem limite.
            // No banco, o usuário próprio do VYRON (cluster.sh db-role) tem também statement_timeout = 15 s.
            if (b.CommandTimeout == 30) b.CommandTimeout = Math.Clamp(cfg?.GetValue<int?>("Database:CommandTimeoutSeconds") ?? 20, 5, 600);
            // v7.02: só conta como "banco travado" a conexão que passar do tempo de abrir (antes: 2 s fixos)
            Vyron.Server.Services.DbGate.SlowOpen = TimeSpan.FromSeconds(cfg?.GetValue<int?>("Database:SlowOpenSeconds") is int so && so > 0 ? so : b.Timeout + 1);
            return b.ConnectionString;
        }
        catch { return cs; }
    }

    /// <summary>v7.40: mesma conexão, outro grupo (o Npgsql separa os grupos pelo texto da conexão): poucas conexões, nenhuma sempre aberta.</summary>
    public static string BackgroundPool(string tuned, IConfiguration cfg)
    {
        try
        {
            var b = new Npgsql.NpgsqlConnectionStringBuilder(tuned);
            var max = Math.Clamp(cfg.GetValue<int?>("Database:BackgroundMaxPool") ?? 3, 1, 20);
            b.MaxPoolSize = Math.Min(max, Math.Max(1, b.MaxPoolSize));
            b.MinPoolSize = 0;
            b.ConnectionIdleLifetime = 60;
            b.ApplicationName = "vyron-fundo";
            b.CommandTimeout = Math.Max(b.CommandTimeout, 120);   // v7.41: limpezas grandes podem demorar mais que um pedido
            return b.ConnectionString;
        }
        catch { return tuned; }
    }

    public static async Task InitAsync(AppDbContext db, ILogger? log = null)
    {
        if (!IsPostgres(db))
        {
            db.Database.EnsureCreated();
            await SchemaUpgrade.ApplyAsync(db);
            await PaymentIndexes.EnsureAsync(db, log);   // v7.82
            return;
        }
        // v7.41: criar tabelas e índices (o índice de busca numa tabela grande demora) sem o teto de tempo dos pedidos
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(15));
        await db.Database.OpenConnectionAsync();
        try
        {
            try { await db.Database.ExecuteSqlRawAsync("SET statement_timeout = 0"); } catch (Exception ex) { log?.LogWarning("Banco: sem tirar o limite de tempo ao ligar ({Erro})", ex.Message); }
            await db.Database.EnsureCreatedAsync();
            await PostgresUpgrade(db, log);
            await PaymentIndexes.EnsureAsync(db, log);   // v7.82: índice único do id do Mercado Pago (arruma repetidos antes)
            await LockdownDataApi(db, log);
            await IntegrityChecks(db, log);
        }
        finally
        {
            try { await db.Database.ExecuteSqlRawAsync("RESET statement_timeout"); } catch { }
            await db.Database.CloseConnectionAsync();
            db.Database.SetCommandTimeout((int?)null);
        }
    }

    /// <summary>
    /// v6.99 — Banco na Supabase: ela publica as tabelas do esquema "public" numa API própria (Data API) para os papéis
    /// "anon" e "authenticated". O VYRON não usa essa API (só o servidor fala com o banco), então: RLS ligado em todas as
    /// tabelas (sem nenhuma regra = ninguém lê pela API) e nenhum direito para esses papéis, inclusive nas tabelas que
    /// as próximas versões criarem. O servidor conecta como dono das tabelas (o RLS não vale para o dono), nada muda para ele.
    /// Só roda quando o banco tem o papel "anon" (marca da Supabase). Recomenda-se também desligar a Data API no painel.
    /// </summary>
    public static async Task LockdownDataApi(AppDbContext db, ILogger? log = null)
    {
        try
        {
            var roles = await Names(db, "SELECT rolname AS \"Value\" FROM pg_roles WHERE rolname IN ('anon', 'authenticated')");
            if (roles.Count == 0) return;
            await db.Database.ExecuteSqlRawAsync(LockdownSql);
            log?.LogInformation("Banco: tabelas fechadas para a API da Supabase (RLS ligado, sem direitos para anon/authenticated)");
        }
        catch (Exception ex) { log?.LogWarning("Banco: não deu para fechar as tabelas para a API da Supabase ({Erro}). Desligue a Data API no painel da Supabase.", ex.Message); }
    }

    // ── v7.41: regras de integridade no próprio banco ────────────────────────────────────────────
    // A API já confere tudo isso, mas a regra no banco vale até para quem gravar por fora (ou para um erro do próprio servidor).
    // NOT VALID: vale para tudo que for gravado daqui em diante sem travar a tabela; o que já existe é conferido depois
    // (VALIDATE) e, se algo antigo estiver fora da regra, só aparece um aviso no log — nada é apagado.
    static readonly (string Table, string Name, string Check)[] Checks =
    {
        ("ShopProducts", "CK_ShopProducts_Price", "\"PriceCents\" >= 0"),
        ("ShopProducts", "CK_ShopProducts_Stock", "\"Stock\" IS NULL OR \"Stock\" >= 0"),
        ("ShopTickets", "CK_ShopTickets_Amount", "\"AmountCents\" >= 0"),
        ("Payments", "CK_Payments_Amount", "\"Amount\" >= 0 AND \"Days\" >= 0"),
        ("ServerInvites", "CK_ServerInvites_Uses", "\"Uses\" >= 0 AND \"MaxUses\" >= 0"),
        ("ShopReviews", "CK_ShopReviews_Stars", "\"Stars\" BETWEEN 1 AND 5"),
        ("MessageMentions", "CK_MessageMentions_Ids", "\"UserId\" > 0 AND \"MessageId\" > 0"),
    };

    public static async Task IntegrityChecks(AppDbContext db, ILogger? log = null)
    {
        foreach (var (table, name, check) in Checks)
        {
            try
            {
                var exists = (await Names(db, "SELECT conname AS \"Value\" FROM pg_constraint WHERE conname = {0}", name)).Count > 0;
                if (!exists)
                {
                    var add = $"ALTER TABLE \"{table}\" ADD CONSTRAINT \"{name}\" CHECK ({check}) NOT VALID";   // nomes fixos desta lista (nada vem de pedido)
                    await db.Database.ExecuteSqlRawAsync(add);
                    log?.LogInformation("Banco: regra nova {Name}", name);
                }
                var validate = $"ALTER TABLE \"{table}\" VALIDATE CONSTRAINT \"{name}\"";
                try { await db.Database.ExecuteSqlRawAsync(validate); }
                catch (Exception ex) { log?.LogWarning("Banco: há linhas antigas fora da regra {Name} — vale só para o que for gravado daqui em diante ({Erro})", name, ex.Message); }
            }
            catch (Exception ex) { log?.LogWarning("Banco: regra {Name} não criada ({Erro})", name, ex.Message); }
        }
    }

    /// <summary>O mesmo SQL que o deploy/db-move.sh roda depois de copiar os dados.</summary>
    public const string LockdownSql = """
        DO $vy$
        DECLARE r record; ro text;
        BEGIN
          FOR r IN SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                   WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') AND NOT c.relrowsecurity
                     AND pg_has_role(c.relowner, 'USAGE') LOOP
            EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', r.relname);
          END LOOP;
          FOREACH ro IN ARRAY ARRAY['anon', 'authenticated'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = ro) THEN
              EXECUTE format('REVOKE ALL ON ALL TABLES IN SCHEMA public FROM %I', ro);
              EXECUTE format('REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM %I', ro);
              EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM %I', ro);
              EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM %I', ro);
              -- v7.41: também as funções e o direito de criar coisas no esquema public
              BEGIN EXECUTE format('REVOKE ALL ON ALL FUNCTIONS IN SCHEMA public FROM %I', ro); EXCEPTION WHEN OTHERS THEN NULL; END;
              BEGIN EXECUTE format('REVOKE CREATE ON SCHEMA public FROM %I', ro); EXCEPTION WHEN OTHERS THEN NULL; END;
            END IF;
          END LOOP;
          -- v7.41: ninguém cria tabela/função no public além do próprio VYRON (antes: qualquer papel podia — "sequestro" de nomes)
          BEGIN EXECUTE format('GRANT USAGE, CREATE ON SCHEMA public TO %I', current_user); EXCEPTION WHEN OTHERS THEN NULL; END;
          BEGIN REVOKE CREATE ON SCHEMA public FROM PUBLIC; EXCEPTION WHEN OTHERS THEN NULL; END;
        END $vy$;
        """;

    /// <summary>Índices que o SQLite ganhava pelo SchemaUpgrade (mesmos nomes), no formato do PostgreSQL.</summary>
    static readonly string[] PgIndexes =
    {
        // v7.40: busca nas mensagens ("contém a palavra") pelo índice de trigramas, sem ler a tabela inteira; e "@nome" sem diferença de maiúsculas
        "CREATE EXTENSION IF NOT EXISTS pg_trgm",
        "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"IX_Messages_Content_trgm\" ON \"Messages\" USING gin (lower(\"Content\") gin_trgm_ops)",
        "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"IX_Users_Username_lower\" ON \"Users\" (lower(\"Username\"))",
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
