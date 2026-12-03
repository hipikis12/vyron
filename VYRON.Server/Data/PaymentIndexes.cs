using Microsoft.EntityFrameworkCore;

namespace Vyron.Server.Data;

/// <summary>
/// v7.82 — Migração: índice único em Payments.ProviderPaymentId (só onde não é nulo), no PostgreSQL e no SQLite.
/// Garante que o mesmo pagamento do Mercado Pago nunca seja aplicado em dois pagamentos do VYRON.
/// Antes de criar o índice, arruma dados antigos que o impediriam: id vazio vira NULL e, se o mesmo id estiver em mais
/// de uma linha, fica na aprovada (ou na mais antiga) e sai das outras (que ficam registradas no log).
/// Roda a cada início e não faz nada quando o índice já existe e os dados estão certos.
/// </summary>
public static class PaymentIndexes
{
    // mesmas frases nos dois bancos (nomes entre aspas duplas valem no PostgreSQL e no SQLite)
    const string EmptyToNull = "UPDATE \"Payments\" SET \"ProviderPaymentId\" = NULL WHERE \"ProviderPaymentId\" = ''";
    const string Dedupe = """
        UPDATE "Payments" SET "ProviderPaymentId" = NULL
        WHERE "ProviderPaymentId" IS NOT NULL AND EXISTS (
          SELECT 1 FROM "Payments" q
          WHERE q."ProviderPaymentId" = "Payments"."ProviderPaymentId" AND q."Id" <> "Payments"."Id"
            AND ((CASE WHEN q."Status" = 'approved' THEN 0 ELSE 1 END) < (CASE WHEN "Payments"."Status" = 'approved' THEN 0 ELSE 1 END)
              OR ((CASE WHEN q."Status" = 'approved' THEN 0 ELSE 1 END) = (CASE WHEN "Payments"."Status" = 'approved' THEN 0 ELSE 1 END) AND q."Id" < "Payments"."Id")))
        """;
    public const string CreateIndex = "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Payments_ProviderPaymentId\" ON \"Payments\" (\"ProviderPaymentId\") WHERE \"ProviderPaymentId\" IS NOT NULL";

    public static async Task EnsureAsync(AppDbContext db, ILogger? log = null)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(EmptyToNull);
            var fixedRows = await db.Database.ExecuteSqlRawAsync(Dedupe);
            if (fixedRows > 0)
                log?.LogWarning("Banco: {N} pagamento(s) tinham o mesmo id do Mercado Pago de outro — o id ficou só no aprovado/mais antigo", fixedRows);
            await db.Database.ExecuteSqlRawAsync(CreateIndex);
        }
        catch (Exception ex) { log?.LogWarning("Banco: índice único de Payments.ProviderPaymentId não criado ({Erro})", ex.Message); }
    }
}
