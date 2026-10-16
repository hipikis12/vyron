using System.IO;
namespace Vyron;

/// <summary>
/// v5.8 — Contas antigas sem e-mail: alguns segundos depois de abrir o app, pergunta se a pessoa quer cadastrar
/// (no máximo uma vez por semana neste computador). Também dá para fazer em Configurações › Minha conta.
/// </summary>
public sealed partial class ChatHomeForm
{
    void InitAccountReminder()
    {
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(6000);
                if (IsDisposed || _appClosing) return;
                var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", $"email-lembrete-{ClientSession.UserId}.txt");
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(7)) return;
                var acc = await _api.Account();
                if (!string.IsNullOrWhiteSpace(acc.Email) || IsDisposed) return;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, DateTime.UtcNow.ToString("o"));
                if (!ModernDialog.Confirm(this, "Adicione um e-mail à sua conta",
                    "Sua conta ainda não tem e-mail. Com ele fica mais fácil recuperar o acesso se você esquecer a senha.\n\nVocê também pode fazer isso depois em Configurações › Minha conta.", "Adicionar agora")) return;
                using var d = new SettingsDialog.EmailDialog("");
                if (d.ShowModal(this) == DialogResult.OK) ModernDialog.ShowInfo(this, "E-mail", "Pronto! O e-mail foi salvo na sua conta.");
            }
            catch (Exception ex) { ErrorReporter.Crumb("conta", "lembrete de e-mail: " + ex.Message); }
        };
    }
}
