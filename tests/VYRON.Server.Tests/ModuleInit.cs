using System.Runtime.CompilerServices;

namespace Vyron.Server.Tests;

static class ModuleInit
{
    /// <summary>Igual ao Program.cs do servidor: datas do PostgreSQL como "timestamp" sem fuso (o banco foi criado assim).</summary>
    [ModuleInitializer]
    internal static void Init() => AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
}
