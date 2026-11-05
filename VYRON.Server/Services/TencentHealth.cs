namespace Vyron.Server.Services;

/// <summary>
/// v7.23 — O Tencent recusou a sala porque a conta está suspensa (-100013, ERR_SERVER_INFO_SERVICE_SUSPENDED). O app avisa
/// pelo relatório de erros (só de quem está logado); por 10 min nenhuma sala é mandada para o Tencent como reserva — quem
/// estava na VPS continua tentando a VPS, em vez de cair numa sala que não abre.
/// </summary>
public static class TencentHealth
{
    static long _until;
    public static bool Suspended => DateTime.UtcNow.Ticks < Interlocked.Read(ref _until);
    public static DateTime? SuspendedUntil => Suspended ? new DateTime(Interlocked.Read(ref _until), DateTimeKind.Utc) : null;

    public static bool LooksSuspended(string? text) =>
        !string.IsNullOrEmpty(text) && (text.Contains("-100013", StringComparison.Ordinal) || text.Contains("SERVICE_SUSPENDED", StringComparison.Ordinal));

    public static void Suspend()
    {
        bool was = Suspended;
        Interlocked.Exchange(ref _until, DateTime.UtcNow.AddMinutes(10).Ticks);
        if (!was) ErrorSink.CaptureMessage("Voz", "voz:tencent-suspenso",
            "O Tencent recusou a sala: a conta está suspensa (-100013). Por 10 min nenhuma sala vai para o Tencent como reserva — recarregue a conta no console da Tencent Cloud");
    }
}
