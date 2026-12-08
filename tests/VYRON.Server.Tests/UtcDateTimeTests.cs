using System.Text.Json;
using Vyron.Server.Services;
using Xunit;

namespace Vyron.Server.Tests;

/// <summary>v7.83: datas da API/tempo real sempre em UTC com "Z" (o banco devolve sem fuso).</summary>
public class UtcDateTimeTests
{
    static readonly JsonSerializerOptions O = new() { Converters = { new UtcDateTimeConverter() } };

    [Fact]
    public void Data_sem_fuso_do_banco_sai_com_Z()
    {
        var fromDb = new DateTime(2026, 12, 5, 23, 14, 0, 123, DateTimeKind.Unspecified);
        Assert.Equal("{\"createdAt\":\"2026-12-05T23:14:00.123Z\"}", JsonSerializer.Serialize(new { createdAt = fromDb }, O));
    }

    [Fact]
    public void Data_UTC_continua_igual_e_nula_continua_nula()
    {
        var utc = new DateTime(2026, 12, 5, 23, 14, 0, DateTimeKind.Utc);
        Assert.Equal("{\"a\":\"2026-12-05T23:14:00Z\",\"b\":null}", JsonSerializer.Serialize(new { a = (DateTime?)utc, b = (DateTime?)null }, O));
    }

    [Fact]
    public void Ler_data_com_fuso_vira_UTC()
    {
        var d = JsonSerializer.Deserialize<DateTime>("\"2026-12-05T19:14:00-04:00\"", O);
        Assert.Equal(new DateTime(2026, 12, 5, 23, 14, 0), d);
        Assert.Equal(DateTimeKind.Utc, d.Kind);
    }
}
