using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vyron.Server.Services;

/// <summary>
/// v7.83 — Toda data sai da API e do tempo real em UTC com "Z" ("2026-12-05T23:14:00.123Z").
/// O VYRON grava tudo em UTC, mas o banco (PostgreSQL "timestamp" sem fuso e SQLite) devolve a data sem o fuso, e o JSON
/// saía "2026-12-05T23:14:00.123" — o navegador lia como horário LOCAL e as mensagens antigas apareciam adiantadas
/// (4 h em Boa Vista/Cuiabá) na web e no Android. O app Windows já tratava "sem fuso" como UTC; com o "Z" continua igual.
/// Ao ler (pedidos dos apps), data com fuso é convertida para UTC; sem fuso fica como veio (= UTC).
/// </summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public static DateTime AsUtc(DateTime d) => d.Kind switch
    {
        DateTimeKind.Utc => d,
        DateTimeKind.Local => d.ToUniversalTime(),
        _ => DateTime.SpecifyKind(d, DateTimeKind.Utc),
    };

    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var d = reader.GetDateTime();
        return d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) => writer.WriteStringValue(AsUtc(value));
}
