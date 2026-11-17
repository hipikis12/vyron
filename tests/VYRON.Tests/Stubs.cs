namespace Vyron;

/// <summary>
/// No app, <c>AppPaths</c> (VYRON/AppPaths.cs) decide a pasta de dados (MSIX ou normal) e usa APIs do Windows.
/// Nos testes basta uma pasta temporária: nada do que os testes gravam (registro, chave) vai para a pasta real do usuário.
/// </summary>
internal static class AppPaths
{
    public static string LocalAppData { get; } = Path.Combine(Path.GetTempPath(), "vyron-tests-" + Environment.ProcessId);
}
