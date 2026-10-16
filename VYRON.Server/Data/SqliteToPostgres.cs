using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Vyron.Server.Data;

/// <summary>
/// v6.4 — Copia tudo do SQLite (Data/vyron.db) para o PostgreSQL, uma vez, na mudança para as 3 VPS.
///   ./VYRON.Server --migrate-sqlite-to-postgres Data/vyron.db        (o deploy/cluster.sh faz isso: "app-migrate")
///  • O PostgreSQL de destino precisa estar VAZIO (sem usuários) — senão para, para não misturar dados.
///  • Copia tabela por tabela, na ordem das ligações, mantendo os mesmos números (Id). No fim acerta os contadores (sequências).
///  • O arquivo do SQLite não é apagado: continua como cópia de segurança.
/// </summary>
public static class SqliteToPostgres
{
    public static async Task<int> RunAsync(string sqlitePath, IConfiguration cfg, bool force)
    {
        if (!File.Exists(sqlitePath)) { Console.Error.WriteLine("Não achei o arquivo do SQLite: " + sqlitePath); return 2; }
        if (!DbSetup.IsPostgres(cfg)) { Console.Error.WriteLine("Configure antes: Database__Provider=postgres e ConnectionStrings__Default (em /etc/vyron.env)."); return 2; }
        var pg = cfg.GetConnectionString("Default")!;

        await using var src = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + sqlitePath).ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, DbSetup.ProviderModelCacheKey>().Options);
        await using var dst = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(pg).ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, DbSetup.ProviderModelCacheKey>().Options);

        Console.WriteLine("==> Conferindo o SQLite (colunas da versão atual)");
        await DbSetup.InitAsync(src);
        Console.WriteLine("==> Preparando o PostgreSQL");
        await DbSetup.InitAsync(dst);
        if (!force && await dst.Users.AnyAsync())
        {
            Console.Error.WriteLine("O PostgreSQL já tem usuários. Para não misturar dados, a cópia parou. (Use --force só se souber o que está fazendo.)");
            return 3;
        }

        var order = Ordered(dst.Model);
        var copy = typeof(SqliteToPostgres).GetMethod(nameof(CopyAsync), BindingFlags.NonPublic | BindingFlags.Static)!;
        long total = 0;
        foreach (var et in order)
        {
            var n = await (Task<int>)copy.MakeGenericMethod(et.ClrType).Invoke(null, new object[] { src, dst, et })!;
            Console.WriteLine($"    {et.GetTableName(),-28} {n,10:N0}");
            total += n;
        }

        Console.WriteLine("==> Acertando os contadores (sequências)");
        foreach (var et in order)
        {
            var key = et.FindPrimaryKey();
            if (key == null || key.Properties.Count != 1) continue;
            var k = key.Properties[0];
            if (k.ValueGenerated != ValueGenerated.OnAdd || (k.ClrType != typeof(int) && k.ClrType != typeof(long))) continue;
            var table = et.GetTableName()!;
            var col = k.GetColumnName(StoreObjectIdentifier.Table(table, null))!;
            var sql = $"SELECT setval(pg_get_serial_sequence('\"{table}\"', '{col}'), GREATEST((SELECT COALESCE(MAX(\"{col}\"), 0) FROM \"{table}\"), 1))";
            try { await dst.Database.ExecuteSqlRawAsync(sql); } catch (Exception ex) { Console.Error.WriteLine($"    aviso: {table}: {ex.Message}"); }
        }
        Console.WriteLine($"Pronto: {total:N0} linhas copiadas. O arquivo {sqlitePath} continua guardado como cópia de segurança.");
        return 0;
    }

    /// <summary>Tabelas na ordem das ligações (quem é referenciado vem antes).</summary>
    static List<IEntityType> Ordered(IModel model)
    {
        var all = model.GetEntityTypes().Where(e => e.GetTableName() != null && !e.IsOwned() && e.FindPrimaryKey() != null).ToList();
        var done = new List<IEntityType>(); var seen = new HashSet<IEntityType>();
        void Visit(IEntityType e)
        {
            if (!seen.Add(e)) return;
            foreach (var fk in e.GetForeignKeys()) if (fk.PrincipalEntityType != e && all.Contains(fk.PrincipalEntityType)) Visit(fk.PrincipalEntityType);
            done.Add(e);
        }
        foreach (var e in all) Visit(e);
        return done;
    }

    static async Task<int> CopyAsync<T>(AppDbContext src, AppDbContext dst, IEntityType et) where T : class
    {
        var keys = et.FindPrimaryKey()!.Properties.Select(p => p.Name).ToList();
        var strings = typeof(T).GetProperties().Where(p => p.PropertyType == typeof(string) && p.CanRead && p.CanWrite).ToList();
        int n = 0, page = 0; const int size = 2000;
        while (true)
        {
            IQueryable<T> q = src.Set<T>().AsNoTracking();
            IOrderedQueryable<T> o = q.OrderBy(e => EF.Property<object>(e, keys[0]));
            foreach (var k in keys.Skip(1)) { var kk = k; o = o.ThenBy(e => EF.Property<object>(e, kk)); }
            var rows = await o.Skip(page * size).Take(size).ToListAsync();
            if (rows.Count == 0) break;
            foreach (var r in rows)   // o PostgreSQL não aceita o caractere nulo dentro de texto
                foreach (var sp in strings)
                    if (sp.GetValue(r) is string v && v.Contains('\0')) sp.SetValue(r, v.Replace("\0", ""));
            dst.Set<T>().AddRange(rows);
            await dst.SaveChangesAsync();
            dst.ChangeTracker.Clear();
            n += rows.Count; page++;
        }
        return n;
    }
}
